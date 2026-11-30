using System.Collections.Immutable;
using System.Diagnostics;
using AIMonitoring.Core;

namespace AIMonitoring.Agents;

/// <summary>Opt-in process discovery baseline; process existence is not proof of active work.</summary>
public sealed class LocalProcessSource(string provider, string processName) : IAgentSource
{
    public SourceKey Key { get; } = new(MonitoringDomain.Agent, provider, Environment.MachineName);
    public TimeSpan Interval => TimeSpan.FromSeconds(10);
    public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var discovered = ImmutableArray.CreateBuilder<AgentProcess>();
        var processes = Process.GetProcessesByName(processName);
        try
        {
            foreach (var process in processes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                discovered.Add(new(process.Id));
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }
        return ValueTask.FromResult<Observation>(new AgentObservation(DateTimeOffset.UtcNow,
            ImmutableArray<AgentSession>.Empty, null, null) { Processes = discovered.ToImmutable() });
    }
}
