using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Agents.Claude;

public sealed record ClaudeSessionScan(ImmutableArray<AgentSession> Sessions, AgentCollectionCoverage Coverage);

/// <summary>Bounded recent interactive transcript scan. Inspired by the Claude session sensor
/// and SessionTurnState in AgentIsland-Csharp (67e8d334, MIT). Does not inspect credentials,
/// infer a project path from ambiguous directory names, or map a PID to a session.</summary>
public sealed class ClaudeSessionScanner
{
    private const int InitialTailLimit = 1024 * 1024;
    private const int TailLimit = 4 * InitialTailLimit;
    public ClaudeSessionScan Scan(string claudeHome, DateTimeOffset now, int limit = 120,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        var home = Path.GetFullPath(claudeHome);
        if (!Directory.Exists(home)) throw new DirectoryNotFoundException("Claude home does not exist.");
        var root = Path.Combine(home, "projects");
        if (!Directory.Exists(root)) return new([], new(0,0,0));
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked Claude project root is not supported.");
        var latest = new PriorityQueue<string, long>();
        var discovered = 0;
        var failed = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*.jsonl", new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
        }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parts = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Contains("subagents", StringComparer.OrdinalIgnoreCase) ||
                parts[^1].StartsWith("agent-", StringComparison.OrdinalIgnoreCase)) continue;
            discovered++;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) { failed++; continue; }
                latest.Enqueue(path, info.LastWriteTimeUtc.Ticks);
                if (latest.Count > limit) latest.Dequeue();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { failed++; }
        }
        var deferred = discovered - failed - latest.Count;
        var sessions = ImmutableArray.CreateBuilder<AgentSession>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in latest.UnorderedItems.OrderByDescending(x => x.Priority).ThenBy(x => x.Element, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var session = Read(item.Element, now, cancellationToken);
                if (session is not null && seen.Add(session.SessionId)) sessions.Add(session);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { failed++; }
        }
        return new(sessions.ToImmutable(), new(discovered, failed, deferred));
    }

    private static AgentSession? Read(string path, DateTimeOffset now, CancellationToken ct)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
        var size = stream.Length;
        var fileSession = Path.GetFileNameWithoutExtension(path);
        for (var window = InitialTailLimit; ; window *= 2)
        {
            var (session, resolved) = ReadTail(stream, size, window, fileSession, now, ct);
            if (resolved || size <= window || window == TailLimit) return session;
        }
    }

    private static (AgentSession? Session, bool Resolved) ReadTail(
        FileStream stream, long size, int window, string fileSession, DateTimeOffset now, CancellationToken ct)
    {
        var start = Math.Max(0, size - window);
        var tail = new byte[(int)(size - start)];
        stream.Position = start;
        stream.ReadExactly(tail);
        string? session = null, project = null;
        DateTimeOffset? at = null;
        var activity = SessionActivity.Unknown;
        var boundary = false;
        var invalidTail = false;
        DateTimeOffset? progressAt = null;
        var last = Array.LastIndexOf(tail, (byte)'\n');
        while (last >= 0)
        {
            ct.ThrowIfCancellationRequested();
            var prev = last == 0 ? -1 : Array.LastIndexOf(tail, (byte)'\n', last - 1);
            if (prev < 0 && start > 0) break;
            var line = tail.AsMemory(prev + 1, last - prev - 1);
            last = prev;
            if (line.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) line = line[3..];
            if (line.IsEmpty) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var row = doc.RootElement;
                if (Property(row, "isSidechain").ValueKind == JsonValueKind.True) continue;
                var id = Text(row, "sessionId");
                if (string.IsNullOrWhiteSpace(id)) continue;
                // Only main transcript records matching its filename are accepted.
                if (!string.Equals(id, fileSession, StringComparison.OrdinalIgnoreCase)) continue;
                session ??= id;
                project ??= Text(row, "cwd");
                var type = Text(row, "type");
                var apiError = Property(row, "isApiErrorMessage").ValueKind == JsonValueKind.True ||
                    (type == "system" && Text(row, "subtype") == "api_error");
                if (!boundary && (type is "user" or "assistant" || apiError))
                {
                    boundary = true;
                    if (DateTimeOffset.TryParse(Text(row, "timestamp"), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var stamp) && stamp <= now)
                    {
                        at = stamp;
                        var age = now - stamp;
                        if (!invalidTail)
                        {
                            var stop = Text(Property(row, "message"), "stop_reason");
                            var done = Text(row, "type") == "assistant" && stop is "end_turn" or "stop_sequence" or "stop";
                            if (!done && !apiError && progressAt is { } progressStamp && progressStamp > stamp)
                            {
                                at = progressStamp;
                                age = now - progressStamp;
                            }
                            activity = apiError
                                ? age > TimeSpan.FromMinutes(20) ? SessionActivity.Idle : SessionActivity.Unknown
                                : done
                                ? age <= TimeSpan.FromMinutes(20) ? SessionActivity.NeedsUser : SessionActivity.Idle
                                : age <= TimeSpan.FromMinutes(5) ? SessionActivity.Working
                                    : age > TimeSpan.FromMinutes(20) ? SessionActivity.Idle : SessionActivity.Unknown;
                        }
                    }
                }
                if (!boundary && type is "progress" or "api-request" or "tools-used" &&
                    DateTimeOffset.TryParse(Text(row, "timestamp"), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var progressTime) && progressTime <= now &&
                    (progressAt is null || progressTime > progressAt))
                    progressAt = progressTime;
                if (boundary && project is not null) break;
            }
            catch (JsonException) { if (!boundary) invalidTail = true; }
        }
        return (session is null ? null : new AgentSession(session, project, activity)
        { Kind = AgentSessionKind.Interactive, LastActivityAt = at }, boundary || invalidTail);
    }
    private static JsonElement Property(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) ? value : default;
    private static string? Text(JsonElement root, string name) =>
        Property(root, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}

public sealed class ClaudeSessionSource : IAgentSource
{
    private readonly string _home;
    private readonly TimeProvider _clock;
    private readonly ClaudeSessionScanner _scanner = new();
    private readonly LocalProcessSource _processes = new("claude", "claude");
    public ClaudeSessionSource(string claudeHome, string subject, TimeProvider? clock = null,
        TimeSpan? interval = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        _home = Path.GetFullPath(claudeHome);
        _clock = clock ?? TimeProvider.System;
        Key = new(MonitoringDomain.Agent, "claude", subject + "/sessions");
        Interval = interval ?? TimeSpan.FromSeconds(10);
    }
    public SourceKey Key { get; }
    public TimeSpan Interval { get; }
    public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        var processes = (AgentObservation)await _processes.CollectAsync(cancellationToken);
        var scan = _scanner.Scan(_home, _clock.GetUtcNow(), cancellationToken: cancellationToken);
        return new AgentObservation(_clock.GetUtcNow(), scan.Sessions, null, null)
        { Processes = processes.Processes, Coverage = scan.Coverage };
    }
}
