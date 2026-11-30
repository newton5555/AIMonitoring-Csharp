using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Codex;

public interface ICodexQuotaClient
{
    ValueTask<CodexQuotaReading> ReadAsync(CancellationToken cancellationToken = default);
}

public sealed class CodexAccountIdentityException() : InvalidOperationException(
    "Quota response account is missing or differs from the configured account.");

/// <summary>Fixed-account source. Refuses to publish if the active Codex account changes
/// or the installed app-server does not return the response account ID.</summary>
public sealed class CodexQuotaSource : ISubscriptionSource
{
    private readonly ICodexQuotaClient _client;
    public CodexQuotaSource(string accountKey, ICodexQuotaClient client, TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(accountKey);
        ArgumentNullException.ThrowIfNull(client);
        if (accountKey.Length != 64 || !accountKey.All(Uri.IsHexDigit))
            throw new ArgumentException("Expected a Codex account key.", nameof(accountKey));
        Key = new(MonitoringDomain.Subscription, "codex", accountKey.ToUpperInvariant());
        _client = client;
        Interval = interval ?? TimeSpan.FromMinutes(5);
    }
    public SourceKey Key { get; }
    public TimeSpan Interval { get; }

    public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        var reading = await _client.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (!string.Equals(reading.AccountKey, Key.Subject, StringComparison.Ordinal))
            throw new CodexAccountIdentityException();
        return reading.Observation;
    }
}
