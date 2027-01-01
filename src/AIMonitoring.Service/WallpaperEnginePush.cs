using System.Diagnostics;
using System.Security.Cryptography;

namespace AIMonitoring.Service;

internal sealed class WallpaperEnginePush(SnapshotPublisher publisher, WallpaperEngineTargets targets,
    WallpaperPushReplies replies, TimeProvider clock, ILogger<WallpaperEnginePush> logger) : BackgroundService
{
    private sealed class Delivery
    {
        internal RSA? Recipient;
        internal string? Last;
        internal long Sent;
        internal int Failures;
        internal long? FailedAt;
    }

    internal static bool Due(bool changed, TimeSpan elapsed) =>
        elapsed >= TimeSpan.FromSeconds(changed ? 10 : 25);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var deliveries = new Dictionary<EngineTarget, Delivery>();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var frame = publisher.Latest;
                    var active = WallpaperPushReplies.Allowed() && frame != null
                        ? targets.Find() : Array.Empty<EngineTarget>();
                    foreach (var old in deliveries.Keys.Except(active).ToArray())
                    {
                        deliveries[old].Recipient?.Dispose();
                        deliveries.Remove(old);
                    }
                    if (active.Count > 0 && frame != null && clock.GetUtcNow() - frame.GeneratedAt <= TimeSpan.FromSeconds(15))
                    {
                        var data = WallpaperPushFrame.Project(frame);
                        foreach (var target in active)
                        {
                            if (!deliveries.TryGetValue(target, out var state)) deliveries[target] = state = new();
                            await DeliverAsync(target, state, data, frame.GeneratedAt, stoppingToken);
                        }
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    logger.LogDebug("WE discovery unavailable ({Type}).", ex.GetType().Name);
                    foreach (var state in deliveries.Values) state.Recipient?.Dispose();
                    deliveries.Clear();
                }
                await Task.Delay(TimeSpan.FromSeconds(5), clock, stoppingToken);
            }
        }
        finally { foreach (var state in deliveries.Values) state.Recipient?.Dispose(); }
    }

    private async Task DeliverAsync(EngineTarget target, Delivery state, string data, DateTimeOffset generated, CancellationToken ct)
    {
        if (state.FailedAt is { } failed && clock.GetElapsedTime(failed) < TimeSpan.FromSeconds(5 << state.Failures)) return;
        if (state.Recipient != null && !Due(data != state.Last, clock.GetElapsedTime(state.Sent))) return;
        try
        {
            var initial = state.Recipient == null;
            if (initial)
            {
                if (!targets.Find().Contains(target)) throw new InvalidOperationException();
                var reply = await replies.ExchangeAsync(id => SendAsync(target, "H1." + id, ct), ct);
                state.Recipient = WallpaperPushReplies.Import(reply);
            }
            // Recheck after the handshake and immediately before each delivery.
            if (!WallpaperPushReplies.Allowed() || !targets.Find().Contains(target) ||
                clock.GetUtcNow() - generated > TimeSpan.FromSeconds(20)) throw new InvalidOperationException();
            var ack = await replies.ExchangeAsync(id =>
                SendAsync(target, WallpaperPushReplies.Seal(state.Recipient!, data, generated, id), ct), ct);
            if (ack != "ok") throw new InvalidDataException();
            state.Last = data;
            state.Sent = clock.GetTimestamp();
            state.FailedAt = null;
            state.Failures = 0;
            if (initial) logger.LogInformation("WE monitor {Monitor} acknowledged encrypted STELLAR data.", target.Monitor);
            else logger.LogDebug("WE delivery acknowledged on monitor {Monitor}.", target.Monitor);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            state.Recipient?.Dispose();
            state.Recipient = null;
            state.Last = null;
            state.FailedAt = clock.GetTimestamp();
            state.Failures = Math.Min(state.Failures + 1, 3);
            if (state.Failures == 1) logger.LogInformation("WE monitor {Monitor} awaiting receiver ({Type}).",
                target.Monitor, ex.GetType().Name);
        }
    }

    internal static async Task SendAsync(EngineTarget target, string payload, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows() || payload.Length > 16000 || payload.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '+' or '/' or '=')) ||
            target.Monitor is < 0 or > 31 || WallpaperEngineTargets.RunningEngine() != (target.Executable, target.ProcessId) ||
            !WallpaperPushReplies.Allowed()) throw new InvalidOperationException();
        var start = new ProcessStartInfo(target.Executable)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(target.Executable)!,
            Arguments = "-control applyProperties -monitor " + target.Monitor +
                " -properties RAW~({\"stellarframe\":\"" + payload + "\"})~END"
        };
        using var child = Process.Start(start) ?? throw new InvalidOperationException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try { await child.WaitForExitAsync(timeout.Token); }
        finally
        {
            if (!child.HasExited) child.Kill();
        }
        if (child.ExitCode != 0) throw new IOException();
    }
}
