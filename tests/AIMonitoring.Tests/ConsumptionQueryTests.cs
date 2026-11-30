using AIMonitoring.Core;
using AIMonitoring.Storage;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ConsumptionQueryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-query-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey Source = new(MonitoringDomain.Agent, "codex", "local");
    private static readonly DateTimeOffset Day = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private SqliteConsumptionStore Seed(params ConsumptionEvent[] events)
    {
        var store = new SqliteConsumptionStore(Path.Combine(_dir, "ledger.db"));
        store.Commit(new(Source, "fixture"), 0, "file", 10, new string('A', 64), events);
        return store;
    }

    [Fact]
    public void GroupingUsesExactUtcBoundariesAndPreservesUnknownModel()
    {
        var store = Seed(
            new("a", Day.AddDays(1).AddTicks(-1), "s1", "m", 100, 10, 20, 5),
            new("b", Day.AddDays(1), "s2", "m", 50, 5, 10, 1),
            new("c", Day.AddDays(1).AddHours(2), "s2", null, 30, 3),
            new("d", Day.AddDays(2), "s3", "m", 99, 9));
        var report = store.Query(new(Source, Day, Day.AddDays(2), ConsumptionGroup.UtcDay | ConsumptionGroup.Model));
        Assert.Equal(3, report.Buckets.Length);
        Assert.Equal(new DateOnly(2026, 1, 1), report.Buckets[0].UtcDay);
        Assert.Equal(100L, report.Buckets[0].Totals.InputTokens);
        Assert.Null(report.Buckets[1].Model);
        Assert.Null(report.Buckets[1].Totals.CachedInputTokens);
        Assert.Equal(180L, report.Buckets.Sum(x => x.Totals.InputTokens));
        Assert.Equal(3L, report.Buckets.Sum(x => x.Totals.EventCount));
    }

    [Fact]
    public void FiltersAndSourceIsolationAndBoundedResults()
    {
        var store = Seed(new("a", Day, "s1", "m", 100, 10),
            new("b", Day, "s2", "m", 200, 20));
        Assert.Throws<InvalidOperationException>(() => store.Query(new(Source, Day, Day.AddDays(1),
            ConsumptionGroup.Session, MaxGroups: 1)));
        var report = store.Query(new(Source, Day, Day.AddDays(1), ConsumptionGroup.Session,
            Model: "m", SessionId: "s2"));
        Assert.Equal(200L, Assert.Single(report.Buckets).Totals.InputTokens);
        Assert.Empty(store.Query(new(Source with { Subject = "other" }, Day, Day.AddDays(1))).Buckets);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => store.Query(new(Source, Day, Day.AddDays(1)), cancel.Token));
    }

    [Fact]
    public void CostUsesCachedDiscountAndDoesNotDoubleCountReasoning()
    {
        var store = Seed(new ConsumptionEvent("a", Day, "s1", "m", 1_000_000, 100_000, 800_000, 70_000));
        var report = store.Query(new(Source, Day, Day.AddDays(1), ConsumptionGroup.Model));
        var estimate = ConsumptionPricing.Estimate(report, new("USD", [new("m", 2m, 0.5m, 8m)]));
        Assert.Equal(1.6m, estimate.EstimatedCost);
        Assert.Equal(1L, estimate.PricedEvents);
        Assert.Equal(0L, estimate.UnpricedEvents);
    }

    [Fact]
    public void MissingPriceModelAndCacheNeverAppearAsCompleteEstimate()
    {
        var store = Seed(new("a", Day, "s1", "m", 100, 10, 20),
            new("b", Day, "s2", "unknown-rate", 100, 10, 0),
            new("c", Day, "s3", null, 100, 10, 0),
            new("d", Day, "s4", "m", 100, 10));
        var report = store.Query(new(Source, Day, Day.AddDays(1), ConsumptionGroup.Model));
        var estimate = ConsumptionPricing.Estimate(report, new("USD", [new("m", 2m, 0.5m, 8m)]));
        Assert.Null(estimate.EstimatedCost);
        Assert.Equal(4L, estimate.UnpricedEvents);
        Assert.Equal(1L, estimate.UnknownModelEvents);
        Assert.Equal(1L, estimate.UnknownCacheEvents);
        Assert.Equal("unknown-rate", Assert.Single(estimate.MissingModels));
        var equalRates = ConsumptionPricing.Estimate(report, new("USD", [new("m", 2m, 2m, 8m)]));
        Assert.Equal(2L, equalRates.PricedEvents);
        Assert.Equal(0.00056m, equalRates.KnownEstimatedCost);
        Assert.Throws<ArgumentException>(() => ConsumptionPricing.Estimate(report, new("USD",
            [new("m", 2, 1, 8), new("m", 3, 1, 8)])));
    }

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
