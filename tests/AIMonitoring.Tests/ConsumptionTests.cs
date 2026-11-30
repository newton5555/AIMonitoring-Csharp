using System.Text;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Storage;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ConsumptionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey Source = new(MonitoringDomain.Agent, "codex", "device");
    private static readonly ConsumptionStream Stream = new(Source, "session-log");
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(10);
    private static readonly string Anchor = new('A', 64);
    private string Db => Path.Combine(_dir, "ledger.db");
    private string Log => Path.Combine(_dir, "events.jsonl");

    [Fact]
    public void ReopenAndReplayAreIdempotentAcrossStreams()
    {
        var store = new SqliteConsumptionStore(Db);
        var a = Event("a");
        var committed = store.Commit(Stream, 0, "v1", 10, Anchor, [a]);
        Assert.Equal(1, committed.Inserted);
        var reopened = new SqliteConsumptionStore(Db);
        Assert.Equal(committed.Cursor, reopened.ReadCursor(Stream));
        var second = reopened.Commit(new(Source, "rotated-log"), 0, "v2", 10, Anchor, [a, Event("b")]);
        Assert.Equal(1, second.Duplicates);
        Assert.Equal(1, second.Inserted);
        Assert.Equal(new ConsumptionTotals(2, 20, 6, 4, 2), Totals(reopened));
        Assert.Equal(0, reopened.ReadTotals(Source, Now.AddSeconds(1), Now.AddDays(1)).EventCount);
    }

    [Fact]
    public void DefaultReplayStillRejectsChangedTimestamp()
    {
        var store = new SqliteConsumptionStore(Db);
        store.Commit(Stream, 0, "v1", 10, Anchor, [Event("a")]);
        Assert.Throws<EventConflictException>(() => store.Commit(Stream, 1, "v1", 20, Anchor,
            [Event("a") with { OccurredAt = Now.AddSeconds(1) }]));
        Assert.Equal(1L, store.ReadCursor(Stream)!.Revision);
        Assert.Equal(1L, Totals(store).EventCount);
    }

    [Fact]
    public void FailedBatchRollsBackEventsAndCursor()
    {
        var store = new SqliteConsumptionStore(Db);
        store.Commit(Stream, 0, "v1", 10, Anchor, [Event("a")]);
        Assert.Throws<EventConflictException>(() => store.Commit(Stream, 1, "v1", 20, Anchor,
            [Event("b"), Event("a") with { InputTokens = 99 }]));
        Assert.Equal(1L, store.ReadCursor(Stream)!.Revision);
        Assert.Equal(1L, Totals(store).EventCount);
        Assert.Throws<CursorConflictException>(() => store.Commit(Stream, 0, "v1", 30, Anchor, [Event("c")]));
        Assert.Equal(1L, Totals(store).EventCount);
    }

    [Fact]
    public async Task ConcurrentWritersCannotBothCommitSameRevision()
    {
        var a = new SqliteConsumptionStore(Db);
        var b = new SqliteConsumptionStore(Db);
        var tasks = new[] { a, b }.Select((store, i) => Task.Run(() =>
        {
            try { store.Commit(Stream, 0, "v1", 10, Anchor, [Event("id" + i)]); return true; }
            catch (CursorConflictException) { return false; }
        }));
        var results = await Task.WhenAll(tasks);
        Assert.Single(results, x => x);
        Assert.Equal(1L, Totals(a).EventCount);
    }

    [Fact]
    public void PartialLinesResumeAfterReopenAndCrLfDoesNotAffectOffsets()
    {
        var store = new SqliteConsumptionStore(Db);
        var first = JsonSerializer.Serialize(Event("a")) + "\r\n";
        var second = JsonSerializer.Serialize(Event("b") with { SessionId = "会话" });
        File.WriteAllText(Log, first + second, new UTF8Encoding(false));
        var result = new IncrementalLineIngestor(store).Ingest(Stream, Log, "file1", Parse);
        Assert.Equal(1, result.Inserted);
        Assert.Equal((long)Encoding.UTF8.GetByteCount(first), result.Cursor!.Offset);
        File.AppendAllText(Log, "\n", new UTF8Encoding(false));
        var reopened = new SqliteConsumptionStore(Db);
        var next = new IncrementalLineIngestor(reopened).Ingest(Stream, Log, "file1", Parse);
        Assert.Equal(1, next.Inserted);
        Assert.Equal(new FileInfo(Log).Length, next.Cursor!.Offset);
        Assert.Equal(2L, Totals(reopened).EventCount);
        Assert.Equal(0, new IncrementalLineIngestor(reopened).Ingest(Stream, Log, "file1", Parse).CompleteLines);
    }

    [Fact]
    public void RotationAndTruncationRestartWithoutDoubleCounting()
    {
        var store = new SqliteConsumptionStore(Db);
        var ingestor = new IncrementalLineIngestor(store);
        File.WriteAllText(Log, Line("a") + Line("b"));
        ingestor.Ingest(Stream, Log, "file1", Parse);
        File.WriteAllText(Log, Line("a"));
        var truncated = ingestor.Ingest(Stream, Log, "file1", Parse);
        Assert.True(truncated.Restarted);
        Assert.Equal(1, truncated.Duplicates);
        File.WriteAllText(Log, Line("c") + Line("a") + Line("b"));
        var rotated = ingestor.Ingest(Stream, Log, "file2", Parse);
        Assert.True(rotated.Restarted);
        Assert.Equal(1, rotated.Inserted);
        Assert.Equal(2, rotated.Duplicates);
        Assert.Equal(3L, Totals(store).EventCount);
    }

    [Fact]
    public void SameIdentityRewriteWithChangedAnchorRestarts()
    {
        var store = new SqliteConsumptionStore(Db);
        var ingestor = new IncrementalLineIngestor(store);
        File.WriteAllText(Log, Line("a"));
        ingestor.Ingest(Stream, Log, "file1", Parse);
        File.WriteAllText(Log, Line("b") + Line("c"));
        var result = ingestor.Ingest(Stream, Log, "file1", Parse);
        Assert.True(result.Restarted);
        Assert.Equal(2, result.Inserted);
    }

    [Fact]
    public void MalformedLineOrCancellationDoesNotAdvanceCheckpoint()
    {
        var store = new SqliteConsumptionStore(Db);
        var ingestor = new IncrementalLineIngestor(store);
        File.WriteAllText(Log, Line("a") + "invalid\n");
        Assert.Throws<JsonException>(() => ingestor.Ingest(Stream, Log, "file1", Parse));
        Assert.Null(store.ReadCursor(Stream));
        Assert.Equal(0L, Totals(store).EventCount);
        using var cancel = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => ingestor.Ingest(Stream, Log, "file1", bytes =>
        {
            var evt = Parse(bytes);
            cancel.Cancel();
            return evt;
        }, cancellationToken: cancel.Token));
        Assert.Null(store.ReadCursor(Stream));
    }

    [Fact]
    public void UnknownSubsetsRemainUnknownAndSourceIsolationIsEnforced()
    {
        var store = new SqliteConsumptionStore(Db);
        store.Commit(Stream, 0, "v1", 10, Anchor, [Event("a") with { CachedInputTokens = null }]);
        Assert.Null(Totals(store).CachedInputTokens);
        Assert.Equal(0, store.ReadTotals(Source with { Subject = "another" }, Now, Now.AddDays(1)).EventCount);
        Assert.Throws<ArgumentException>(() => store.ReadTotals(Source with { Domain = MonitoringDomain.Subscription }, Now, Now.AddDays(1)));
    }

    private static ConsumptionEvent Event(string id) => new(id, Now, "session", "model", 10, 3, 2, 1);
    private static string Line(string id) => JsonSerializer.Serialize(Event(id)) + "\n";
    private static ConsumptionEvent? Parse(ReadOnlyMemory<byte> bytes) =>
        JsonSerializer.Deserialize<ConsumptionEvent>(bytes.Span);
    private static ConsumptionTotals Totals(IConsumptionStore store) => store.ReadTotals(Source, Now, Now.AddDays(1));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
