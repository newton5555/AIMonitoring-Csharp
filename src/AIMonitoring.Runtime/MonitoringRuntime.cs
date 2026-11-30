using System.Collections.Concurrent;
using System.Collections.Immutable;
using AIMonitoring.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AIMonitoring.Runtime;

/// <summary>Independent serial loops per source. A failed refresh retains the last successful observation.</summary>
public sealed class MonitoringRuntime : BackgroundService, IMonitoringReader
{
    private sealed record Registration(SourceKey Key, TimeSpan Interval, IMonitoringSource Source);
    private readonly ImmutableArray<Registration> _sources;
    private readonly ConcurrentDictionary<SourceKey, SourceSnapshot> _snapshots = new();
    private readonly ILogger<MonitoringRuntime> _logger;
    private readonly TimeProvider _clock;
    public MonitoringRuntime(IEnumerable<IMonitoringSource> sources, ILogger<MonitoringRuntime> logger,
        TimeProvider clock)
    {
        _logger = logger;
        _clock = clock;
        var registrations = ImmutableArray.CreateBuilder<Registration>();
        foreach (var source in sources)
        {
            var key = source.Key;
            var interval = source.Interval;
            if (!Enum.IsDefined(key.Domain) || string.IsNullOrWhiteSpace(key.Provider)
                || string.IsNullOrWhiteSpace(key.Subject)
                || interval < TimeSpan.FromSeconds(1) || interval > TimeSpan.FromDays(1))
                throw new ArgumentException("Invalid source registration.");
            if (source is IAgentSource && key.Domain != MonitoringDomain.Agent ||
                source is ISubscriptionSource && key.Domain != MonitoringDomain.Subscription)
                throw new ArgumentException("Source interface and domain do not match.");
            if (!_snapshots.TryAdd(key, new(key, null, null, null, 0)))
                throw new ArgumentException("Duplicate source key.");
            registrations.Add(new(key, interval, source));
        }
        _sources = registrations.ToImmutable();
    }

    /// <summary>Per-source immutable snapshots; not a transactional snapshot across all sources.</summary>
    public ImmutableArray<SourceSnapshot> Read() => _snapshots.Values
        .OrderBy(x => x.Key.Domain).ThenBy(x => x.Key.Provider, StringComparer.Ordinal)
        .ThenBy(x => x.Key.Subject, StringComparer.Ordinal).ToImmutableArray();

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(_sources.Select(source =>
            Task.Run(() => RunSourceAsync(source, stoppingToken), stoppingToken)));

    private async Task RunSourceAsync(Registration registration, CancellationToken stop)
    {
        var key = registration.Key;
        while (!stop.IsCancellationRequested)
        {
            var attempt = _clock.GetUtcNow();
            var previous = _snapshots[key];
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30), _clock);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop, deadline.Token);
                var observation = await registration.Source.CollectAsync(timeout.Token).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                timeout.Token.ThrowIfCancellationRequested();
                if (key.Domain == MonitoringDomain.Agent && observation is not AgentObservation ||
                    key.Domain == MonitoringDomain.Subscription && observation is not SubscriptionObservation)
                    throw new InvalidOperationException("Source returned an observation from the wrong domain.");
                _snapshots[key] = new(key, observation, attempt, null, previous.Version + 1);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                if (stop.IsCancellationRequested) break;
                // Do not expose exception messages: provider failures can contain credentials.
                _snapshots[key] = previous with { LastAttempt = attempt,
                    Error = error.GetType().Name, Version = previous.Version + 1 };
                _logger.LogWarning("Source {Domain}/{Provider} refresh failed: {ErrorType}",
                    key.Domain, key.Provider, error.GetType().Name);
            }
            try { await Task.Delay(registration.Interval, _clock, stop).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
        }
    }
}
