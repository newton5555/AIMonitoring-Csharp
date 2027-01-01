using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Qoder;

/// <summary>Live-only current CLI account, never bound to a local transcript or history identity.</summary>
public sealed class QoderCliQuotaSource(string? executable, TimeProvider clock, string edition = "global") : IMonitoringSource
{
    public const string SourceId = "current-cli";
    public SourceKey Key { get; } = new(MonitoringDomain.Subscription, "qoder", SourceId);
    public TimeSpan Interval => TimeSpan.FromMinutes(5);

    public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = QoderCliDiscovery.Find(executable, edition) ?? throw new QoderCliNotInstalledException();
        return await new QoderCliQuotaClient(path, clock, edition).ReadAsync(cancellationToken).ConfigureAwait(false);
    }
}
