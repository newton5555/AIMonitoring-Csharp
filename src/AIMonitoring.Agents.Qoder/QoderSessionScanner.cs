using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Agents.Qoder;

/// <summary>Bounded tail reads. Activity inferred from transcript state, never from quota or process presence.</summary>
public sealed class QoderSessionScanner(string home)
{
    private const int FileLimit = 120;
    private static readonly TimeSpan WorkingWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RecentWindow = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan ScanBudget = TimeSpan.FromSeconds(4);

    public AgentObservation Scan(DateTimeOffset now, CancellationToken ct)
    {
        var root = Path.GetFullPath(Path.Combine(home, "projects"));
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Qoder projects unavailable.");
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked Qoder projects unsupported.");
        var candidates = Directory.EnumerateFiles(root, "*.jsonl", new EnumerationOptions
        { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false })
            .Where(path => !Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(part => part.Equals("subagents", StringComparison.OrdinalIgnoreCase)))
            .Select(path =>
            {
                ct.ThrowIfCancellationRequested();
                return (Path: path, Modified: File.GetLastWriteTimeUtc(path));
            }).OrderByDescending(x => x.Modified).ToArray();
        var sessions = ImmutableArray.CreateBuilder<AgentSession>();
        var timer = Stopwatch.StartNew();
        int failed = 0, visited = 0;
        foreach (var candidate in candidates.Take(FileLimit))
        {
            ct.ThrowIfCancellationRequested();
            if (visited > 0 && timer.Elapsed > ScanBudget) break;
            visited++;
            try
            {
                var (activity, timestamp) = ReadActivity(candidate.Path, now, ct);
                sessions.Add(new AgentSession(QoderCreditParser.Hash(Path.GetRelativePath(root, candidate.Path)), null, activity)
                { Kind = AgentSessionKind.Interactive, LastActivityAt = timestamp });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            { failed++; }
        }
        return new AgentObservation(now, sessions.ToImmutable(), null, null)
        { Coverage = new(candidates.Length, failed, candidates.Length - visited) };
    }

    public static (SessionActivity Activity, DateTimeOffset? At) ReadActivity(string path, DateTimeOffset now, CancellationToken ct = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.RandomAccess);
        for (int window = 1024 * 1024; window <= 4 * 1024 * 1024; window *= 4)
        {
            ct.ThrowIfCancellationRequested();
            var length = stream.Length;
            var size = (int)Math.Min(length, window);
            if (size == 0) return (SessionActivity.Unknown, null);
            var bytes = new byte[size];
            stream.Position = length - size;
            stream.ReadExactly(bytes);
            int first = length > size ? Array.IndexOf(bytes, (byte)'\n') + 1 : 0;
            if (length > size && first == 0) continue;
            // Ignore incomplete trailing lines; the next collection will retry them.
            int last = Array.LastIndexOf(bytes, (byte)'\n');
            DateTimeOffset? progress = null;
            while (last >= first)
            {
                ct.ThrowIfCancellationRequested();
                int previous = last > 0 ? Array.LastIndexOf(bytes, (byte)'\n', last - 1) : -1;
                int begin = previous + 1;
                if (begin < first) break;
                int count = last - begin;
                last = previous;
                if (count == 0) continue;
                using var doc = JsonDocument.Parse(bytes.AsMemory(begin, count));
                var row = doc.RootElement;
                if (row.ValueKind != JsonValueKind.Object || Flag(row, "isSidechain") || Flag(row, "isMeta")) continue;
                var type = Text(row, "type");
                var apiError = Flag(row, "isApiErrorMessage");
                if (type == "system" && Text(row, "subtype") is "api_retry" or "model_queue_status")
                {
                    if (At(row) is { } p && p <= now && (progress is null || p > progress)) progress = p;
                    continue;
                }
                if (!apiError && type is not ("user" or "assistant")) continue;
                if (At(row) is not { } at || at > now) return (SessionActivity.Unknown, null);
                var newest = progress is { } pr && pr > at ? pr : at;
                if (now - newest > RecentWindow) return (SessionActivity.Idle, newest);
                if (apiError) return (SessionActivity.Unknown, at);
                var message = row.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object ? msg : row;
                var stop = Text(message, "stop_reason") ?? Text(row, "stop_reason");
                if (type == "assistant" && stop is "end_turn" or "stop_sequence")
                    return (SessionActivity.Idle, at);
                if (type == "assistant" && stop == "tool_use" && HasWaitingTool(message))
                    return (SessionActivity.NeedsUser, at);
                if (type == "user" || (type == "assistant" && stop == "tool_use"))
                    return (now - newest <= WorkingWindow ? SessionActivity.Working : SessionActivity.Unknown, newest);
                return (SessionActivity.Unknown, newest);
            }
            if (length <= size) break;
        }
        return (SessionActivity.Unknown, null);
    }

    private static bool HasWaitingTool(JsonElement message) =>
        message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array &&
        content.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.Object && Text(x, "type") == "tool_use" &&
            Text(x, "name") is "AskUserQuestion" or "ExitPlanMode");
    private static string? Text(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool Flag(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    private static DateTimeOffset? At(JsonElement row) =>
        row.TryGetProperty("timestamp", out var v) && v.ValueKind == JsonValueKind.String &&
        v.GetString() is { } text &&
        (text.EndsWith('Z') || (text.Length >= 6 && text[^6] is '+' or '-')) &&
        v.TryGetDateTimeOffset(out var at) ? at.ToUniversalTime() : null;
}

public sealed class QoderSessionSource(string home, string subject, TimeProvider clock) : IAgentSource
{
    private readonly QoderSessionScanner _scanner = new(home);
    public SourceKey Key { get; } = new(MonitoringDomain.Agent, "qoder", subject + "/sessions");
    public TimeSpan Interval => TimeSpan.FromSeconds(10);
    public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<Observation>(_scanner.Scan(clock.GetUtcNow(), cancellationToken));
}
