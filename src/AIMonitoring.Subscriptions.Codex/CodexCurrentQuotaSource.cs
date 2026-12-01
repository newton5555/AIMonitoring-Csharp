using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Codex;

/// <summary>Live-only current CLI quota. Does not require an account ID and deliberately
/// does not implement ISubscriptionSource, so it cannot write account-bound history.</summary>
public sealed class CodexCurrentQuotaSource(ICodexQuotaClient client, TimeSpan? interval = null) : IMonitoringSource
{
    public const string SourceId = "current-cli";
    public SourceKey Key { get; } = new(MonitoringDomain.Subscription, "codex", SourceId);
    public TimeSpan Interval { get; } = interval ?? TimeSpan.FromMinutes(5);

    public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        var reading = await client.ReadAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!reading.Observation.Quotas.Any(q => q.UsedPercent is not null))
            throw new InvalidDataException("No usable current CLI quota windows.");
        return reading.Observation;
    }
}
