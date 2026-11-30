using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions;

/// <summary>Persist each successful account-bound provider observation before publishing it.
/// Failed reads are not observations. Storage failure is a collection failure.
/// A committed sample may survive a concurrent disable/stop that suppresses publication.</summary>
public sealed class RecordedSubscriptionSource(ISubscriptionSource source, ISubscriptionHistoryStore history)
    : ISubscriptionSource
{
    public SourceKey Key => source.Key;
    public TimeSpan Interval => source.Interval;
    public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        var observation = await source.CollectAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (observation is not SubscriptionObservation subscription)
            throw new InvalidOperationException("Expected a subscription observation.");
        history.Append(Key, subscription, cancellationToken);
        return subscription;
    }
}
