using System.Collections.Immutable;

namespace AIMonitoring.Core;

public enum MonitoringDomain { Agent, Subscription }
public enum SessionActivity { Unknown, Idle, Working, NeedsUser }
public readonly record struct SourceKey(MonitoringDomain Domain, string Provider, string Subject);
public abstract record Observation(DateTimeOffset ObservedAt);
public sealed record AgentSession(string SessionId, string? Project, SessionActivity Activity);
public sealed record AgentObservation(DateTimeOffset ObservedAt, ImmutableArray<AgentSession> Sessions,
    long? InputTokens, long? OutputTokens) : Observation(ObservedAt);
public sealed record QuotaWindow(string Name, double? UsedPercent, DateTimeOffset? ResetsAt);
public sealed record SubscriptionObservation(DateTimeOffset ObservedAt, string? Plan,
    ImmutableArray<QuotaWindow> Quotas, decimal? Balance, string? Currency) : Observation(ObservedAt);
public sealed record SourceSnapshot(SourceKey Key, Observation? LastSuccess,
    DateTimeOffset? LastAttempt, string? Error, long Version);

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
