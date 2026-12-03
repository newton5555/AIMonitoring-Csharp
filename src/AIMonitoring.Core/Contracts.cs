using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace AIMonitoring.Core;

public enum MonitoringDomain { Agent, Subscription }
public enum SessionActivity { Unknown, Idle, Working, NeedsUser }
public readonly record struct SourceKey(MonitoringDomain Domain, string Provider, string Subject);
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$kind")]
[JsonDerivedType(typeof(AgentObservation), "agent")]
[JsonDerivedType(typeof(SubscriptionObservation), "subscription")]
public abstract record Observation(DateTimeOffset ObservedAt);
public sealed record AgentProcess(int ProcessId);
public enum AgentSessionKind { Unknown, Interactive, Subagent, Automation }
public sealed record AgentSession(string SessionId, string? Project, SessionActivity Activity)
{
    public AgentSessionKind Kind { get; init; }
    public DateTimeOffset? LastActivityAt { get; init; }
}
/// <summary>Coverage of the current collection, not a guarantee of complete historical data.</summary>
public sealed record AgentCollectionCoverage(int DiscoveredFiles, int FailedFiles, int DeferredFiles);
/// <summary>Observed local credit usage, not tokens or authoritative subscription deductions.</summary>
public sealed record CreditUsagePeriod(decimal Credits, decimal BillableCredits, decimal NonBillableCredits,
    decimal? OriginalCredits, long Requests, long BillableRequests);
public sealed record AgentCreditUsage(string Edition, string TimeZoneId, DateOnly LocalDate,
    CreditUsagePeriod? Today, CreditUsagePeriod? LastSevenDays, bool Complete)
{
    public CreditUsagePeriod? Yesterday { get; init; }
    public CreditUsagePeriod? MonthToDate { get; init; }
    public CreditUsagePeriod? YearToDate { get; init; }
}

public sealed record AgentObservation(DateTimeOffset ObservedAt, ImmutableArray<AgentSession> Sessions,
    long? InputTokens, long? OutputTokens) : Observation(ObservedAt)
{
    public AgentCollectionCoverage? Coverage { get; init; }
    /// <summary>Optional persisted all-time totals for this source, not account quota.</summary>
    public ConsumptionTotals? RecordedConsumption { get; init; }
    public AgentCreditUsage? CreditUsage { get; init; }
    public ImmutableArray<AgentProcess> Processes { get; init; } = ImmutableArray<AgentProcess>.Empty;
}
/// <summary>UsedPercent is in percentage points (0–100); unknown is null.</summary>
public sealed record QuotaWindow(string Name, double? UsedPercent, DateTimeOffset? ResetsAt)
{
    public TimeSpan? Duration { get; init; }
    public string? LimitId { get; init; }
    public string? Slot { get; init; }
}
public sealed record SubscriptionCredits(decimal? Balance, bool? HasCredits, bool? Unlimited);
/// <summary>Provider-reported credit amounts; missing values are unknown, not zero.</summary>
public sealed record CreditQuotaBucket(decimal? Total, decimal? Used, decimal? Remaining,
    decimal? UsedPercent, string Unit, bool? Available);
/// <summary>Separate account pools; never add them to local transcript credits or treat expiry as a confirmed reset.</summary>
public sealed record CreditAccountQuota(string Edition, string? Plan, CreditQuotaBucket? Included,
    CreditQuotaBucket? AddOn, CreditQuotaBucket? Organization, decimal? OverallUsedPercent,
    DateTimeOffset? ExpiresAt, bool? QuotaExceeded, bool? Prorated);
public sealed record AccountTokenDay(DateOnly Date, long Tokens);
public sealed record SubscriptionObservation(DateTimeOffset ObservedAt, string? Plan,
    ImmutableArray<QuotaWindow> Quotas, decimal? Balance, string? Currency) : Observation(ObservedAt)
{
    public SubscriptionCredits? Credits { get; init; }
    public CreditAccountQuota? CreditQuota { get; init; }
    public long? AvailableResetCredits { get; init; }
    // Live account usage is not quota history or a local consumption event.
    [JsonIgnore]
    public ImmutableArray<AccountTokenDay>? AccountTokenDays { get; init; }
    public bool? OrdinaryUsageAllowed { get; init; }
}
public sealed record SourceSnapshot(SourceKey Key, Observation? LastSuccess,
    DateTimeOffset? LastAttempt, string? Error, long Version)
{
    public bool Enabled { get; init; } = true;
    public long Generation { get; init; }
    public int ConsecutiveFailures { get; init; }
    public DateTimeOffset? NextRefreshAt { get; init; }
}

/// <summary>One independently scheduled source. Implementations must honor cancellation and never return credentials.</summary>
public interface IMonitoringSource
{
    SourceKey Key { get; }
    TimeSpan Interval { get; }
    ValueTask<Observation> CollectAsync(CancellationToken cancellationToken);
}
public interface IAgentSource : IMonitoringSource;
public interface ISubscriptionSource : IMonitoringSource;
public interface IMonitoringReader
{
    ImmutableArray<SourceSnapshot> Read();
}

public interface IMonitoringController
{
    /// <summary>Changes runtime enablement. Disabling invalidates results and requests cancellation; it does not forcibly terminate provider code.</summary>
    void SetEnabled(SourceKey key, bool enabled);
    /// <summary>Coalesces queued and running refreshes. Caller cancellation cancels only the caller's wait.</summary>
    Task<SourceSnapshot> RefreshAsync(SourceKey key, CancellationToken cancellationToken = default);
}

public interface IMonitoringChanges
{
    /// <summary>Initial and subsequent latest-state views. Slow consumers may miss intermediate versions; this is not an event ledger.</summary>
    IAsyncEnumerable<ImmutableArray<SourceSnapshot>> WatchAsync(CancellationToken cancellationToken = default);
}
