using System.Text;
using AIMonitoring.Core;
using AIMonitoring.Agents.Claude;
using AIMonitoring.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ClaudePricingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-claude-pricing-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey Key = new(MonitoringDomain.Agent, "claude", "fixture");
    private static readonly ConsumptionStream Stream = new(Key, "fixture");
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch.AddDays(1);
    private static readonly string Anchor = new('A',64);
    private string Db => Path.Combine(_dir,"ledger.db");
    private static ConsumptionEvent Event => new("event",At,"s","m",1_000_000,100_000,400_000)
    { CacheCreationTokens = 500_000, CacheCreationOneHourTokens = 300_000 };
    private static ModelTokenPrice Rate => new("m",2m,0.2m,8m)
    { CacheCreationFiveMinutePerMillion = 2.5m, CacheCreationOneHourPerMillion = 4m };

    [Fact]
    public void ParsesDocumentedLifetimeSplitAndRejectsInconsistentTotals()
    {
        const string line = """
            {"type":"assistant","sessionId":"s","timestamp":"1970-01-02T00:00:00Z","message":{"id":"m","model":"fixture","usage":{"input_tokens":10,"output_tokens":5,"cache_read_input_tokens":30,"cache_creation_input_tokens":20,"cache_creation":{"ephemeral_5m_input_tokens":8,"ephemeral_1h_input_tokens":12}}}}
            """;
        var parser = new ClaudeTranscriptParser();
        var entry = parser.Parse(Encoding.UTF8.GetBytes(line))!;
        Assert.Equal(60L,entry.InputTokens);
        Assert.Equal(8L,entry.CacheCreationFiveMinuteTokens);
        Assert.Equal(12L,entry.CacheCreationOneHourTokens);
        Assert.Throws<InvalidDataException>(() => parser.Parse(Encoding.UTF8.GetBytes(line.Replace("\"ephemeral_1h_input_tokens\":12","\"ephemeral_1h_input_tokens\":13"))));
    }

    [Fact]
    public void EstimatesAllFiveTokenCategoriesWithoutDoubleCounting()
    {
        var store = new SqliteConsumptionStore(Db);
        store.Commit(Stream,0,"file",1,Anchor,[Event]);
        var report = store.Query(new(Key,At,At.AddDays(1),ConsumptionGroup.Model));
        Assert.Equal(200_000L, Assert.Single(report.Buckets).Totals.CacheCreationFiveMinuteTokens);
        var estimate = ConsumptionPricing.Estimate(report,new("USD",[Rate]));
        Assert.Equal(2.78m,estimate.EstimatedCost);
        Assert.Equal(1L,estimate.PricedEvents);
        Assert.Empty(estimate.MissingCachePriceModels);
        var missing = ConsumptionPricing.Estimate(report,new("USD",[Rate with { CacheCreationOneHourPerMillion = null }]));
        Assert.Null(missing.EstimatedCost);
        Assert.Equal("m",Assert.Single(missing.MissingCachePriceModels));
    }

    [Fact]
    public void UnknownLifetimeNeverFabricatesPriceAndEqualRatesCanBeUsed()
    {
        var store = new SqliteConsumptionStore(Db);
        store.Commit(Stream,0,"file",1,Anchor,[Event with { CacheCreationOneHourTokens = null }]);
        var report = store.Query(new(Key,At,At.AddDays(1),ConsumptionGroup.Model));
        var missing = ConsumptionPricing.Estimate(report,new("USD",[Rate]));
        Assert.Null(missing.EstimatedCost);
        Assert.Equal(1L,missing.UnknownCacheLifetimeEvents);
        var same = ConsumptionPricing.Estimate(report,new("USD",[Rate with { CacheCreationOneHourPerMillion = 2.5m }]));
        Assert.Equal(2.33m,same.EstimatedCost);
    }

    [Fact]
    public void SchemaV3MigrationPreservesAndEnrichesWithoutRecounting()
    {
        var store = new SqliteConsumptionStore(Db);
        var before = store.Commit(Stream,0,"file",1,Anchor,[Event]).Cursor;
        using(var conn = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=Db, Pooling=false}.ToString()))
        {
            conn.Open();
            using var command = conn.CreateCommand();
            command.CommandText = "ALTER TABLE consumption_events DROP COLUMN cache_creation_one_hour_tokens; PRAGMA user_version=3;";
            command.ExecuteNonQuery();
        }
        var reopened = new SqliteConsumptionStore(Db);
        Assert.Equal(before,reopened.ReadCursor(Stream));
        Assert.Null(reopened.ReadTotals(Key,At,At.AddDays(1)).CacheCreationOneHourTokens);
        Assert.Equal(1,reopened.Commit(Stream,1,"file",2,Anchor,[Event]).Duplicates);
        Assert.Equal(1,reopened.Commit(Stream,2,"file",3,Anchor,[Event with { CacheCreationOneHourTokens = null }]).Duplicates);
        Assert.Equal(300_000L,reopened.ReadTotals(Key,At,At.AddDays(1)).CacheCreationOneHourTokens);
        Assert.Throws<EventConflictException>(() => reopened.Commit(Stream,3,"file",4,Anchor,[Event with { CacheCreationOneHourTokens = 300_001 }]));
        Assert.Equal(1L,reopened.ReadTotals(Key,At,At.AddDays(1)).EventCount);
    }
    public void Dispose() {if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
}
