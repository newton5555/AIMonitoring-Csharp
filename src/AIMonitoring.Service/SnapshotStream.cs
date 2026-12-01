using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIMonitoring.Service;

/// <summary>Bounded latest-state SSE, not a durable event log. Clients may skip intermediate frames.
/// No per-client ledger queries or unbounded message queues. Disconnect slow readers.</summary>
public sealed class SnapshotStream : IDisposable
{
    private readonly SemaphoreSlim _slots = new(16, 16);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task SendAsync(HttpContext context, SnapshotPublisher publisher, CancellationToken applicationStopping)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, applicationStopping);
        if (!await _slots.WaitAsync(0, stop.Token))
        {
            context.Response.StatusCode = 429;
            return;
        }
        try
        {
            context.Response.ContentType = "text/event-stream; charset=utf-8";
            MonitoringFrame? previous = null;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            do
            {
                var frame = publisher.Latest;
                var data = frame is not null && !ReferenceEquals(frame, previous)
                    ? "event: snapshot\ndata: " + JsonSerializer.Serialize(frame, Json) + "\n\n"
                    : ": heartbeat\n\n";
                previous = frame;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                await context.Response.WriteAsync(data, deadline.Token);
                await context.Response.Body.FlushAsync(deadline.Token);
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (OperationCanceledException) { context.Abort(); }
        catch (IOException) { context.Abort(); }
        finally { _slots.Release(); }
    }

    public void Dispose() => _slots.Dispose();
}
