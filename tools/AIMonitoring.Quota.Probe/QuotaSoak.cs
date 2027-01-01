using System.Diagnostics;
using AIMonitoring.Core;
using AIMonitoring.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace AIMonitoring.Quota.Probe;

internal static class QuotaSoak
{
    private sealed class Source(string provider) : IMonitoringSource
    {
        public SourceKey Key => new(MonitoringDomain.Subscription, provider, "synthetic");
        public TimeSpan Interval => TimeSpan.FromHours(1);
        public int Active, Calls, Overlaps, Failures;
        public async ValueTask<Observation> CollectAsync(CancellationToken ct)
        {
            if (Interlocked.Increment(ref Active) != 1) Interlocked.Increment(ref Overlaps);
            try
            {
                var n = Interlocked.Increment(ref Calls);
                await Task.Delay(20, ct);
                if (n % 17 == 0)
                {
                    Interlocked.Increment(ref Failures);
                    throw new EndOfStreamException();
                }
                return new SubscriptionObservation(DateTimeOffset.UtcNow, null,
                    [new("5h", n % 101, null)], null, null);
            }
            finally { Interlocked.Decrement(ref Active); }
        }
    }

    public static async Task<int> RunAsync(int seconds)
    {
        var sources = new[] { "codex", "claude", "antigravity", "qoder" }.Select(p => new Source(p)).ToArray();
        using var runtime = new MonitoringRuntime(sources, NullLogger<MonitoringRuntime>.Instance,
            TimeProvider.System, new() { MaxConcurrentCollections = 2 });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds + 30));
        var ct = deadline.Token;
        var timer = Stopwatch.StartNew();
        await runtime.StartAsync(ct);
        try
        {
            var readers = Enumerable.Range(0, 32).Select(async i =>
            {
                var source = sources[i % sources.Length];
                long version = -1;
                var reads = 0;
                do
                {
                    var frame = await runtime.RefreshAsync(source.Key, ct);
                    if (frame.Version < version || frame.Key != source.Key || frame.LastSuccess is null ||
                        (frame.Error is null ? frame.ConsecutiveFailures != 0 :
                         frame.Error != nameof(EndOfStreamException) || frame.ConsecutiveFailures != 1))
                        throw new InvalidOperationException("Unexpected quota state.");
                    version = frame.Version;
                    reads++;
                } while (timer.Elapsed.TotalSeconds < seconds);
                return reads;
            }).ToArray();
            var counts = await Task.WhenAll(readers);
            foreach (var source in sources)
            {
                var last = await runtime.RefreshAsync(source.Key, ct);
                if (last.Error != null) last = await runtime.RefreshAsync(source.Key, ct);
                if (last.Error != null || source.Overlaps != 0 || source.Failures == 0)
                    throw new InvalidOperationException("Recovery or serialization failed.");
            }
            Console.WriteLine($"seconds={timer.Elapsed.TotalSeconds:F1} reads={counts.Sum()} calls={sources.Sum(s => s.Calls)} failures={sources.Sum(s => s.Failures)} overlaps=0");
            return 0;
        }
        finally { await runtime.StopAsync(ct); }
    }
}
