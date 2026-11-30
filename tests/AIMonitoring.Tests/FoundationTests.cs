using System.Collections.Immutable;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Host;
using AIMonitoring.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class FoundationTests
{
    [Fact]
    public void BothDomainsRoundTripWithDerivedData()
    {
        var now = DateTimeOffset.UtcNow;
        SourceSnapshot[] original =
        [
            new(new(MonitoringDomain.Agent, "codex", "device"), new AgentObservation(now,
                [new("session-1", "project", SessionActivity.Working)], 100, 20)
                { Processes = [new(123)] }, now, null, 1),
            new(new(MonitoringDomain.Subscription, "openai", "account"), new SubscriptionObservation(now,
                "Plus", [new("weekly", 42, now.AddDays(1))], null, null), now, null, 1)
        ];
        var json = JsonSerializer.Serialize(original);
        var result = JsonSerializer.Deserialize<SourceSnapshot[]>(json)!;
        var agent = Assert.IsType<AgentObservation>(result[0].LastSuccess);
        Assert.Equal(100L, agent.InputTokens);
        Assert.Equal("session-1", Assert.Single(agent.Sessions).SessionId);
        Assert.Equal(123, Assert.Single(agent.Processes).ProcessId);
        var account = Assert.IsType<SubscriptionObservation>(result[1].LastSuccess);
        Assert.Equal(42d, Assert.Single(account.Quotas).UsedPercent);
    }

    [Fact]
    public async Task HostStartsBothDomainsAndCancelsInflightWork()
    {
        var agent = new BlockingSource();
        var subscription = new AccountSource();
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Services.AddAIMonitoring();
        builder.Services.AddAIMonitoring();
        builder.Services.AddSingleton<IMonitoringSource>(agent);
        builder.Services.AddSingleton<IMonitoringSource>(subscription);
        using var host = builder.Build();
        var reader = host.Services.GetRequiredService<IMonitoringReader>();
        Assert.Same(reader, host.Services.GetRequiredService<MonitoringRuntime>());
        Assert.Single(host.Services.GetServices<IHostedService>().OfType<MonitoringRuntime>());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await host.StartAsync(timeout.Token);
        try
        {
            await agent.Entered.Task.WaitAsync(timeout.Token);
            while (reader.Read().Single(x => x.Key.Domain == MonitoringDomain.Subscription).Version == 0)
                await Task.Delay(20, timeout.Token);
            Assert.IsType<SubscriptionObservation>(reader.Read()
                .Single(x => x.Key.Domain == MonitoringDomain.Subscription).LastSuccess);
        }
        finally { await host.StopAsync(timeout.Token); }
        Assert.True(agent.Cancelled.Task.IsCompletedSuccessfully);
        Assert.Equal(0L, reader.Read().Single(x => x.Key.Domain == MonitoringDomain.Agent).Version);
    }

    [Fact]
    public async Task EmptyHostHasNoSources()
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Services.AddAIMonitoring();
        using var host = builder.Build();
        await host.StartAsync();
        Assert.Empty(host.Services.GetRequiredService<IMonitoringReader>().Read());
        await host.StopAsync();
    }

    [Fact]
    public void MismatchedDomainRegistrationRejected()
    {
        Assert.Throws<ArgumentException>(() => new MonitoringRuntime(
            [new InvalidSource()], NullLogger<MonitoringRuntime>.Instance, TimeProvider.System));
    }

    private sealed class BlockingSource : IAgentSource
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public SourceKey Key => new(MonitoringDomain.Agent, "codex", "device");
        public TimeSpan Interval => TimeSpan.FromSeconds(1);
        public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
            finally { if (cancellationToken.IsCancellationRequested) Cancelled.TrySetResult(); }
            throw new InvalidOperationException("Unexpected completion");
        }
    }
    private sealed class AccountSource : ISubscriptionSource
    {
        public SourceKey Key => new(MonitoringDomain.Subscription, "openai", "account");
        public TimeSpan Interval => TimeSpan.FromSeconds(1);
        public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<Observation>(new SubscriptionObservation(DateTimeOffset.UtcNow,
                "test", ImmutableArray<QuotaWindow>.Empty, null, null));
    }
    private sealed class InvalidSource : IAgentSource
    {
        public SourceKey Key => new(MonitoringDomain.Subscription, "invalid", "device");
        public TimeSpan Interval => TimeSpan.FromSeconds(1);
        public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
