using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions;

/// <summary>Adapter for an authorized account query; no credentials are stored by the runtime.</summary>
public sealed class SubscriptionSource(string provider, string accountId,
    Func<CancellationToken, ValueTask<SubscriptionObservation>> query, TimeSpan interval) : ISubscriptionSource
{
    public SourceKey Key { get; } = new(MonitoringDomain.Subscription, provider, accountId);
    public TimeSpan Interval => interval;
    public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken) =>
        await query(cancellationToken).ConfigureAwait(false);
}
