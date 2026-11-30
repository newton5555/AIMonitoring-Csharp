using System.Collections.Immutable;
using AIMonitoring.Core;
using AIMonitoring.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class SchedulingTests
{
    [Fact]
    public void RetryIsExponentialCappedAndSuccessResetsSchedule()
    {
        var now = DateTimeOffset.UnixEpoch;
        var interval = TimeSpan.FromSeconds(10);
        var options = new MonitoringRuntimeOptions { MaxRetryDelay = TimeSpan.FromSeconds(60) };
        Assert.Equal(now.AddSeconds(20), RefreshSchedule.Next(now, interval, 1, null, options));
        Assert.Equal(now.AddSeconds(40), RefreshSchedule.Next(now, interval, 2, null, options));
        Assert.Equal(now.AddSeconds(60), RefreshSchedule.Next(now, interval, 100, null, options));
        Assert.Equal(now.AddSeconds(10), RefreshSchedule.Next(now, interval, 0, null, options));
        Assert.Equal(now.AddMinutes(2), RefreshSchedule.Next(now, TimeSpan.FromMinutes(2), 1, null, options));
    }

    [Fact]
    public void FutureQuotaResetAdvancesScheduleButExpiredResetDoesNot()
    {
        var now = DateTimeOffset.UnixEpoch;
        var options = new MonitoringRuntimeOptions();
        var account = new SubscriptionObservation(now, "test",
            [new("expired", 100, now.AddSeconds(-1)), new("weekly", 90, now.AddSeconds(10))], null, null);
        Assert.Equal(now.AddSeconds(15), RefreshSchedule.Next(now, TimeSpan.FromMinutes(5), 0, account, options));
        Assert.Equal(now.AddMinutes(6), RefreshSchedule.Next(now.AddMinutes(1), TimeSpan.FromMinutes(5), 0, account, options));
        Assert.Equal(now.AddMinutes(10), RefreshSchedule.Next(now, TimeSpan.FromMinutes(5), 1, account, options));
    }

    [Fact]
    public async Task WatchIsBoundedAndIndependentAcrossSubscribers()
    {
        var source = new CountingSource();
        using var runtime = new MonitoringRuntime([source], NullLogger<MonitoringRuntime>.Instance, TimeProvider.System);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await runtime.StartAsync(timeout.Token);
        try
        {
            await using var slow = runtime.WatchAsync(timeout.Token).GetAsyncEnumerator();
            using var caller = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            await using var fast = runtime.WatchAsync(caller.Token).GetAsyncEnumerator();
            Assert.True(await slow.MoveNextAsync());
            Assert.True(await fast.MoveNextAsync());
            caller.Cancel();
            for (var i = 0; i < 50; i++)
            {
                runtime.SetEnabled(source.Key, false);
                runtime.SetEnabled(source.Key, true);
                await runtime.RefreshAsync(source.Key, timeout.Token);
            }
            Assert.True(await slow.MoveNextAsync());
            Assert.Equal(100L, Assert.Single(slow.Current).Generation);
            Assert.True(Assert.Single(slow.Current).Enabled);
            Assert.Equal(1, source.PeakConcurrency);
        }
        finally { await runtime.StopAsync(timeout.Token); }
    }

    [Fact]
    public async Task ManualRefreshBypassesBackoffAndRecoveryClearsFailures()
    {
        var source = new CountingSource { Fail = true };
        using var runtime = new MonitoringRuntime([source], NullLogger<MonitoringRuntime>.Instance, TimeProvider.System);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await runtime.StartAsync(timeout.Token);
        try
        {
            var failure = await runtime.RefreshAsync(source.Key, timeout.Token);
            Assert.True(failure.ConsecutiveFailures > 0);
            Assert.NotNull(failure.Error);
            source.Fail = false;
            var success = await runtime.RefreshAsync(source.Key, timeout.Token);
            Assert.Equal(0, success.ConsecutiveFailures);
            Assert.Null(success.Error);
            Assert.NotNull(success.LastSuccess);
        }
        finally { await runtime.StopAsync(timeout.Token); }
    }

    private sealed class CountingSource : IAgentSource
    {
        private int _active;
        private int _peak;
        public int PeakConcurrency => Volatile.Read(ref _peak);
        public bool Fail { get; set; }
        public SourceKey Key => new(MonitoringDomain.Agent, "test", "local");
        public TimeSpan Interval => TimeSpan.FromHours(1);
        public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _active);
            if (active > Volatile.Read(ref _peak)) Volatile.Write(ref _peak, active);
            try
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                if (Fail) throw new InvalidOperationException("test failure");
                return new AgentObservation(DateTimeOffset.UtcNow, ImmutableArray<AgentSession>.Empty, 1, 1);
            }
            finally { Interlocked.Decrement(ref _active); }
        }
    }
}
