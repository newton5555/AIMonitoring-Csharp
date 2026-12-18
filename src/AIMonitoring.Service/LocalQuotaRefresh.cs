using AIMonitoring.Core;

namespace AIMonitoring.Service;

// Only native tray requests may expedite already configured sources. No caller-supplied paths or source ids.
public sealed class LocalQuotaRefresh(IMonitoringReader reader, IMonitoringController controller, TimeProvider clock,
    ILogger<LocalQuotaRefresh> logger)
{
    private readonly Dictionary<string, long> _started = new();

    public IResult Begin(HttpContext context, string provider)
    {
        if (context.Request.Headers.ContainsKey("Origin") || context.Request.QueryString.HasValue)
            return Results.StatusCode(403);
        if (provider is not ("claude" or "qoder")) return Results.NotFound();
        var keys = reader.Read().Where(s => s.Enabled && s.Key.Domain == MonitoringDomain.Subscription &&
            s.Key.Provider == provider).Select(s => s.Key).ToArray();
        if (keys.Length == 0) return Results.Json(new { status = "unconfigured" });
        lock (_started)
        {
            if (_started.TryGetValue(provider, out var last) && clock.GetElapsedTime(last) < TimeSpan.FromSeconds(30))
                return Results.Json(new { status = "cooldown" });
            _started[provider] = clock.GetTimestamp();
        }
        foreach (var key in keys) _ = RunAsync(key);
        return Results.Json(new { status = "pending" });
    }

    private async Task RunAsync(SourceKey key)
    {
        try { await controller.RefreshAsync(key); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { logger.LogWarning("Refresh {Provider} failed ({Type}).", key.Provider, ex.GetType().Name); }
    }
}
