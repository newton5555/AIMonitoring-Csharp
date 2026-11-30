using AIMonitoring.Core;
using AIMonitoring.Runtime;
using AIMonitoring.Subscriptions.Codex;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QuotaRuntimeTests
{
    [Fact]
    public async Task AccountMismatchAndTransientFailureRetainOnlyOwnLastSuccess()
    {
        var a = new string('A', 64);
        var b = new string('B', 64);
        var first = new FakeClient(Reading(a, 20));
        var second = new FakeClient(Reading(b, 70));
        var sourceA = new CodexQuotaSource(a, first);
        var sourceB = new CodexQuotaSource(b, second);
        using var runtime = new MonitoringRuntime([sourceA, sourceB],
            NullLogger<MonitoringRuntime>.Instance, TimeProvider.System);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await runtime.StartAsync(timeout.Token);
        try
        {
            var initial = await Task.WhenAll(runtime.RefreshAsync(sourceA.Key, timeout.Token),
                runtime.RefreshAsync(sourceB.Key, timeout.Token));
            Assert.Equal(20d, Percent(initial[0]));
            Assert.Equal(70d, Percent(initial[1]));
            first.Reading = Reading(b, 99);
            var mismatch = await runtime.RefreshAsync(sourceA.Key, timeout.Token);
            Assert.Equal(nameof(CodexAccountIdentityException), mismatch.Error);
            Assert.Same(initial[0].LastSuccess, mismatch.LastSuccess);
            Assert.Equal(1, mismatch.ConsecutiveFailures);
            Assert.Equal(70d, Percent(runtime.Read().Single(s => s.Key == sourceB.Key)));
            first.Failure = new TimeoutException();
            var failed = await runtime.RefreshAsync(sourceA.Key, timeout.Token);
            Assert.Equal(nameof(TimeoutException), failed.Error);
            Assert.Equal(2, failed.ConsecutiveFailures);
            Assert.Same(initial[0].LastSuccess, failed.LastSuccess);
            first.Reading = Reading(a, 25);
            first.Failure = null;
            var recovered = await runtime.RefreshAsync(sourceA.Key, timeout.Token);
            Assert.Null(recovered.Error);
            Assert.Equal(0, recovered.ConsecutiveFailures);
            Assert.Equal(25d, Percent(recovered));
        }
        finally { await runtime.StopAsync(timeout.Token); }
    }

    private static CodexQuotaReading Reading(string account, double percent) =>
        new(account, new(DateTimeOffset.UtcNow, "fixture", [new("5h", percent, null)], null, null));
    private static double? Percent(SourceSnapshot snapshot) =>
        Assert.IsType<SubscriptionObservation>(snapshot.LastSuccess).Quotas.Single().UsedPercent;
    private sealed class FakeClient(CodexQuotaReading reading) : ICodexQuotaClient
    {
        public CodexQuotaReading Reading { get; set; } = reading;
        public Exception? Failure { get; set; }
        public ValueTask<CodexQuotaReading> ReadAsync(CancellationToken cancellationToken = default) =>
            Failure is { } error ? ValueTask.FromException<CodexQuotaReading>(error) : ValueTask.FromResult(Reading);
    }
}
