using AIMonitoring.Core;

namespace AIMonitoring.Agents.Qoder;

/// <summary>One explicitly selected international CLI home. Local ledger is never a subscription balance.</summary>
public sealed class QoderCreditSource : IAgentSource
{
    private readonly QoderCreditScanner _scanner;
    private readonly QoderCreditLedger _ledger;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _zone;
    private readonly QoderEdition _edition;

    public QoderCreditSource(string home, string database, SourceKey key, TimeZoneInfo zone,
        QoderEdition edition = QoderEdition.Global, TimeProvider? clock = null)
    {
        if (key.Domain != MonitoringDomain.Agent || key.Provider != "qoder" ||
            string.IsNullOrWhiteSpace(key.Subject)) throw new ArgumentException("Qoder source required.", nameof(key));
        if (edition != QoderEdition.Global) throw new NotSupportedException("Qoder China is not verified.");
        Key = key;
        _edition = edition;
        _zone = zone;
        _clock = clock ?? TimeProvider.System;
        _ledger = new QoderCreditLedger(database);
        _scanner = new QoderCreditScanner(home, edition, _ledger);
    }

    public SourceKey Key { get; }
    public TimeSpan Interval => TimeSpan.FromSeconds(60);
    public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        var scan = _scanner.Scan(cancellationToken: cancellationToken);
        var now = _clock.GetUtcNow();
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _zone).DateTime);
        var today = _ledger.Read(_edition, Start(date), now, cancellationToken);
        var seven = _ledger.Read(_edition, Start(date.AddDays(-6)), now, cancellationToken);
        // A partial initial scan cannot establish a complete period, including zero.
        var complete = scan.Complete && scan.DiscoveredFiles > 0;
        return ValueTask.FromResult<Observation>(new AgentObservation(now, [], null, null)
        {
            Coverage = new(scan.DiscoveredFiles, scan.FailedFiles, scan.DeferredFiles),
            CreditUsage = new("global", _zone.Id, date,
                complete ? Map(today) : null, complete ? Map(seven) : null, complete)
        });
    }

    private DateTimeOffset Start(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // A calendar day can begin in a DST gap. Advance only within that day.
        while (_zone.IsInvalidTime(local) && DateOnly.FromDateTime(local) == date) local = local.AddMinutes(1);
        if (_zone.IsAmbiguousTime(local))
            return new DateTimeOffset(local, _zone.GetAmbiguousTimeOffsets(local).Max()).ToUniversalTime();
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, _zone), TimeSpan.Zero);
    }

    private static CreditUsagePeriod Map(QoderCreditTotals total) =>
        new(total.Credits, total.BillableCredits, total.NonBillableCredits, total.OriginalCredits,
            total.Requests, total.BillableRequests);
}
