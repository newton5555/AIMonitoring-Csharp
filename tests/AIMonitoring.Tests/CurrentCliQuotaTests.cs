using AIMonitoring.Core;
using AIMonitoring.Subscriptions.Codex;
using AIMonitoring.Sdk;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class CurrentCliQuotaTests
{
    [Fact]
    public async Task UnboundWindowsAreAvailableWithoutAccountHistoryContract()
    {
        var observation = new SubscriptionObservation(DateTimeOffset.UtcNow, "plus",
            [new("5h", 25, null) { Duration = TimeSpan.FromHours(5) },
             new("weekly", 60, null) { Duration = TimeSpan.FromDays(7) }], null, null);
        var source = new CodexCurrentQuotaSource(new Client(new(null, observation)));
        Assert.Equal("current-cli", source.Key.Subject);
        Assert.Equal(MonitoringDomain.Subscription, source.Key.Domain);
        Assert.False((IMonitoringSource)source is ISubscriptionSource);
        Assert.Same(observation, await source.CollectAsync(default));
    }

    [Fact]
    public async Task MissingPercentagesAreNotPublishedAsSuccessfulQuota()
    {
        var observation = new SubscriptionObservation(DateTimeOffset.UtcNow, null,
            [new("5h", null, null)], null, null);
        var source = new CodexCurrentQuotaSource(new Client(new(null, observation)));
        await Assert.ThrowsAsync<InvalidDataException>(async () => { await source.CollectAsync(default); });
    }

    [Fact]
    public void CurrentCliAndExplicitAccountListCannotBeCombined()
    {
        var root = Path.GetTempPath();
        var options = new LocalMonitoringOptions(new(Path.Combine(root,"usage.db"),root),
            CodexAccounts: new([]), CodexCurrentExecutable: Path.Combine(root,"codex.exe"));
        Assert.Throws<ArgumentException>(() => options.Validate());
    }

    private sealed class Client(CodexQuotaReading reading) : ICodexQuotaClient
    {
        public ValueTask<CodexQuotaReading> ReadAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(reading);
    }
}
