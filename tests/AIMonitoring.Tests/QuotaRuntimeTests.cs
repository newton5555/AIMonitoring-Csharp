using AIMonitoring.Core;
using AIMonitoring.Runtime;
using AIMonitoring.Subscriptions.Codex;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QuotaRuntimeTests
{
    [Fact]
    public async Task FourSourcesRecoverAcrossVirtualDayWithoutCrossingAccounts()
    {
        var start = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(start);
        var sources = new[] { "codex", "claude", "antigravity", "qoder" }
            .Select((name, i) => new DailySource(name, i, clock)).ToArray();
        using var runtime = new MonitoringRuntime(sources, NullLogger<MonitoringRuntime>.Instance, clock,
            new() { MaxConcurrentCollections = 2 });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await runtime.StartAsync(timeout.Token);
        try
        {
            for (var minute = 0; minute <= 1440; minute++)
            {
                if (minute > 0) clock.Advance(TimeSpan.FromMinutes(1));
                var frames = await Task.WhenAll(sources.Select(s => runtime.RefreshAsync(s.Key, timeout.Token)));
                for (var i = 0; i < frames.Length; i++)
                {
                    var frame = frames[i];
                    Assert.Equal(sources[i].Key, frame.Key);
                    Assert.Equal((double)i, Percent(frame));
                    var outage = minute % 60 is >= 45 and <= 56;
                    Assert.Equal(outage ? nameof(EndOfStreamException) : null, frame.Error);
                    Assert.Equal(outage ? minute % 60 - 44 : 0, frame.ConsecutiveFailures);
                    Assert.Equal(start.AddMinutes(outage ? minute - minute % 60 + 44 : minute), frame.LastSuccess!.ObservedAt);
                    Assert.True(frame.NextRefreshAt > clock.GetUtcNow());
                }
            }
        }
        finally { await runtime.StopAsync(CancellationToken.None); }
    }

    private sealed class DailySource(string name, int index, TimeProvider clock) : IMonitoringSource
    {
        public SourceKey Key => new(MonitoringDomain.Subscription, name, "fixture");
        // Explicit minute-by-minute requests keep the number of retries deterministic.
        public TimeSpan Interval => TimeSpan.FromHours(1);
        public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            var now = clock.GetUtcNow();
            if (now.Minute is >= 45 and <= 56) throw new EndOfStreamException();
            return ValueTask.FromResult<Observation>(new SubscriptionObservation(now, null,
                [new("weekly", index, null)], null, null));
        }
    }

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
