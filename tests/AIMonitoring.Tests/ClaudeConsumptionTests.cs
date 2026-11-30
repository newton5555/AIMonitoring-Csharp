using System.Text.Json;
using AIMonitoring.Agents.Claude;
using AIMonitoring.Core;
using AIMonitoring.Storage;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ClaudeConsumptionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-claude-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey Key = new(MonitoringDomain.Agent, "claude", "local");
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch.AddDays(1);
    private string Home => Path.Combine(_dir, "home");
    private string Db => Path.Combine(_dir, "ledger.db");
    private static string Row(string id, string session = "s", int output = 5, string model = "claude-fixture", DateTimeOffset? timestamp = null) =>
        JsonSerializer.Serialize(new { type = "assistant", sessionId = session, timestamp = timestamp ?? At,
            requestId = "req-" + id, message = new { id, model, usage = new
            { input_tokens = 10, output_tokens = output, cache_creation_input_tokens = 20, cache_read_input_tokens = 30 } } });

    [Fact]
    public void NormalizesInputAndCacheWithoutDoubleCounting()
    {
        var parser = new ClaudeTranscriptParser();
        var entry = parser.Parse(System.Text.Encoding.UTF8.GetBytes(Row("a")))!;
        Assert.Equal(60L, entry.InputTokens);
        Assert.Equal(30L, entry.CachedInputTokens);
        Assert.Equal(20L, entry.CacheCreationTokens);
        Assert.Equal(5L, entry.OutputTokens);
        Assert.Null(entry.ReasoningTokens);
        Assert.Null(parser.Parse(System.Text.Encoding.UTF8.GetBytes(Row("b", model: "<synthetic>"))));
    }

    [Fact]
    public void ScansSubagentsAndDeduplicatesCopiesAcrossFilesAndRestarts()
    {
        var main = Write("project/main.jsonl", [Row("a")]);
        Write("project/subagents/agent-b.jsonl", [Row("b", "sub")]);
        Write("project/copy.jsonl", [Row("a")]);
        var first = new ClaudeConsumptionScanner(new SqliteConsumptionStore(Db)).Scan(Home, Key);
        Assert.Equal(3, first.Files);
        Assert.Equal(0, first.FailedFiles);
        Assert.Equal(2L, first.Inserted);
        Assert.Equal(1L, first.Duplicates);
        Assert.Equal(120L, first.Totals.InputTokens);
        File.AppendAllLines(main, [Row("c")]);
        var store = new SqliteConsumptionStore(Db);
        var next = new ClaudeConsumptionScanner(store).Scan(Home, Key);
        Assert.Equal(1L, next.Inserted);
        Assert.Equal(180L, next.Totals.InputTokens);
        Assert.Equal(60L, next.Totals.CacheCreationTokens);
        var repeat = new ClaudeConsumptionScanner(store).Scan(Home, Key);
        Assert.Equal(0L, repeat.CompleteLines);
        var report = store.Query(new(Key, At, At.AddDays(1), ConsumptionGroup.Model));
        Assert.Equal(180L, Assert.Single(report.Buckets).Totals.InputTokens);
        Assert.Equal(60L, Assert.Single(report.Buckets).Totals.CacheCreationTokens);
        Assert.Throws<NotSupportedException>(() => ConsumptionPricing.Estimate(report,
            new("USD", [new("claude-fixture", 1, 1, 1)])));
    }

    [Fact]
    public void LegacyUnknownCacheCreationCanBeEnrichedOnlyByMatchingReplay()
    {
        var store = new SqliteConsumptionStore(Db);
        var entry = new ClaudeTranscriptParser().Parse(System.Text.Encoding.UTF8.GetBytes(Row("a")))!;
        var stream = new ConsumptionStream(Key, "legacy");
        var anchor = new string('A', 64);
        store.Commit(stream, 0, "file", 1, anchor, [entry with { CacheCreationTokens = null }]);
        Assert.Null(store.ReadTotals(Key, At, At.AddDays(1)).CacheCreationTokens);
        var result = store.Commit(stream, 1, "file", 2, anchor, [entry]);
        Assert.Equal(1, result.Duplicates);
        Assert.Equal(0, result.Inserted);
        var totals = store.ReadTotals(Key, At, At.AddDays(1));
        Assert.Equal(1L, totals.EventCount);
        Assert.Equal(60L, totals.InputTokens);
        Assert.Equal(20L, totals.CacheCreationTokens);
        Assert.Throws<EventConflictException>(() => store.Commit(stream, 2, "file", 3, anchor,
            [entry with { CacheCreationTokens = 21 }]));
        Assert.Throws<ArgumentException>(() => store.Commit(stream, 2, "file", 3, anchor,
            [entry with { CacheCreationTokens = 31 }]));
    }

    [Fact]
    public void AppendAndChangedModificationTimeReadOnlyNewLines()
    {
        var path = Write("project/main.jsonl", [Row("a")]);
        var store = new SqliteConsumptionStore(Db);
        var scanner = new ClaudeConsumptionScanner(store);
        Assert.Equal(1L, scanner.Scan(Home, Key).CompleteLines);
        File.AppendAllLines(path, [Row("b")]);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-1));
        var next = new ClaudeConsumptionScanner(new SqliteConsumptionStore(Db)).Scan(Home, Key);
        Assert.Equal(1L, next.CompleteLines);
        Assert.Equal(1L, next.Inserted);
        Assert.Equal(0L, next.Duplicates);
        Assert.Equal(2L, next.Totals.EventCount);
    }

    [Fact]
    public void RepeatedMessageWithDifferentWriteTimestampIsIdempotentAcrossBatches()
    {
        var path = Write("project/main.jsonl", [Row("a"), Row("a", timestamp: At.AddSeconds(1))]);
        var store = new SqliteConsumptionStore(Db);
        var first = new ClaudeConsumptionScanner(store).Scan(Home, Key);
        Assert.Equal(1L, first.Inserted);
        Assert.Equal(1L, first.Duplicates);
        Assert.Equal(0, first.FailedFiles);
        File.AppendAllLines(path, [Row("a", timestamp: At.AddDays(1)), Row("b", timestamp: At.AddDays(1))]);
        var reopened = new SqliteConsumptionStore(Db);
        var next = new ClaudeConsumptionScanner(reopened).Scan(Home, Key);
        Assert.Equal(1L, next.Inserted);
        Assert.Equal(1L, next.Duplicates);
        Assert.Equal(0, next.FailedFiles);
        Assert.Equal(1L, reopened.ReadTotals(Key, At, At.AddDays(1)).EventCount);
        Assert.Equal(1L, reopened.ReadTotals(Key, At.AddDays(1), At.AddDays(2)).EventCount);
    }

    [Fact]
    public void TimestampToleranceDoesNotHideSessionOrModelConflicts()
    {
        var path = Write("project/main.jsonl", [Row("a")]);
        var scanner = new ClaudeConsumptionScanner(new SqliteConsumptionStore(Db));
        Assert.Equal(1L, scanner.Scan(Home, Key).Inserted);
        File.AppendAllLines(path, [Row("a", session: "other", timestamp: At.AddSeconds(1))]);
        Write("project/other.jsonl", [Row("a", model: "different", timestamp: At.AddSeconds(2))]);
        var next = scanner.Scan(Home, Key);
        Assert.Equal(2, next.FailedFiles);
        Assert.Equal(0L, next.Inserted);
        Assert.Equal(1L, next.Totals.EventCount);
    }

    [Fact]
    public void ChangedUsageForSameMessageFailsClosedWithoutRecounting()
    {
        var path = Write("project/main.jsonl", [Row("a")]);
        var scanner = new ClaudeConsumptionScanner(new SqliteConsumptionStore(Db));
        Assert.Equal(1L, scanner.Scan(Home, Key).Inserted);
        File.AppendAllLines(path, [Row("a", output: 9)]);
        Write("project/other.jsonl", [Row("b")]);
        var next = scanner.Scan(Home, Key);
        Assert.Equal(1, next.FailedFiles);
        Assert.Equal(1L, next.Inserted);
        Assert.Equal(10L, next.Totals.OutputTokens);
    }

    [Fact]
    public async Task BudgetedSourceUsesSharedRoundRobinAndPreservesDomainIsolation()
    {
        Write("project/a.jsonl", [Row("a")]);
        Write("project/b.jsonl", [Row("b")]);
        var store = new SqliteConsumptionStore(Db);
        var source = new ClaudeConsumptionSource(Home, Key, store, budget: new(1, 1));
        var first = Assert.IsType<AgentObservation>(await source.CollectAsync(default));
        Assert.Equal(1L, first.RecordedConsumption!.EventCount);
        var next = Assert.IsType<AgentObservation>(await source.CollectAsync(default));
        Assert.Equal(2L, next.RecordedConsumption!.EventCount);
        Assert.Equal(0L, store.ReadTotals(Key with { Provider = "codex" }, At, At.AddDays(1)).EventCount);
    }

    private string Write(string relative, string[] lines)
    {
        var path = Path.Combine(Home, "projects", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
        return path;
    }
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
