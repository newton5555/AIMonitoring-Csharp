using System.Collections.Immutable;
using AIMonitoring.Core;
using AIMonitoring.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class RuntimeControlTests
{
    [Fact]
    public async Task RefreshWaitersCoalesceAndCallerCancellationDoesNotCancelProvider()
    {
        var source = new ControlledSource("one");
        using var runtime = Create([source]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await runtime.StartAsync(timeout.Token);
        try
        {
            await source.Entered.Task.WaitAsync(timeout.Token);
            using var caller = new CancellationTokenSource();
            var abandoned = runtime.RefreshAsync(source.Key, caller.Token);
            var first = runtime.RefreshAsync(source.Key, timeout.Token);
            var second = runtime.RefreshAsync(source.Key, timeout.Token);
            caller.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
            source.Release.TrySetResult();
            var results = await Task.WhenAll(first, second);
            Assert.Equal(results[0], results[1]);
            Assert.Equal(1, source.Calls);
            Assert.NotNull(results[0].LastSuccess);
        }
        finally { await runtime.StopAsync(timeout.Token); }
    }

    [Fact]
    public async Task DisableInvalidatesLateResultAndReenableDoesNotOverlap()
    {
        var source = new ControlledSource("late");
        using var runtime = Create([source]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await runtime.StartAsync(timeout.Token);
        try
        {
            await source.Entered.Task.WaitAsync(timeout.Token);
            var old = runtime.RefreshAsync(source.Key, timeout.Token);
            runtime.SetEnabled(source.Key, false);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old);
            Assert.False(Assert.Single(runtime.Read()).Enabled);
            Assert.Throws<InvalidOperationException>(() => { _ = runtime.RefreshAsync(source.Key); });
            runtime.SetEnabled(source.Key, true);
            var next = runtime.RefreshAsync(source.Key, timeout.Token);
            Assert.Equal(1, source.Calls);
            source.Release.TrySetResult();
            var result = await next;
            Assert.Equal(2, result.Generation);
            Assert.Equal(2L, Assert.IsType<AgentObservation>(result.LastSuccess).InputTokens);
            Assert.Equal(2, source.Calls);
        }
        finally { source.Release.TrySetResult(); await runtime.StopAsync(timeout.Token); }
    }

    [Fact]
    public async Task ConcurrencyLimitAppliesAcrossSources()
    {
        var a = new ControlledSource("a");
        var b = new ControlledSource("b");
        using var runtime = Create([a, b], 1);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await runtime.StartAsync(timeout.Token);
        try
        {
            await Task.WhenAny(a.Entered.Task, b.Entered.Task).WaitAsync(timeout.Token);
            Assert.Equal(1, a.Calls + b.Calls);
            a.Release.TrySetResult();
            b.Release.TrySetResult();
            await Task.WhenAll(a.Entered.Task, b.Entered.Task).WaitAsync(timeout.Token);
            Assert.Equal(2, a.Calls + b.Calls);
        }
        finally
        {
            a.Release.TrySetResult();
            b.Release.TrySetResult();
            await runtime.StopAsync(timeout.Token);
        }
    }

    private static MonitoringRuntime Create(IMonitoringSource[] sources, int limit = 4) =>
        new(sources, NullLogger<MonitoringRuntime>.Instance, TimeProvider.System,
            new() { MaxConcurrentCollections = limit });

    private sealed class ControlledSource(string name) : IAgentSource
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public SourceKey Key => new(MonitoringDomain.Agent, name, "local");
        public TimeSpan Interval => TimeSpan.FromHours(1);
        public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            Entered.TrySetResult();
            // Deliberately ignores cancellation to exercise stale result rejection.
            await Release.Task;
            return new AgentObservation(DateTimeOffset.UtcNow, ImmutableArray<AgentSession>.Empty, call, 0);
        }
    }
}
