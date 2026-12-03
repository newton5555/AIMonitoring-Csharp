using AIMonitoring.Core;

namespace AIMonitoring.Agents.Qoder;

/// <summary>One explicitly selected Qoder CLI home. Local ledger is never a subscription balance.</summary>
public sealed class QoderCreditSource : IAgentSource
{
    private readonly QoderCreditScanner _scanner;
    private readonly QoderCreditLedger _ledger;
    private readonly TimeProvider _clock;
    private readonly QoderCreditStatistics _statistics;
    private readonly QoderEdition _edition;

    public QoderCreditSource(string home, string database, SourceKey key, TimeZoneInfo zone,
        QoderEdition edition = QoderEdition.Global, TimeProvider? clock = null)
        : this(home, new QoderCreditLedger(database), key, zone, edition, clock) { }

    public QoderCreditSource(string home, QoderCreditLedger ledger, SourceKey key, TimeZoneInfo zone,
        QoderEdition edition = QoderEdition.Global, TimeProvider? clock = null)
    {
        if (key.Domain != MonitoringDomain.Agent || key.Provider != "qoder" ||
            string.IsNullOrWhiteSpace(key.Subject)) throw new ArgumentException("Qoder source required.", nameof(key));
        if (!Enum.IsDefined(edition)) throw new ArgumentException("Invalid Qoder edition.");
        Key = key;
        _edition = edition;
        _clock = clock ?? TimeProvider.System;
        _ledger = ledger;
        _statistics = new(ledger, zone);
        _scanner = new QoderCreditScanner(home, edition, _ledger);
    }

    public SourceKey Key { get; }
    public TimeSpan Interval => TimeSpan.FromSeconds(60);
    public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        var scan = _scanner.Scan(cancellationToken: cancellationToken);
        var now = _clock.GetUtcNow();
        // A partial initial scan cannot establish a complete period, including zero.
        var complete = scan.Complete && scan.DiscoveredFiles > 0;
        return ValueTask.FromResult<Observation>(new AgentObservation(now, [], null, null)
        {
            Coverage = new(scan.DiscoveredFiles, scan.FailedFiles, scan.DeferredFiles),
            CreditUsage = _statistics.Read(_edition, now, complete, cancellationToken)
        });
    }

}
