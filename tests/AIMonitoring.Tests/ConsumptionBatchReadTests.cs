using AIMonitoring.Core;
using AIMonitoring.Sdk;
using AIMonitoring.Storage;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ConsumptionBatchReadTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-batch-read-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey Source = new(MonitoringDomain.Agent, "codex", "fixture");
    private static readonly DateTimeOffset At = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Anchor = new('A', 64);
    private SqliteConsumptionStore Store() => new(Path.Combine(_dir, "usage.db"));

    [Fact]
    public void BatchedTotalsMatchIndividualRangesAndPreserveUnknowns()
    {
        var store = Store();
        store.Commit(new(Source, "fixture"), 0, "file", 1, Anchor,
        [
            new("a", At.AddHours(-1), "s", "m", 100, 20, 30, 5),
            new("b", At.AddMinutes(-1), "s", "m", 40, 6),
            new("c", At, "s", "m", 500, 500)
        ]);
        ConsumptionRange[] ranges = [new(At.AddDays(-1), At), new(At.AddMinutes(-1), At), new(At, At)];
        var totals = store.ReadTotalsBatch(Source, ranges);
        Assert.Equal(store.ReadTotals(Source, ranges[0].FromInclusive, At), totals[0]);
        Assert.Equal(store.ReadTotals(Source, ranges[1].FromInclusive, At), totals[1]);
        Assert.Equal(140L, totals[0].InputTokens);
        Assert.Null(totals[0].CachedInputTokens);
        Assert.Equal(0L, totals[2].EventCount);
        Assert.Null(totals[2].CacheCreationTokens);
        Assert.Throws<ArgumentException>(() => store.ReadTotalsBatch(Source, [new(At, At.AddTicks(-1))]));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.ReadTotalsBatch(Source, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.ReadTotalsBatch(Source, Enumerable.Repeat(ranges[0], 129).ToArray()));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => store.ReadTotalsBatch(Source, ranges, cancel.Token));
    }

    [Fact]
    public async Task RepeatedOverlappingRangesAgreeDuringConcurrentCommits()
    {
        var store = Store();
        // Separate store instance represents a concurrent collector.
        var writer = Store();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        var stream = new ConsumptionStream(Source, "fixture");
        var work = Task.Run(() =>
        {
            for (var n = 0; n < 30; n++)
                writer.Commit(stream, n, "file", n + 1, Anchor, [new("e" + n, At.AddMinutes(-1), "s", "m", 7, 3)], ct);
        }, ct);
        var range = new ConsumptionRange(At.AddDays(-1), At);
        try
        {
            for (var pass = 0; pass < 6; pass++)
            {
                var totals = store.ReadTotalsBatch(Source, Enumerable.Repeat(range, 92).ToArray(), ct);
                Assert.All(totals, x => Assert.Equal(totals[0], x));
            }
        }
        finally { await work; }
        Assert.Equal(30L, store.ReadTotalsBatch(Source, [range])[0].EventCount);
    }

    [Theory]
    [InlineData(2026, 4, 5, 25)]
    [InlineData(2026, 10, 4, 23)]
    public void DailyHistoryFillsEmptyDaysAndClipsAtLocalNow(int year, int month, int day, int hours)
    {
        var store = Store();
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        var date = new DateOnly(year, month, day);
        var start = ConsumptionStatistics.StartOfDay(date, zone);
        var end = ConsumptionStatistics.StartOfDay(date.AddDays(1), zone);
        var asOf = end.AddHours(3);
        store.Commit(new(Source, "fixture"), 0, "file", 1, Anchor,
        [
            new("a", start, "s", "m", 10, 1),
            new("b", end.AddTicks(-1), "s", "m", 20, 2),
            new("c", end, "s", "m", 30, 3),
            new("future", asOf, "s", "m", 999, 999)
        ]);
        var stats = new ConsumptionStatistics(store, new FakeTimeProvider(asOf), zone);
        var history = stats.ReadDays(Source, date.AddDays(-1), date.AddDays(2), asOf);
        Assert.True(history.ConsistentRead);
        Assert.Equal(3, history.Days.Length);
        Assert.Equal(0L, history.Days[0].Period.TotalTokens);
        Assert.Equal(33L, history.Days[1].Period.TotalTokens);
        Assert.Equal(TimeSpan.FromHours(hours), history.Days[1].Period.ToExclusive - history.Days[1].Period.FromInclusive);
        Assert.Equal(33L, history.Days[2].Period.TotalTokens);
        Assert.Equal(asOf, history.Days[2].Period.ToExclusive);
        Assert.Equal(history.Days[2].Period, stats.Read(Source).Today);
        Assert.True(stats.Read(Source).ConsistentRead);
        Assert.Throws<ArgumentException>(() => stats.ReadDays(Source, date.AddDays(-92), date.AddDays(2), asOf));
        Assert.Throws<ArgumentException>(() => stats.ReadDays(Source, date, date.AddDays(3), asOf));
        Assert.Throws<ArgumentException>(() => stats.ReadDays(Source, date, date, asOf));
    }

    [Fact]
    public void CalendarTotalsUseLocalMonthAndYearBoundaries()
    {
        var store = Store();
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test UTC+8", TimeSpan.FromHours(8), "Test UTC+8", "Test UTC+8");
        var year = ConsumptionStatistics.StartOfDay(new(2026, 1, 1), zone);
        var month = ConsumptionStatistics.StartOfDay(new(2026, 2, 1), zone);
        var today = ConsumptionStatistics.StartOfDay(new(2026, 2, 2), zone);
        var now = today.AddHours(1);
        store.Commit(new(Source, "fixture"), 0, "file", 1, Anchor,
        [
            new("prior-year", year.AddTicks(-1), "s", "m", 10, 0),
            new("year-start", year, "s", "m", 20, 0),
            new("prior-month", month.AddTicks(-1), "s", "m", 30, 0),
            new("month-start", month, "s", "m", 40, 0),
            new("yesterday-end", today.AddTicks(-1), "s", "m", 50, 0),
            new("today-start", today, "s", "m", 60, 0),
            new("outside-range", now, "s", "m", 999, 0)
        ]);

        var statistics = new ConsumptionStatistics(store, new FakeTimeProvider(now), zone);
        var snapshot = statistics.ReadWithCalendarTotals(Source, now);
        Assert.Equal(90L, snapshot.Yesterday.TotalTokens);
        Assert.Equal(150L, snapshot.MonthToDate?.TotalTokens);
        Assert.Equal(200L, snapshot.YearToDate?.TotalTokens);
        Assert.Equal(month, snapshot.MonthToDate?.FromInclusive);
        Assert.Equal(year, snapshot.YearToDate?.FromInclusive);
        Assert.Null(statistics.Read(Source).YearToDate);
    }

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
