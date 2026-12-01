using AIMonitoring.Agents.Antigravity;
using AIMonitoring.Core;
using AIMonitoring.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class AntigravityConsumptionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aimonitoring-agy-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey Key = new(MonitoringDomain.Agent, "antigravity", "fixture");
    private static readonly SourceKey Codex = new(MonitoringDomain.Agent, "codex", "fixture");
    private static readonly DateTimeOffset At = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReadsActualMetadataDeduplicatesRootsAndReplacesUpdatedSnapshot()
    {
        Directory.CreateDirectory(_root);
        var conversations = Path.Combine(_root, "conversations");
        Directory.CreateDirectory(conversations);
        var db = Path.Combine(conversations, "conversation.db");
        var copy = Path.Combine(conversations, "duplicate.db");
        WriteDatabase(db, 100, 20, 5, 40);
        File.Copy(db, copy);
        var store = new SqliteConsumptionStore(Path.Combine(_root, "usage.db"));
        store.Commit(new(Codex, "fixture"), 0, "file", 1, new string('A', 64),
            [new("codex-event", At, "session", "model", 7, 3)]);
        var source = new AntigravityConsumptionSource([conversations], Key, store);
        var first = Assert.IsType<AgentObservation>(await source.CollectAsync(default));
        Assert.Equal(new AgentCollectionCoverage(2, 0, 0), first.Coverage);
        var total = first.RecordedConsumption!;
        Assert.Equal(1L, total.EventCount);
        Assert.Equal(145L, total.InputTokens);
        Assert.Equal(20L, total.OutputTokens);
        Assert.Equal(40L, total.CachedInputTokens);
        Assert.Equal(5L, total.CacheCreationTokens);
        Assert.Equal(1L, Assert.IsType<AgentObservation>(await source.CollectAsync(default)).RecordedConsumption!.EventCount);

        WriteDatabase(db, 200, 30, 10, 50);
        WriteDatabase(copy, 200, 30, 10, 50);
        var changed = Assert.IsType<AgentObservation>(await source.CollectAsync(default)).RecordedConsumption!;
        Assert.Equal(1L, changed.EventCount);
        Assert.Equal(260L, changed.InputTokens);
        Assert.Equal(30L, changed.OutputTokens);
        Assert.Equal(10L, store.ReadTotals(Codex, At.AddDays(-1), At.AddDays(1)).InputTokens +
            store.ReadTotals(Codex, At.AddDays(-1), At.AddDays(1)).OutputTokens);
        var restarted = new AntigravityConsumptionSource([conversations], Key, store);
        var again = Assert.IsType<AgentObservation>(await restarted.CollectAsync(default)).RecordedConsumption!;
        Assert.Equal(changed, again);
    }

    [Fact]
    public async Task InvalidDatabaseRetainsLastGoodSnapshotAndReportsIncompleteCoverage()
    {
        Directory.CreateDirectory(_root);
        var conversations = Path.Combine(_root, "conversations");
        Directory.CreateDirectory(conversations);
        WriteDatabase(Path.Combine(conversations, "ok.db"), 100, 20, 0, 0);
        var store = new SqliteConsumptionStore(Path.Combine(_root, "usage.db"));
        var source = new AntigravityConsumptionSource([conversations], Key, store);
        var good = Assert.IsType<AgentObservation>(await source.CollectAsync(default));
        File.WriteAllText(Path.Combine(conversations, "broken.db"), "not a database");
        var partial = Assert.IsType<AgentObservation>(await source.CollectAsync(default));
        Assert.Equal(1, partial.Coverage!.FailedFiles);
        Assert.Equal(good.RecordedConsumption, partial.RecordedConsumption);
        Assert.Throws<ArgumentException>(() => store.ReplaceAntigravitySnapshot(Codex, []));
    }

    private static void WriteDatabase(string path, long input, long output, long creation, long cached)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false
        }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS steps (idx INTEGER PRIMARY KEY, metadata BLOB);
            CREATE TABLE IF NOT EXISTS gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);
            """;
        cmd.ExecuteNonQuery();
        var timestamp = Var(1, (ulong)At.ToUnixTimeSeconds());
        var usage = Join(Var(1, 312), Var(2, (ulong)input), Var(3, (ulong)output),
            Var(4, (ulong)creation), Var(5, (ulong)cached),
            Bytes(7, System.Text.Encoding.UTF8.GetBytes("same-response")));
        var step = Join(Bytes(8, timestamp), Bytes(9, usage));
        var generation = Bytes(1, Join(Var(3, 312), Bytes(4, usage), Bytes(9, Bytes(4, timestamp))));
        cmd.CommandText = """
            INSERT OR REPLACE INTO steps VALUES(1,$step);
            INSERT OR REPLACE INTO gen_metadata VALUES(1,$generation);
            """;
        cmd.Parameters.AddWithValue("$step", step);
        cmd.Parameters.AddWithValue("$generation", generation);
        cmd.ExecuteNonQuery();
        // Guarantee a changed main-db fingerprint even on coarse-timestamp file systems.
        connection.Close();
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(input));
    }

    private static byte[] Var(int tag, ulong n) => Join(Encode((ulong)tag << 3), Encode(n));
    private static byte[] Bytes(int tag, byte[] bytes) =>
        Join(Encode(((ulong)tag << 3) | 2), Encode((ulong)bytes.Length), bytes);
    private static byte[] Join(params byte[][] chunks) => chunks.SelectMany(x => x).ToArray();
    private static byte[] Encode(ulong n)
    {
        var output = new List<byte>();
        while (n >= 128) { output.Add((byte)((n & 127) | 128)); n >>= 7; }
        output.Add((byte)n);
        return output.ToArray();
    }
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
