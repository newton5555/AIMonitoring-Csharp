using System.Collections.Concurrent;
using System.Collections.Immutable;
using AIMonitoring.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AIMonitoring.Runtime;

/// <summary>Independent serial loops per source. A failed refresh retains the last successful observation.</summary>
public sealed class MonitoringRuntime : BackgroundService, IMonitoringReader
{
    private readonly ImmutableArray<IMonitoringSource> _sources;
    private readonly ConcurrentDictionary<SourceKey, SourceSnapshot> _snapshots = new();
    private readonly ILogger<MonitoringRuntime> _logger;
    private readonly TimeProvider _clock;
    public MonitoringRuntime(IEnumerable<IMonitoringSource> sources, ILogger<MonitoringRuntime> logger,
        TimeProvider clock)
    {
        _sources = sources.ToImmutableArray();
        _logger = logger;
        _clock = clock;
        foreach (var source in _sources)
        {
            if (string.IsNullOrWhiteSpace(source.Key.Provider) || string.IsNullOrWhiteSpace(source.Key.Subject)
                || source.Interval < TimeSpan.FromSeconds(1))
                throw new ArgumentException("Invalid source registration.");
            if (!_snapshots.TryAdd(source.Key, new(source.Key, null, null, null, 0)))
                throw new ArgumentException("Duplicate source key.");
        }
    }

    public ImmutableArray<SourceSnapshot> Read() => _snapshots.Values
        .OrderBy(x => x.Key.Domain).ThenBy(x => x.Key.Provider, StringComparer.Ordinal)
        .ThenBy(x => x.Key.Subject, StringComparer.Ordinal).ToImmutableArray();

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(_sources.Select(source => RunSourceAsync(source, stoppingToken)));

    private async Task RunSourceAsync(IMonitoringSource source, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var attempt = _clock.GetUtcNow();
            var previous = _snapshots[source.Key];
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var observation = await source.CollectAsync(timeout.Token).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                timeout.Token.ThrowIfCancellationRequested();
                if (source.Key.Domain == MonitoringDomain.Agent && observation is not AgentObservation ||
                    source.Key.Domain == MonitoringDomain.Subscription && observation is not SubscriptionObservation)
                    throw new InvalidOperationException("Source returned an observation from the wrong domain.");
                _snapshots[source.Key] = new(source.Key, observation, attempt, null, previous.Version + 1);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                if (stop.IsCancellationRequested) break;
                // Do not expose exception messages: provider failures can contain credentials.
                _snapshots[source.Key] = previous with { LastAttempt = attempt,
                    Error = error.GetType().Name, Version = previous.Version + 1 };
                _logger.LogWarning("Source {Domain}/{Provider} refresh failed: {ErrorType}",
                    source.Key.Domain, source.Key.Provider, error.GetType().Name);
            }
            try { await Task.Delay(source.Interval, _clock, stop).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
        }
    }
}
