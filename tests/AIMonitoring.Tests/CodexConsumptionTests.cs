using System.Text.Json;
using AIMonitoring.Agents.Codex;
using AIMonitoring.Core;
using AIMonitoring.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class CodexConsumptionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-codex-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey Source = new(MonitoringDomain.Agent, "codex", "test");
    private string Db => Path.Combine(_dir, "ledger.db");
    private static string Meta => """{"type":"session_meta","payload":{"id":"session-1"}}""";
    private static string Model(string model) => JsonSerializer.Serialize(new { type = "turn_context", payload = new { model } });
    private static string Token(int input, int output, int totalIn, int totalOut, int seconds = 0) =>
        JsonSerializer.Serialize(new
        {
            type = "event_msg", timestamp = DateTimeOffset.UnixEpoch.AddSeconds(seconds),
            payload = new { type = "token_count", info = new {
                last_token_usage = new { input_tokens = input, output_tokens = output, cached_input_tokens = 2, reasoning_output_tokens = 1 },
                total_token_usage = new { input_tokens = totalIn, output_tokens = totalOut } } }
        });

    [Fact]
    public void RestartPreservesModelAndReplayGuardAcrossBatchBoundaries()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "rollout.jsonl");
        File.WriteAllLines(path, [Meta, Model("model-a"), Token(100, 10, 100, 10)]);
        var stream = new ConsumptionStream(Source, "rollout");
        var store = new SqliteConsumptionStore(Db);
        var first = new IncrementalLineIngestor(store).IngestStateful(stream, path, "identity", state => new CodexRolloutParser(state));
        Assert.Equal(1, first.Inserted);
        File.AppendAllLines(path, [Token(100, 10, 100, 10, 1), Token(50, 5, 150, 15, 2),
            Model("model-b"), Token(30, 3, 30, 3, 3)]);
        var reopened = new SqliteConsumptionStore(Db);
        var next = new IncrementalLineIngestor(reopened).IngestStateful(stream, path, "identity", state => new CodexRolloutParser(state));
        Assert.Equal(2, next.Inserted);
        var state = JsonSerializer.Deserialize<CodexParserState>(next.Cursor!.ParserState!)!;
        Assert.Equal("model-b", state.Model);
        Assert.Equal(1L, state.Epoch);
        var totals = reopened.ReadTotals(Source, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));
        Assert.Equal(new ConsumptionTotals(3, 180, 18, 6, 3), totals);
        var replay = new IncrementalLineIngestor(reopened).IngestStateful(stream, path, "replacement", value => new CodexRolloutParser(value));
        Assert.Equal(3, replay.Duplicates);
        Assert.Equal(0, replay.Inserted);
    }

    [Fact]
    public void ActiveAndArchivedCopiesDeduplicateAndAppendIncrementally()
    {
        var home = Path.Combine(_dir, "home");
        var active = Path.Combine(home, "sessions");
        var archive = Path.Combine(home, "archived_sessions");
        Directory.CreateDirectory(active);
        Directory.CreateDirectory(archive);
        var path = Path.Combine(active, "rollout.jsonl");
        File.WriteAllLines(path, [Meta, Model("model-a"), Token(100, 10, 100, 10)]);
        File.Copy(path, Path.Combine(archive, "copy.jsonl"));
        var scanner = new CodexConsumptionScanner(new SqliteConsumptionStore(Db));
        var first = scanner.Scan(home, Source);
        Assert.Equal(2, first.Files);
        Assert.Equal(0, first.FailedFiles);
        Assert.Equal(1, first.Inserted);
        Assert.Equal(1, first.Duplicates);
        File.AppendAllLines(path, [Token(50, 5, 150, 15, 1)]);
        var next = scanner.Scan(home, Source);
        Assert.Equal(1, next.Inserted);
        Assert.Equal(150L, next.Totals.InputTokens);
        Assert.Equal(2L, next.Totals.EventCount);
    }

    [Fact]
    public void InvalidRolloutDoesNotBlockOtherSessions()
    {
        var home = Path.Combine(_dir, "home");
        var active = Path.Combine(home, "sessions");
        Directory.CreateDirectory(active);
        File.WriteAllLines(Path.Combine(active, "bad.jsonl"), [Token(100, 10, 100, 10)]);
        File.WriteAllLines(Path.Combine(active, "good.jsonl"), [Meta, Token(100, 10, 100, 10)]);
        var result = new CodexConsumptionScanner(new SqliteConsumptionStore(Db)).Scan(home, Source);
        Assert.Equal(2, result.Files);
        Assert.Equal(1, result.FailedFiles);
        Assert.Equal(1, result.Inserted);
        Assert.Equal(100L, result.Totals.InputTokens);
    }

    [Fact]
    public void ModelUnknownAndCachedReasoningAreSubsets()
    {
        var parser = new CodexRolloutParser();
        parser.Parse(System.Text.Encoding.UTF8.GetBytes(Meta));
        var entry = parser.Parse(System.Text.Encoding.UTF8.GetBytes(Token(100, 10, 100, 10)))!;
        Assert.Null(entry.Model);
        Assert.Equal(100L, entry.InputTokens);
        Assert.Equal(2L, entry.CachedInputTokens);
        Assert.Equal(1L, entry.ReasoningTokens);
    }

    [Fact]
    public void FailedParseDoesNotPersistParserStateOrEvents()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "rollout.jsonl");
        File.WriteAllLines(path, [Meta, Model("model-a"), Token(100, 10, 100, 10)]);
        var stream = new ConsumptionStream(Source, "rollout");
        var store = new SqliteConsumptionStore(Db);
        var ingestor = new IncrementalLineIngestor(store);
        var first = ingestor.IngestStateful(stream, path, "identity", state => new CodexRolloutParser(state));
        File.AppendAllLines(path, [Model("model-b"), Token(50, 5, 150, 15, 1), "bad json"]);
        Assert.ThrowsAny<JsonException>(() => ingestor.IngestStateful(stream, path, "identity", state => new CodexRolloutParser(state)));
        Assert.Equal(first.Cursor, store.ReadCursor(stream));
        Assert.Equal(1L, store.ReadTotals(Source, DateTimeOffset.MinValue, DateTimeOffset.MaxValue).EventCount);
    }

    [Fact]
    public void SchemaV1MigratesWithoutLosingCheckpoint()
    {
        Directory.CreateDirectory(_dir);
        var store = new SqliteConsumptionStore(Db);
        var stream = new ConsumptionStream(Source, "old");
        var before = store.Commit(stream, 0, "old", 10, new string('A', 64),
            [new("id", DateTimeOffset.UnixEpoch, "s", null, 10, 3)]).Cursor;
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE consumption_events DROP COLUMN cache_creation_one_hour_tokens; ALTER TABLE consumption_events DROP COLUMN cache_creation_tokens; ALTER TABLE consumption_cursors DROP COLUMN parser_state; PRAGMA user_version=1;";
            command.ExecuteNonQuery();
        }
        var migrated = new SqliteConsumptionStore(Db);
        Assert.Equal(before, migrated.ReadCursor(stream));
        Assert.Equal(10L, migrated.ReadTotals(Source, DateTimeOffset.MinValue, DateTimeOffset.MaxValue).InputTokens);
    }

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
