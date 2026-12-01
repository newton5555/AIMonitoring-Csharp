using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using AIMonitoring.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AIMonitoring.Runtime;

/// <summary>One serial loop per source; only the current generation may publish results.</summary>
public sealed class MonitoringRuntime : BackgroundService, IMonitoringReader, IMonitoringController, IMonitoringChanges
{
    private sealed class Attempt(long generation, TaskCompletionSource<SourceSnapshot> completion)
    {
        public long Generation { get; } = generation;
        public TaskCompletionSource<SourceSnapshot> Completion { get; } = completion;
        public CancellationTokenSource Cancellation { get; } = new();
        public Task CancelTask { get; set; } = Task.CompletedTask;
        public bool CancellationRequested { get; set; }
    }
    private sealed class Slot(SourceKey key, TimeSpan interval, IMonitoringSource source)
    {
        public object Gate { get; } = new();
        public SourceKey Key { get; } = key;
        public TimeSpan Interval { get; } = interval;
        public IMonitoringSource Source { get; } = source;
        public SourceSnapshot Snapshot { get; set; } = new(key, null, null, null, 0);
        public DateTimeOffset NextDue { get; set; } = DateTimeOffset.MinValue;
        public TaskCompletionSource Signal { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<SourceSnapshot>? Pending { get; set; }
        public Attempt? Active { get; set; }
        public bool Closed { get; set; }
        public void Pulse()
        {
            Signal.TrySetResult();
            Signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
    private readonly ImmutableDictionary<SourceKey, Slot> _slots;
    private readonly ILogger<MonitoringRuntime> _logger;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _concurrency;
    private readonly TimeSpan _timeout;
    private readonly MonitoringRuntimeOptions _options;
    private readonly object _watchGate = new();
    private readonly HashSet<Channel<byte>> _watchers = new();
    private bool _watchClosed;

    public MonitoringRuntime(IEnumerable<IMonitoringSource> sources, ILogger<MonitoringRuntime> logger,
        TimeProvider clock, MonitoringRuntimeOptions? options = null)
    {
        _logger = logger;
        _clock = clock;
        options ??= new();
        if (options.MaxConcurrentCollections is < 1 or > 1024 ||
            options.CollectionTimeout <= TimeSpan.Zero || options.CollectionTimeout > TimeSpan.FromDays(1) ||
            options.MaxRetryDelay < TimeSpan.FromSeconds(1) || options.MaxRetryDelay > TimeSpan.FromDays(1) ||
            options.ResetGracePeriod < TimeSpan.Zero || options.ResetGracePeriod > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(options));
        _concurrency = new(options.MaxConcurrentCollections, options.MaxConcurrentCollections);
        _timeout = options.CollectionTimeout;
        _options = options;
        var slots = ImmutableDictionary.CreateBuilder<SourceKey, Slot>();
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
            if (!slots.TryAdd(key, new Slot(key, interval, source)))
                throw new ArgumentException("Duplicate source key.");
        }
        _slots = slots.ToImmutable();
    }

    public ImmutableArray<SourceSnapshot> Read() => _slots.Values.Select(slot =>
    {
        lock (slot.Gate) return slot.Snapshot;
    }).OrderBy(x => x.Key.Domain).ThenBy(x => x.Key.Provider, StringComparer.Ordinal)
        .ThenBy(x => x.Key.Subject, StringComparer.Ordinal).ToImmutableArray();

    public void SetEnabled(SourceKey key, bool enabled)
    {
        var slot = _slots[key];
        lock (slot.Gate)
        {
            if (slot.Closed) throw new InvalidOperationException("Source is stopped.");
            if (slot.Snapshot.Enabled == enabled) return;
            slot.Snapshot = slot.Snapshot with { Enabled = enabled,
                Generation = slot.Snapshot.Generation + 1, Version = slot.Snapshot.Version + 1,
                ConsecutiveFailures = 0, NextRefreshAt = null };
            slot.NextDue = DateTimeOffset.MinValue;
            if (!enabled)
            {
                slot.Pending?.TrySetCanceled();
                slot.Pending = null;
                if (slot.Active is { } active)
                {
                    active.Completion.TrySetCanceled();
                    RequestCancellation(active);
                }
            }
            slot.Pulse();
        }
        NotifyWatchers();
    }

    public Task<SourceSnapshot> RefreshAsync(SourceKey key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var slot = _slots[key];
        lock (slot.Gate)
        {
            if (slot.Closed || !slot.Snapshot.Enabled)
                throw new InvalidOperationException("Source is disabled or stopped.");
            if (slot.Active is { } active && active.Generation == slot.Snapshot.Generation)
                return active.Completion.Task.WaitAsync(cancellationToken);
            slot.Pending ??= NewCompletion();
            slot.Pulse();
            return slot.Pending.Task.WaitAsync(cancellationToken);
        }
    }

    public async IAsyncEnumerable<ImmutableArray<SourceSnapshot>> WatchAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true
        });
        lock (_watchGate)
        {
            channel.Writer.TryWrite(0);
            if (_watchClosed) channel.Writer.TryComplete();
            else _watchers.Add(channel);
        }
        try
        {
            await foreach (var _ in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return Read();
        }
        finally
        {
            lock (_watchGate) _watchers.Remove(channel);
            channel.Writer.TryComplete();
        }
    }

