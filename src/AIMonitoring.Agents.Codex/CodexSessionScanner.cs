using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Agents.Codex;

public sealed record CodexSessionScan(ImmutableArray<AgentSession> Sessions, AgentCollectionCoverage Coverage);

/// <summary>Recent interactive sessions and their last recognized turn boundary.
/// Adapted from AgentIsland-Csharp CodexSessionSensor and SessionTurnState
/// (commit 67e8d334f99fdf762e77c1782fb5b59ec4a0187c, MIT).
/// Transcript state is evidence, not a process-to-session mapping.</summary>
public sealed class CodexSessionScanner
{
    private const int HeadLimit = 2 * 1024 * 1024;
    private const int InitialTailLimit = 1024 * 1024;
    private const int TailLimit = 4 * InitialTailLimit;

    public CodexSessionScan Scan(string codexHome, DateTimeOffset now, int limit = 120,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        var home = Path.GetFullPath(codexHome);
        if (!Directory.Exists(home)) throw new DirectoryNotFoundException("Codex home does not exist.");
        var root = Path.Combine(home, "sessions");
        if (!Directory.Exists(root)) return new([], new(0, 0, 0));

        var latest = new PriorityQueue<string, long>();
        var discovered = 0;
        var failed = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*.jsonl", new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
        }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            discovered++;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) { failed++; continue; }
                latest.Enqueue(path, info.LastWriteTimeUtc.Ticks);
                if (latest.Count > limit) latest.Dequeue();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed++; }
        }

        var skipped = Math.Max(0, discovered - failed - latest.Count);
        var paths = latest.UnorderedItems.OrderByDescending(x => x.Priority).ThenBy(x => x.Element,
            StringComparer.Ordinal).Select(x => x.Element);
        var sessions = ImmutableArray.CreateBuilder<AgentSession>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var session = ReadSession(path, now, cancellationToken);
                if (session is not null && seen.Add(session.SessionId)) sessions.Add(session);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                InvalidDataException or JsonException) { failed++; }
        }
        return new(sessions.ToImmutable(), new(discovered, failed, skipped));
    }

    private static AgentSession? ReadSession(string path, DateTimeOffset now, CancellationToken ct)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
        var size = stream.Length;
        var head = new byte[(int)Math.Min(size, HeadLimit)];
        stream.ReadExactly(head);
        ct.ThrowIfCancellationRequested();
        var firstLf = Array.IndexOf(head, (byte)'\n');
        if (firstLf < 0) throw new InvalidDataException("Incomplete session metadata.");
        var first = head.AsMemory(0, firstLf);
        if (first.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) first = first[3..];
        using var meta = JsonDocument.Parse(first);
        var payload = Property(meta.RootElement, "payload");
        if (Text(meta.RootElement, "type") != "session_meta" ||
            Text(payload, "id") is not { Length: > 0 } id)
            throw new InvalidDataException("Missing session metadata.");
        var kind = Kind(payload);
        if (kind != AgentSessionKind.Interactive) return null;

        for (var window = InitialTailLimit; ; window *= 2)
        {
            var (activity, at, resolved) = ReadTail(stream, size, window, now, ct);
            if (resolved || size <= window || window == TailLimit)
                return new AgentSession(id, Text(payload, "cwd"), activity) { Kind = kind, LastActivityAt = at };
        }
    }

    private static (SessionActivity Activity, DateTimeOffset? At, bool Resolved) ReadTail(
        FileStream stream, long size, int window, DateTimeOffset now, CancellationToken ct)
    {
        var tailStart = Math.Max(0, size - window);
        stream.Position = tailStart;
        var tail = new byte[(int)(size - tailStart)];
        stream.ReadExactly(tail);
        ct.ThrowIfCancellationRequested();

        // Ignore a trailing unfinished record and any leading clipped record.
        // A corrupt complete record makes evidence unknown instead of falling
        // back to a potentially stale completed turn.
        var last = Array.LastIndexOf(tail, (byte)'\n');
        var resolved = false;
        var activity = SessionActivity.Unknown;
        DateTimeOffset? at = null;
        DateTimeOffset? untaggedProgress = null;
        DateTimeOffset? untaggedUserAt = null;
        var progressByTurn = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        while (last >= 0)
        {
            ct.ThrowIfCancellationRequested();
            var previous = last == 0 ? -1 : Array.LastIndexOf(tail, (byte)'\n', last - 1);
            if (previous < 0 && tailStart > 0) break;
            var start = previous + 1;
            var count = last - start;
            if (count > 0)
            {
                try
                {
                    using var doc = JsonDocument.Parse(tail.AsMemory(start, count));
                    var root = doc.RootElement;
                    var body = Property(root, "payload");
                    var type = Text(root, "type");
                    var sub = Text(body, "type");
                    var turnId = Text(body, "turn_id") ?? Text(body, "turnId") ?? Text(root, "turn_id") ?? Text(root, "turnId");
                    var progress = type == "token_usage_record" && turnId is not null || (type == "event_msg" && sub is "token_count" or "item_completed") ||
                        (type == "response_item" && sub is "function_call" or "function_call_output" or
                            "custom_tool_call" or "custom_tool_call_output" or "reasoning") ||
                        (type == "response_item" && sub == "message" && Text(body, "role") == "assistant");
                    var finished = type == "event_msg" && sub is "task_complete" or "turn/completed";
                    var interrupted = type == "event_msg" && sub is "turn_aborted" or "task_aborted" or "turn/aborted";
                    var started = type == "event_msg" && (sub is "task_started" or "turn/started" or "user_message" ||
                        sub?.EndsWith("/task_started", StringComparison.Ordinal) == true ||
                        sub?.EndsWith("/user_message", StringComparison.Ordinal) == true) ||
                        type == "response_item" && sub == "message" && Text(body, "role") == "user";
                    var parsed = DateTimeOffset.TryParse(Text(root, "timestamp"), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var stamp) && stamp <= now;
                    var softUser = started && turnId is null && (type == "response_item" ||
                        sub?.EndsWith("user_message", StringComparison.Ordinal) == true);
                    if (softUser && parsed)
                    {
                        untaggedUserAt ??= stamp;
                        last = previous;
                        continue;
                    }

                    if (finished || interrupted || started)
                    {
                        if (untaggedUserAt is { } userAt)
                        {
                            var explicitStart = parsed && started && !softUser && stamp <= userAt;
                            if (!explicitStart) turnId = null;
                            stamp = userAt;
                            parsed = true;
                            finished = interrupted = false;
                        }
                        if (parsed)
                        {
                            var progressAt = turnId is not null && progressByTurn.TryGetValue(turnId, out var matching) &&
                                (untaggedProgress is null || matching > untaggedProgress) ? matching : untaggedProgress;
                            at = !finished && !interrupted && progressAt is { } progressStamp && progressStamp > stamp
                                ? progressStamp : stamp;
                            var age = now - at.Value;
                            activity = interrupted ? SessionActivity.Idle :
                                finished ? (age <= TimeSpan.FromMinutes(20) ? SessionActivity.NeedsUser : SessionActivity.Idle) :
                                age <= TimeSpan.FromMinutes(5) ? SessionActivity.Working :
                                age > TimeSpan.FromMinutes(20) ? SessionActivity.Idle : SessionActivity.Unknown;
                        }
                        resolved = true;
                        break;
                    }
                    var progressTime = stamp;
                    if (progress && parsed && untaggedUserAt is null)
                    {
                        if (turnId is null)
                        {
                            if (untaggedProgress is null || progressTime > untaggedProgress) untaggedProgress = progressTime;
                        }
                        else if (!progressByTurn.TryGetValue(turnId, out var previousProgress) || progressTime > previousProgress)
                            progressByTurn[turnId] = progressTime;
                    }
                }
                catch (JsonException) { resolved = true; break; }
            }
            last = previous;
        }

        if (!resolved && untaggedUserAt is { } fallback && (tailStart == 0 || window == TailLimit))
        {
            at = untaggedProgress is { } recent && recent > fallback ? recent : fallback;
            var age = now - at.Value;
            activity = age <= TimeSpan.FromMinutes(5) ? SessionActivity.Working :
                age > TimeSpan.FromMinutes(20) ? SessionActivity.Idle : SessionActivity.Unknown;
        }
        return (activity, at, resolved);
    }

    private static AgentSessionKind Kind(JsonElement payload)
    {
        var source = Property(payload, "source");
        if (source.ValueKind == JsonValueKind.Object)
        {
            if (source.TryGetProperty("subagent", out _)) return AgentSessionKind.Subagent;
            if (source.TryGetProperty("internal", out _)) return AgentSessionKind.Automation;
        }
        if (source.ValueKind == JsonValueKind.String && source.GetString() is "exec" or "mcp")
            return AgentSessionKind.Automation;
        var origin = Text(payload, "originator");
        if (!string.IsNullOrEmpty(origin) && (!origin.StartsWith("codex", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(origin, "codex_exec", StringComparison.OrdinalIgnoreCase)))
            return AgentSessionKind.Automation;
        return AgentSessionKind.Interactive;
    }

    private static JsonElement Property(JsonElement root, string key) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value) ? value : default;
    private static string? Text(JsonElement root, string key)
    {
        var value = Property(root, key);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
