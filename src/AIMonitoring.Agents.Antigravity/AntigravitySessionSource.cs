using System.Collections.Immutable;
using AIMonitoring.Core;
using Microsoft.Data.Sqlite;

namespace AIMonitoring.Agents.Antigravity;

public sealed class AntigravitySessionSource(
    IEnumerable<string> roots, string subject, TimeProvider clock) : IAgentSource
{
    private readonly string[] _roots = roots.Select(Path.GetFullPath).ToArray();
    private readonly LocalProcessSource _cli = new("antigravity", "agy");
    private readonly LocalProcessSource _desktop = new("antigravity", "antigravity");
    private const int FileLimit = 120;

    public SourceKey Key { get; } = new(MonitoringDomain.Agent, "antigravity", subject + "/sessions");
    public TimeSpan Interval => TimeSpan.FromSeconds(10);

    public async ValueTask<Observation> CollectAsync(CancellationToken ct)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = new Dictionary<string, DateTimeOffset>(comparer);
        var failures = 0;
        foreach (var root in _roots)
        {
            try
            {
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked AGY conversation root.");
                foreach (var path in Directory.EnumerateFiles(root, "*.db", new EnumerationOptions
                {
                    RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint
                }))
                {
                    ct.ThrowIfCancellationRequested();
                    var timestamp = File.GetLastWriteTimeUtc(path);
                    var wal = path + "-wal";
                    if (File.Exists(wal))
                    {
                        if ((File.GetAttributes(wal) & FileAttributes.ReparsePoint) != 0) continue;
                        var walTime = File.GetLastWriteTimeUtc(wal);
                        if (walTime > timestamp) timestamp = walTime;
                    }
                    files[path] = timestamp;
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                failures++;
            }
        }

        var now = clock.GetUtcNow();
        var candidates = files.OrderByDescending(p => p.Value).ThenBy(p => p.Key, comparer)
            .DistinctBy(p => Path.GetFileNameWithoutExtension(p.Key), StringComparer.OrdinalIgnoreCase).ToArray();
        var sessions = ImmutableArray.CreateBuilder<AgentSession>();
        foreach (var (path, timestamp) in candidates.Take(FileLimit))
        {
            ct.ThrowIfCancellationRequested();
            var activity = SessionActivity.Unknown;
            try { activity = ReadActivity(path, timestamp, now); }
            catch (SqliteException) { failures++; }
            sessions.Add(new(Path.GetFileNameWithoutExtension(path), null, activity)
            { LastActivityAt = timestamp <= now ? timestamp : null });
        }

        var cli = (AgentObservation)await _cli.CollectAsync(ct);
        var desktop = (AgentObservation)await _desktop.CollectAsync(ct);
        return new AgentObservation(now, sessions.ToImmutable(), null, null)
        {
            Processes = cli.Processes.AddRange(desktop.Processes),
            Coverage = new(files.Count, failures, Math.Max(0, candidates.Length - FileLimit))
        };
    }

    private static SessionActivity ReadActivity(string path, DateTimeOffset modified, DateTimeOffset now)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private,
            Pooling = false, DefaultTimeout = 1
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT status FROM steps ORDER BY idx DESC LIMIT 1";
        return command.ExecuteScalar() switch
        {
            null => SessionActivity.Idle,
            2L when modified > now => SessionActivity.Unknown,
            2L when now - modified <= TimeSpan.FromMinutes(10) => SessionActivity.Working,
            2L or 3L or 5L or 6L or 7L => SessionActivity.Idle,
            long when now - modified > TimeSpan.FromMinutes(10) => SessionActivity.Idle,
            _ => SessionActivity.Unknown
        };
    }
}
