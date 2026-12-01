using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Storage;

namespace AIMonitoring.Agents.Antigravity;

/// <summary>
/// A read-only projection of current AGY conversation databases, not an additive JSONL import.
/// Generation rows can be revised as a step finishes; rebuild a provider-scoped snapshot
/// atomically instead of adding an updated counter to a previous one. Cache unchanged files,
/// including WAL fingerprints. A failed scan retains the previous persisted snapshot.
/// </summary>
public sealed class AntigravityConsumptionSource : IAgentSource
{
    private readonly string[] _roots;
    private readonly SqliteConsumptionStore _store;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, FileSnapshot> _cache = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private bool _published;
    private bool _dirty = true;
    private sealed record FileSnapshot(string Fingerprint, List<TokenEvent> Events);

    public AntigravityConsumptionSource(IEnumerable<string> conversationRoots, SourceKey key,
        SqliteConsumptionStore store, TimeProvider? clock = null, TimeSpan? interval = null)
    {
        if (key.Domain != MonitoringDomain.Agent || key.Provider != "antigravity" ||
            string.IsNullOrWhiteSpace(key.Subject)) throw new ArgumentException("AGY source key required.");
        _roots = conversationRoots.Select(Path.GetFullPath).Distinct(_cache.Comparer).ToArray();
        if (_roots.Length == 0) throw new ArgumentException("At least one AGY conversation root is required.");
        _store = store;
        _clock = clock ?? TimeProvider.System;
        Key = key;
        Interval = interval ?? TimeSpan.FromSeconds(60);
    }
    public SourceKey Key { get; }
    public TimeSpan Interval { get; }

    public ValueTask<Observation> CollectAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var files = new HashSet<string>(_cache.Comparer);
        foreach (var root in _roots)
        {
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException("AGY conversation root unavailable.");
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked AGY root not supported.");
            foreach (var path in Directory.EnumerateFiles(root, "*.db", new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint
            }))
            {
                ct.ThrowIfCancellationRequested();
                files.Add(path);
            }
        }
        if (files.Count == 0)
            throw new InvalidDataException("No readable AGY conversation database is present.");
        foreach (var old in _cache.Keys.Where(p => !files.Contains(p)).ToArray())
        {
            _cache.Remove(old);
            _dirty = true;
        }
        int failed = 0;
        foreach (var path in files.OrderBy(p => p, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var before = Fingerprint(path);
                if (_cache.TryGetValue(path, out var cached) && cached.Fingerprint == before) continue;
                var events = AntigravityDatabaseReader.ParseDatabase(path, ct);
                // If it changed during a valid read, retry next pass using the earlier fingerprint.
                _cache[path] = new(before, events);
                _dirty = true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                InvalidDataException or FormatException or OverflowException)
            {
                failed++;
            }
        }
        if (failed == 0 && (_dirty || !_published))
        {
            var unique = AntigravityDatabaseReader.DeduplicateCrossRoot(
                _cache.Values.SelectMany(x => x.Events).ToList());
            var events = new List<ConsumptionEvent>(unique.Count);
            foreach (var e in unique)
            {
                ct.ThrowIfCancellationRequested();
                var input = checked(e.InputTokens + e.CacheCreationTokens + e.CacheReadTokens);
                var identity = Hash(JsonSerializer.Serialize(new
                {
                    t = e.Timestamp.ToUnixTimeMilliseconds(), e.Model,
                    e.InputTokens, e.OutputTokens, e.CacheCreationTokens, e.CacheReadTokens
                }));
                events.Add(new(identity, e.Timestamp, Hash(e.SessionId), e.Model,
                    input, e.OutputTokens, e.CacheReadTokens)
                { CacheCreationTokens = e.CacheCreationTokens });
            }
            _store.ReplaceAntigravitySnapshot(Key, events, ct);
            _published = true;
            _dirty = false;
        }
        if (!_published && failed != 0)
            throw new IOException("Initial AGY snapshot could not be completed.");
        var totals = _store.ReadTotals(Key, DateTimeOffset.MinValue, DateTimeOffset.MaxValue, ct);
        return ValueTask.FromResult<Observation>(new AgentObservation(_clock.GetUtcNow(), [],
            totals.InputTokens, totals.OutputTokens)
        {
            RecordedConsumption = totals,
            Coverage = new(files.Count, failed, 0)
        });
    }
    private static string Fingerprint(string path)
    {
        var db = new FileInfo(path);
        if (!db.Exists) throw new FileNotFoundException();
        var wal = new FileInfo(path + "-wal");
        if (wal.Exists && (wal.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked AGY WAL not supported.");
        return $"{db.Length}:{db.LastWriteTimeUtc.Ticks}:{(wal.Exists ? wal.Length : 0)}:{(wal.Exists ? wal.LastWriteTimeUtc.Ticks : 0)}";
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
