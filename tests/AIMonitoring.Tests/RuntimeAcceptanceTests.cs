using System.Collections.Immutable;
using System.Threading.Channels;
using AIMonitoring.Core;
using AIMonitoring.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class RuntimeAcceptanceTests
{
    [Fact]
    public async Task AutomaticBackoffAndQuotaResetFollowInjectedClock()
    {
        var clock = new TrackingClock();
        var source = new ClockAccountSource(clock);
        using var runtime = new MonitoringRuntime([source], NullLogger<MonitoringRuntime>.Instance, clock);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var start = clock.GetUtcNow();
        await runtime.StartAsync(timeout.Token);
        try
        {
            await clock.WaitForTimerAsync(TimeSpan.FromMinutes(2), timeout.Token);
            var failed = Assert.Single(runtime.Read());
            Assert.Equal(1, failed.ConsecutiveFailures);
            Assert.Equal(start.AddMinutes(2), failed.NextRefreshAt);
            clock.Advance(TimeSpan.FromSeconds(119));
            Assert.Equal(1, source.Calls);
            clock.Advance(TimeSpan.FromSeconds(1));

            await clock.WaitForTimerAsync(TimeSpan.FromSeconds(15), timeout.Token);
            var recovered = Assert.Single(runtime.Read());
            Assert.Equal(0, recovered.ConsecutiveFailures);
            Assert.Null(recovered.Error);
            Assert.Equal(start.AddSeconds(135), recovered.NextRefreshAt);
            clock.Advance(TimeSpan.FromSeconds(14));
            Assert.Equal(2, source.Calls);
            clock.Advance(TimeSpan.FromSeconds(1));

            await clock.WaitForTimerAsync(TimeSpan.FromMinutes(1), timeout.Token);
            Assert.Equal(3, source.Calls);
            Assert.Equal(start.AddSeconds(195), Assert.Single(runtime.Read()).NextRefreshAt);
        }
        finally { await runtime.StopAsync(timeout.Token); }
    }

    [Fact]
    public async Task CollectionDeadlineCancelsProviderWithoutLosingLastSuccess()
    {
        var clock = new TrackingClock();
        var source = new DeadlineSource(clock);
        using var runtime = new MonitoringRuntime([source], NullLogger<MonitoringRuntime>.Instance, clock,
            new() { CollectionTimeout = TimeSpan.FromSeconds(5) });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await runtime.StartAsync(timeout.Token);
        try
        {
            await clock.WaitForTimerAsync(TimeSpan.FromHours(1), timeout.Token);
            var last = Assert.Single(runtime.Read()).LastSuccess;
            var refresh = runtime.RefreshAsync(source.Key, timeout.Token);
            await source.Entered.Task.WaitAsync(timeout.Token);
            clock.Advance(TimeSpan.FromSeconds(5));
            var failed = await refresh;
            Assert.NotNull(failed.Error);
            Assert.Equal(1, failed.ConsecutiveFailures);
            Assert.Same(last, failed.LastSuccess);
            Assert.True(source.Cancelled.Task.IsCompletedSuccessfully);
        }
        finally { await runtime.StopAsync(timeout.Token); }
    }

    [Fact]
    public async Task MultiSourceStressKeepsConcurrencyBoundedAndRecovers()
    {
        var meter = new Meter();
        var sources = Enumerable.Range(0, 12).Select(i => new StressSource(i, meter)).ToArray();
        using var runtime = new MonitoringRuntime(sources, NullLogger<MonitoringRuntime>.Instance,
            TimeProvider.System, new() { MaxConcurrentCollections = 4 });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await runtime.StartAsync(timeout.Token);
        try
        {
            for (var wave = 0; wave < 100; wave++)
            {
                // Three consumers per source. They can share work but cannot
                // execute concurrently against the same provider instance.
                await Task.WhenAll(sources.SelectMany(source => Enumerable.Range(0, 3)
                    .Select(_ => runtime.RefreshAsync(source.Key, timeout.Token))));
                if (wave % 10 == 0)
                {
                    foreach (var source in sources)
                    {
                        runtime.SetEnabled(source.Key, false);
                        runtime.SetEnabled(source.Key, true);
                    }
                }
            }
            foreach (var source in sources) source.FailuresEnabled = false;
            await Task.WhenAll(sources.Select(s => runtime.RefreshAsync(s.Key, timeout.Token)));
            Assert.All(runtime.Read(), snapshot =>
            {
                Assert.NotNull(snapshot.LastSuccess);
                Assert.Null(snapshot.Error);
                Assert.Equal(0, snapshot.ConsecutiveFailures);
            });
            Assert.All(sources, source =>
            {
                Assert.True(source.Calls >= 100);
                Assert.Equal(1, source.Peak);
            });
            Assert.InRange(meter.Peak, 1, 4);
        }
        finally { await runtime.StopAsync(timeout.Token); }
        Assert.Equal(0, meter.Active);
    }

    [Fact]
    public async Task StopCancelsWaitersEvenWhenProviderDoesNotCooperate()
    {
        var source = new StuckSource();
        using var runtime = new MonitoringRuntime([source], NullLogger<MonitoringRuntime>.Instance, TimeProvider.System);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await runtime.StartAsync(timeout.Token);
        try
        {
            await source.Entered.Task.WaitAsync(timeout.Token);
            var refresh = runtime.RefreshAsync(source.Key);
            await using var watcher = runtime.WatchAsync(timeout.Token).GetAsyncEnumerator();
            Assert.True(await watcher.MoveNextAsync());
            using var stopDeadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            var stopping = runtime.StopAsync(stopDeadline.Token);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh.WaitAsync(timeout.Token));
            await stopping.WaitAsync(timeout.Token);
            Assert.False(await watcher.MoveNextAsync());
            Assert.False(runtime.ExecuteTask!.IsCompleted);
            source.Release.TrySetResult();
            await runtime.ExecuteTask.WaitAsync(timeout.Token);
            Assert.Equal(0L, Assert.Single(runtime.Read()).Version);
        }
        finally
        {
            source.Release.TrySetResult();
            await runtime.StopAsync(timeout.Token);
        }
    }

    private sealed class TrackingClock : TimeProvider
    {
        private readonly FakeTimeProvider _fake = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        private readonly Channel<TimeSpan> _timers = Channel.CreateUnbounded<TimeSpan>();
        public override DateTimeOffset GetUtcNow() => _fake.GetUtcNow();
        public override long GetTimestamp() => _fake.GetTimestamp();
        public override long TimestampFrequency => _fake.TimestampFrequency;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = _fake.CreateTimer(callback, state, dueTime, period);
            _timers.Writer.TryWrite(dueTime);
            return timer;
        }
        public void Advance(TimeSpan duration) => _fake.Advance(duration);
        public async Task WaitForTimerAsync(TimeSpan due, CancellationToken ct)
        {
            while (await _timers.Reader.ReadAsync(ct) != due) { }
        }
    }

    private sealed class ClockAccountSource(TimeProvider clock) : ISubscriptionSource
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public SourceKey Key => new(MonitoringDomain.Subscription, "clock", "account");
        public TimeSpan Interval => TimeSpan.FromMinutes(1);
        public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            var count = Interlocked.Increment(ref _calls);
            if (count == 1) throw new InvalidOperationException("test failure");
            var now = clock.GetUtcNow();
            var quota = new QuotaWindow("test", 50, count == 2 ? now.AddSeconds(10) : null);
            return ValueTask.FromResult<Observation>(new SubscriptionObservation(now, "test", [quota], null, null));
        }
    }

    private sealed class DeadlineSource(TimeProvider clock) : IAgentSource
    {
        private int _calls;
        public SourceKey Key => new(MonitoringDomain.Agent, "deadline", "local");
        public TimeSpan Interval => TimeSpan.FromHours(1);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
                return new AgentObservation(clock.GetUtcNow(), [], 1, 1);
            Entered.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
            finally { if (cancellationToken.IsCancellationRequested) Cancelled.TrySetResult(); }
            throw new InvalidOperationException("Unexpected completion");
        }
    }

    private sealed class Meter
    {
        private int _active, _peak;
        public int Active => Volatile.Read(ref _active);
        public int Peak => Volatile.Read(ref _peak);
        public void Enter()
        {
            var count = Interlocked.Increment(ref _active);
            int old;
            do { old = Volatile.Read(ref _peak); }
            while (count > old && Interlocked.CompareExchange(ref _peak, count, old) != old);
        }
        public void Exit() => Interlocked.Decrement(ref _active);
    }

    private sealed class StressSource(int index, Meter global) : IMonitoringSource
    {
        private readonly Meter _local = new();
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public int Peak => _local.Peak;
        public bool FailuresEnabled { get; set; } = true;
        public SourceKey Key => new(index % 2 == 0 ? MonitoringDomain.Agent : MonitoringDomain.Subscription,
            "stress", index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        public TimeSpan Interval => TimeSpan.FromHours(1);
        public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            _local.Enter();
            global.Enter();
            try
            {
                var call = Interlocked.Increment(ref _calls);
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                if (FailuresEnabled && call % 7 == 0) throw new InvalidOperationException("synthetic failure");
                var now = DateTimeOffset.UtcNow;
                return Key.Domain == MonitoringDomain.Agent
                    ? new AgentObservation(now, [], call, 0)
                    : new SubscriptionObservation(now, "test", [], null, null);
            }
            finally { global.Exit(); _local.Exit(); }
        }
    }

    private sealed class StuckSource : IAgentSource
    {
        public SourceKey Key => new(MonitoringDomain.Agent, "stuck", "local");
        public TimeSpan Interval => TimeSpan.FromHours(1);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Release.Task;
            return new AgentObservation(DateTimeOffset.UtcNow, [], 1, 1);
        }
    }
}