    private void NotifyWatchers()
    {
        lock (_watchGate)
            foreach (var watcher in _watchers) watcher.Writer.TryWrite(0);
    }

    private static void RequestCancellation(Attempt attempt)
    {
        if (attempt.CancellationRequested) return;
        attempt.CancellationRequested = true;
        attempt.CancelTask = attempt.Cancellation.CancelAsync();
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var slot in _slots.Values)
        {
            lock (slot.Gate)
            {
                slot.Closed = true;
                slot.Pending?.TrySetCanceled();
                slot.Pending = null;
                if (slot.Active is { } active)
                {
                    active.Completion.TrySetCanceled();
                    RequestCancellation(active);
                }
                slot.Pulse();
            }
        }
        lock (_watchGate)
        {
            _watchClosed = true;
            foreach (var watcher in _watchers) watcher.Writer.TryComplete();
            _watchers.Clear();
        }
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    private static TaskCompletionSource<SourceSnapshot> NewCompletion() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Monitoring runtime started with {SourceCount} sources.", _slots.Count);
        foreach (var slot in _slots.Values)
            _logger.LogDebug("Registered {Domain}/{Provider} ({SourceType}), interval={IntervalSeconds}s.",
                slot.Key.Domain, slot.Key.Provider, slot.Source.GetType().Name, slot.Interval.TotalSeconds);
        return Task.WhenAll(_slots.Values.Select(slot => Task.Run(() => RunAsync(slot, stoppingToken))));
    }

    private async Task RunAsync(Slot slot, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                Attempt? attempt = null;
                Task signal;
                TimeSpan? delay = null;
                lock (slot.Gate)
                {
                    signal = slot.Signal.Task;
                    if (slot.Closed) return;
                    if (slot.Snapshot.Enabled)
                    {
                        var remaining = slot.NextDue - _clock.GetUtcNow();
                        if (slot.Pending is not null || remaining <= TimeSpan.Zero)
                        {
                            attempt = new(slot.Snapshot.Generation, slot.Pending ?? NewCompletion());
                            slot.Pending = null;
                            slot.Active = attempt;
                        }
                        else delay = remaining;
                    }
                }
                if (attempt is not null)
                    await CollectAsync(slot, attempt, stop).ConfigureAwait(false);
                else
                {
                    try
                    {
                        if (delay is { } duration)
                            await signal.WaitAsync(duration, _clock, stop).ConfigureAwait(false);
                        else await signal.WaitAsync(stop).ConfigureAwait(false);
                    }
                    catch (TimeoutException) { }
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            lock (slot.Gate)
            {
                slot.Closed = true;
                slot.Pending?.TrySetCanceled();
                slot.Pending = null;
                slot.Active?.Completion.TrySetCanceled();
            }
        }
    }

    private void LogCollection(Slot slot, Observation observation, double elapsedMs)
    {
        if (!_logger.IsEnabled(LogLevel.Debug)) return;
        switch (observation)
        {
            case AgentObservation agent:
                _logger.LogDebug("Collected {Provider} ({SourceType}) in {ElapsedMs:F0} ms: sessions={Sessions}, files={Files}, failed={Failed}, deferred={Deferred}, recordedEvents={Events}.",
                    slot.Key.Provider, slot.Source.GetType().Name, elapsedMs, agent.Sessions.Length,
                    agent.Coverage?.DiscoveredFiles, agent.Coverage?.FailedFiles, agent.Coverage?.DeferredFiles,
                    agent.RecordedConsumption?.EventCount);
                break;
            case SubscriptionObservation quota:
                _logger.LogDebug("Collected {Provider} quota in {ElapsedMs:F0} ms: windows={Windows}.",
                    slot.Key.Provider, elapsedMs, quota.Quotas.Length);
                foreach (var window in quota.Quotas)
                    _logger.LogDebug("{Provider} quota window: minutes={DurationMinutes}, usedPercent={UsedPercent}, resetsAt={ResetsAt}.",
                        slot.Key.Provider, window.Duration?.TotalMinutes, window.UsedPercent, window.ResetsAt);
                break;
        }
    }

    private async Task CollectAsync(Slot slot, Attempt attempt, CancellationToken stop)
    {
        Observation? observation = null;
        string? error = null;
        DateTimeOffset? attemptedAt = null;
        var acquired = false;
        var started = Stopwatch.GetTimestamp();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop, attempt.Cancellation.Token);
        try
        {
            await _concurrency.WaitAsync(lifetime.Token).ConfigureAwait(false);
            acquired = true;
            lifetime.Token.ThrowIfCancellationRequested();
            attemptedAt = _clock.GetUtcNow();
            started = Stopwatch.GetTimestamp();
            _logger.LogDebug("Collecting {Domain}/{Provider} ({SourceType}).",
                slot.Key.Domain, slot.Key.Provider, slot.Source.GetType().Name);
            using var deadline = new CancellationTokenSource(_timeout, _clock);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, deadline.Token);
            observation = await slot.Source.CollectAsync(timeout.Token).ConfigureAwait(false);
            timeout.Token.ThrowIfCancellationRequested();
            if (slot.Key.Domain == MonitoringDomain.Agent && observation is not AgentObservation ||
                slot.Key.Domain == MonitoringDomain.Subscription && observation is not SubscriptionObservation)
                throw new InvalidOperationException("Source returned an observation from the wrong domain.");
        }
        catch (Exception ex)
        {
            observation = null;
            error = ex.GetType().Name;
            if (!lifetime.IsCancellationRequested)
                _logger.LogWarning("Source {Domain}/{Provider} ({SourceType}) refresh failed after {ElapsedMs:F0} ms: {ErrorType}",
                    slot.Key.Domain, slot.Key.Provider, slot.Source.GetType().Name, Stopwatch.GetElapsedTime(started).TotalMilliseconds, error);
        }
        finally
        {
            if (acquired) _concurrency.Release();
            Task cancelTask;
            var changed = false;
            var firstOrRecovered = false;
            lock (slot.Gate)
            {
                if (!stop.IsCancellationRequested && !slot.Closed && slot.Snapshot.Enabled &&
                    slot.Snapshot.Generation == attempt.Generation && attemptedAt is not null)
                {
                    firstOrRecovered = error is null && (slot.Snapshot.LastSuccess is null || slot.Snapshot.Error is not null);
                    var failures = error is null ? 0 : (int)Math.Min(int.MaxValue, (long)slot.Snapshot.ConsecutiveFailures + 1);
                    slot.NextDue = RefreshSchedule.Next(_clock.GetUtcNow(), slot.Interval, failures, observation, _options);
                    slot.Snapshot = slot.Snapshot with
                    {
                        LastSuccess = observation ?? slot.Snapshot.LastSuccess,
                        LastAttempt = attemptedAt,
                        Error = error,
                        ConsecutiveFailures = failures,
                        NextRefreshAt = slot.NextDue,
                        Version = slot.Snapshot.Version + 1
                    };
                    changed = true;
                    attempt.Completion.TrySetResult(slot.Snapshot);
                }
                else attempt.Completion.TrySetCanceled();
                slot.Active = null;
                cancelTask = attempt.CancelTask;
            }
            if (changed)
            {
                NotifyWatchers();
                if (observation is not null && error is null)
                {
                    if (firstOrRecovered)
                        _logger.LogInformation("Source {Domain}/{Provider} ({SourceType}) ready.",
                            slot.Key.Domain, slot.Key.Provider, slot.Source.GetType().Name);
                    LogCollection(slot, observation, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }
            }
            try { await cancelTask.ConfigureAwait(false); }
            catch (Exception ex)
            {
                _logger.LogWarning("Provider cancellation callback failed: {ErrorType}", ex.GetType().Name);
            }
            attempt.Cancellation.Dispose();
        }
    }
}
