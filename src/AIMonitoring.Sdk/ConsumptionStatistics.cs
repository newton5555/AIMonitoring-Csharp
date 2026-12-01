using AIMonitoring.Core;

namespace AIMonitoring.Sdk;

public sealed record ConsumptionPeriod(DateTimeOffset FromInclusive, DateTimeOffset ToExclusive, ConsumptionTotals Totals)
{
    public long TotalTokens => checked(Totals.InputTokens + Totals.OutputTokens);
}

/// <summary>Event-time statistics, not instantaneous inference throughput. Late ingestion may revise prior ranges.
/// Each period is a separate ledger read; concurrent imports may change totals between reads.</summary>
public sealed record LocalConsumptionStatistics(DateTimeOffset AsOf, string TimeZoneId, DateOnly LocalDate,
    ConsumptionPeriod Today, ConsumptionPeriod Yesterday, ConsumptionPeriod WeekToDate,
    ConsumptionPeriod LastMinute, ConsumptionPeriod LastFiveMinutes, ConsumptionPeriod LastHour)
{
    public double RecentTokensPerSecond => LastMinute.TotalTokens / 60d;
}

/// <summary>Local-calendar boundaries in an explicit time zone. Week starts Monday.
/// No lifetime scan on each read; persisted lifetime totals are available in AgentObservation.</summary>
public sealed class ConsumptionStatistics(IConsumptionStore store, TimeProvider clock, TimeZoneInfo zone)
{
    public LocalConsumptionStatistics Read(SourceKey source, CancellationToken cancellationToken = default) =>
        Read(source, clock.GetUtcNow(), cancellationToken);

    public LocalConsumptionStatistics Read(SourceKey source, DateTimeOffset asOf, CancellationToken cancellationToken = default)
    {
        if (source.Domain != MonitoringDomain.Agent) throw new ArgumentException("Consumption requires an agent source.");
        asOf = asOf.ToUniversalTime();
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(asOf, zone).DateTime);
        var today = StartOfDay(date, zone);
        var yesterday = StartOfDay(date.AddDays(-1), zone);
        var monday = StartOfDay(date.AddDays(-((int)date.DayOfWeek + 6) % 7), zone);
        ConsumptionPeriod Period(DateTimeOffset from, DateTimeOffset to)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A skipped calendar day or exact midnight is an empty interval, not an invalid SQL range.
            if (from == to) return new(from, to, new(0, 0, 0, 0, 0));
            if (from > to) throw new InvalidOperationException("Invalid local calendar boundary.");
            return new(from, to, store.ReadTotals(source, from, to, cancellationToken));
        }
        return new(asOf, zone.Id, date, Period(today, asOf), Period(yesterday, today), Period(monday, asOf),
            Period(asOf.AddMinutes(-1), asOf), Period(asOf.AddMinutes(-5), asOf), Period(asOf.AddHours(-1), asOf));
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
