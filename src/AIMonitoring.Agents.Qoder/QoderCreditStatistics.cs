using AIMonitoring.Core;

namespace AIMonitoring.Agents.Qoder;

public sealed record QoderDailyCredits(DateOnly Date, CreditUsagePeriod Period);
public sealed record QoderDailyHistory(DateTimeOffset AsOf, string TimeZoneId,
    DateOnly FromInclusive, DateOnly ToExclusive, QoderDailyCredits[] Days, bool ConsistentRead);

/// <summary>Calendar statistics on the independent decimal Credit ledger.</summary>
public sealed class QoderCreditStatistics(QoderCreditLedger ledger, TimeZoneInfo zone)
{
    private DateTimeOffset Start(DateOnly day) => LocalCalendar.StartOfDay(day, zone);

    public AgentCreditUsage Read(QoderEdition edition, DateTimeOffset now, bool complete, CancellationToken ct)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        if (!complete) return new(edition == QoderEdition.China ? "cn" : "global", zone.Id, date, null, null, false);
        var start = Start(date);
        ConsumptionRange[] periods =
        [
            new(start, now), new(Start(date.AddDays(-1)), start),
            new(Start(date.AddDays(-6)), now), new(Start(new(date.Year, date.Month, 1)), now),
            new(Start(new(date.Year, 1, 1)), now)
        ];
        var totals = ledger.ReadBatch(edition, periods, ct);
        return new(edition == QoderEdition.China ? "cn" : "global", zone.Id, date, Map(totals[0]), Map(totals[2]), true)
        { Yesterday = Map(totals[1]), MonthToDate = Map(totals[3]), YearToDate = Map(totals[4]) };
    }

    public QoderDailyHistory ReadDays(QoderEdition edition, DateOnly from, DateOnly to, DateTimeOffset now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var count = to.DayNumber - from.DayNumber;
        if (count is < 1 or > 92 || from.Year < 1970 || to > today.AddDays(1))
            throw new ArgumentException("Use 1–92 local days from 1970 through the current day.");
        var dates = Enumerable.Range(0, count).Select(from.AddDays).ToArray();
        var ranges = dates.Select(day =>
        {
            var end = Start(day.AddDays(1));
            return new ConsumptionRange(Start(day), end > now ? now : end);
        }).ToArray();
        var totals = ledger.ReadBatch(edition, ranges, ct);
        return new(now, zone.Id, from, to,
            dates.Select((day, i) => new QoderDailyCredits(day, Map(totals[i]))).ToArray(), true);
    }

    private static CreditUsagePeriod Map(QoderCreditTotals t) =>
        new(t.Credits, t.BillableCredits, t.NonBillableCredits, t.OriginalCredits, t.Requests, t.BillableRequests);
}
