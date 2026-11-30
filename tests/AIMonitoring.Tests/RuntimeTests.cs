using System.Collections.Immutable;
using AIMonitoring.Core;
using AIMonitoring.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AIMonitoring.Tests;
public class RuntimeTests
{
    [Fact]
    public void DuplicateKeysRejected()
    {
        var source = new FakeSource("same", false);
        Assert.Throws<ArgumentException>(() => new MonitoringRuntime(
            [source, source], NullLogger<MonitoringRuntime>.Instance, TimeProvider.System));
    }

    [Fact]
    public async Task FailureIsIsolatedAndLastSuccessRetained()
    {
        var good = new FakeSource("good", false);
        var bad = new FakeSource("bad", true);
        using var runtime = new MonitoringRuntime([good, bad], NullLogger<MonitoringRuntime>.Instance, TimeProvider.System);
        await runtime.StartAsync(CancellationToken.None);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (runtime.Read().Any(x => x.Version < 2))
                await Task.Delay(20, timeout.Token);
            var snapshots = runtime.Read();
            Assert.Null(snapshots.Single(x => x.Key.Provider == "good").Error);
            var failed = snapshots.Single(x => x.Key.Provider == "bad");
            Assert.NotNull(failed.LastSuccess);
            Assert.Equal(nameof(InvalidOperationException), failed.Error);
        }
        finally { await runtime.StopAsync(CancellationToken.None); }
    }

    private sealed class FakeSource(string name, bool fail) : IAgentSource
    {
        private int _calls;
        public SourceKey Key => new(MonitoringDomain.Agent, name, "local");
        public TimeSpan Interval => TimeSpan.FromSeconds(1);
        public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++_calls > 1 && fail) throw new InvalidOperationException("private details");
            return ValueTask.FromResult<Observation>(new AgentObservation(DateTimeOffset.UtcNow,
                ImmutableArray<AgentSession>.Empty, 10, 20));
        }
    }
}
