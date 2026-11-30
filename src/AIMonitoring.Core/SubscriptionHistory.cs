using System.Collections.Immutable;

namespace AIMonitoring.Core;

public sealed record SubscriptionHistoryQuery(SourceKey Account, DateTimeOffset FromInclusive,
    DateTimeOffset ToExclusive, int PageSize = 500, DateTimeOffset? After = null);
public sealed record SubscriptionHistoryPage(ImmutableArray<SubscriptionObservation> Observations,
    DateTimeOffset? NextAfter);

/// <summary>Stores successful, account-bound observations only. History is a sampled timeline,
/// not an exact usage ledger. All timestamps are UTC; repeated observations are idempotent.</summary>
public interface ISubscriptionHistoryStore
{
    void Append(SourceKey account, SubscriptionObservation observation, CancellationToken cancellationToken = default);
    SubscriptionHistoryPage Read(SubscriptionHistoryQuery query, CancellationToken cancellationToken = default);
}
