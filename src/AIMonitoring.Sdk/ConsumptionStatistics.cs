using AIMonitoring.Core;
using System.Collections.Immutable;

namespace AIMonitoring.Sdk;

public sealed record ConsumptionPeriod(DateTimeOffset FromInclusive, DateTimeOffset ToExclusive, ConsumptionTotals Totals)
{
    public long TotalTokens => checked(Totals.InputTokens + Totals.OutputTokens);
}

/// <summary>Event-time statistics, not instantaneous inference throughput. Late ingestion may revise prior ranges.
/// SQLite reads all periods in one snapshot; other stores may fall back to separate reads.</summary>
public sealed record LocalConsumptionStatistics(DateTimeOffset AsOf, string TimeZoneId, DateOnly LocalDate,
    ConsumptionPeriod Today, ConsumptionPeriod Yesterday, ConsumptionPeriod WeekToDate,
    ConsumptionPeriod LastMinute, ConsumptionPeriod LastFiveMinutes, ConsumptionPeriod LastHour)
{
    public bool ConsistentRead { get; init; }
    public ConsumptionPeriod? LastSevenCalendarDays { get; init; }
    public ConsumptionPeriod? MonthToDate { get; init; }
    public ConsumptionPeriod? YearToDate { get; init; }
    public double RecentTokensPerSecond => LastMinute.TotalTokens / 60d;
}

/// <summary>Local-calendar boundaries in an explicit time zone. Week starts Monday.
/// No lifetime scan on each read; persisted lifetime totals are available in AgentObservation.</summary>
public sealed class ConsumptionStatistics(IConsumptionStore store, TimeProvider clock, TimeZoneInfo zone)
{
    public LocalConsumptionStatistics Read(SourceKey source, CancellationToken cancellationToken = default) =>
        Read(source, clock.GetUtcNow(), cancellationToken);

    public LocalConsumptionStatistics Read(SourceKey source, DateTimeOffset asOf, CancellationToken cancellationToken = default) =>
        Read(source, asOf, includeCalendarTotals: false, cancellationToken);

    public LocalConsumptionStatistics ReadWithCalendarTotals(SourceKey source, DateTimeOffset asOf, CancellationToken cancellationToken = default) =>
        Read(source, asOf, includeCalendarTotals: true, cancellationToken);

    private LocalConsumptionStatistics Read(SourceKey source, DateTimeOffset asOf, bool includeCalendarTotals, CancellationToken cancellationToken)
    {
        if (source.Domain != MonitoringDomain.Agent) throw new ArgumentException("Consumption requires an agent source.");
        asOf = asOf.ToUniversalTime();
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(asOf, zone).DateTime);
        var today = StartOfDay(date, zone);
        var yesterday = StartOfDay(date.AddDays(-1), zone);
        var monday = StartOfDay(date.AddDays(-((int)date.DayOfWeek + 6) % 7), zone);
        ConsumptionRange[] ranges =
        [
            new(today, asOf), new(yesterday, today), new(monday, asOf),
            new(asOf.AddMinutes(-1), asOf), new(asOf.AddMinutes(-5), asOf), new(asOf.AddHours(-1), asOf),
            new(StartOfDay(date.AddDays(-6), zone), asOf)
        ];
        if (includeCalendarTotals)
        {
            var month = StartOfDay(new DateOnly(date.Year, date.Month, 1), zone);
            var year = StartOfDay(new DateOnly(date.Year, 1, 1), zone);
            ranges = [.. ranges, new(month, asOf), new(year, asOf)];
        }
        var (periods, consistent) = ReadPeriods(source, ranges, cancellationToken);
        return new(asOf, zone.Id, date, periods[0], periods[1], periods[2], periods[3], periods[4], periods[5])
        {
            ConsistentRead = consistent,
            LastSevenCalendarDays = periods[6],
            MonthToDate = includeCalendarTotals ? periods[7] : null,
            YearToDate = includeCalendarTotals ? periods[8] : null
        };
    }

    /// <summary>Bounded local calendar history; includes empty dates and excludes future event timestamps.
    /// The current date is clipped to asOf. No claim of complete historical log availability.</summary>
    public LocalDailyHistory ReadDays(SourceKey source, DateOnly fromInclusive, DateOnly toExclusive,
        DateTimeOffset asOf, CancellationToken cancellationToken = default)
    {
        if (source.Domain != MonitoringDomain.Agent) throw new ArgumentException("Consumption requires an agent source.");
        asOf = asOf.ToUniversalTime();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(asOf, zone).DateTime);
        var count = toExclusive.DayNumber - fromInclusive.DayNumber;
        if (count is < 1 or > 92 || fromInclusive.Year < 1970 || toExclusive > today.AddDays(1))
            throw new ArgumentException("Use 1–92 local days from 1970 through the current day.");
        var ranges = new ConsumptionRange[count];
        for (var n = 0; n < count; n++)
        {
            var date = fromInclusive.AddDays(n);
            var start = StartOfDay(date, zone);
            var end = StartOfDay(date.AddDays(1), zone);
            ranges[n] = new(start, end > asOf ? asOf : end);
        }
        var (periods, consistent) = ReadPeriods(source, ranges, cancellationToken);
        return new(asOf, zone.Id, fromInclusive, toExclusive,
            periods.Select((period, n) => new LocalDailyBucket(fromInclusive.AddDays(n), period)).ToImmutableArray(), consistent);
    }

    private (ImmutableArray<ConsumptionPeriod> Periods, bool Consistent) ReadPeriods(SourceKey source,
        ConsumptionRange[] ranges, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var batch = store as IConsumptionBatchReader;
        var totals = batch is not null ? batch.ReadTotalsBatch(source, ranges, cancellationToken) :
            ranges.Select(r =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (r.FromInclusive > r.ToExclusive) throw new InvalidOperationException("Invalid calendar interval.");
                return r.FromInclusive == r.ToExclusive ? new ConsumptionTotals(0, 0, 0, 0, 0) :
                    store.ReadTotals(source, r.FromInclusive, r.ToExclusive, cancellationToken);
            }).ToImmutableArray();
        if (totals.Length != ranges.Length) throw new InvalidOperationException("Invalid batch result.");
        return (ranges.Select((r, n) => new ConsumptionPeriod(r.FromInclusive, r.ToExclusive, totals[n])).ToImmutableArray(), batch is not null);
    }

    /// <summary>Earliest valid local time on or after midnight. For an overlap, use the earlier UTC instant.
    /// A skipped local date shares the following day's boundary. Supports ordinary time-zone transition gaps.</summary>
    public static DateTimeOffset StartOfDay(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            // Find the first valid instant after a midnight gap, then refine to tick precision.
            var invalid = local;
            var valid = local;
            do
            {
                if (valid - local >= TimeSpan.FromDays(2)) throw new InvalidOperationException("Unresolvable local date.");
                invalid = valid;
                valid = valid.AddMinutes(1);
            } while (zone.IsInvalidTime(valid));
            while (valid.Ticks - invalid.Ticks > 1)
            {
                var mid = new DateTime(invalid.Ticks + (valid.Ticks - invalid.Ticks) / 2, DateTimeKind.Unspecified);
                if (zone.IsInvalidTime(mid)) invalid = mid; else valid = mid;
            }
            local = valid;
        }
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}

public sealed record LocalDailyBucket(DateOnly Date, ConsumptionPeriod Period);
public sealed record LocalDailyHistory(DateTimeOffset AsOf, string TimeZoneId, DateOnly FromInclusive,
    DateOnly ToExclusive, ImmutableArray<LocalDailyBucket> Days, bool ConsistentRead);
