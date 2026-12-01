using System.Globalization;
using AIMonitoring.Core;
using AIMonitoring.Sdk;

namespace AIMonitoring.Service;

public sealed record AgentHistoryView(int ProtocolVersion, string Provider, SourceHealth Consumption,
    AgentCollectionCoverage? Coverage, LocalDailyHistory History);

/// <summary>Bounded aggregate-only history. Only configured agent sources; never exposes paths or session IDs.
/// No queue: two concurrent historical readers, independent of the cached snapshot endpoint.</summary>
public sealed class HistoryEndpoint(ConsumptionStatistics statistics, LocalMonitoringOptions options,
    SnapshotPublisher publisher, TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim _slots = new(2, 2);

    public async Task<IResult> ReadAsync(HttpContext context, string provider, string? from, string? to)
    {
        if (provider is not ("codex" or "claude") ||
            (provider == "codex" ? options.Agents.CodexHome is null : options.Agents.ClaudeHome is null))
            return Results.NotFound();
        if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
            !DateOnly.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ||
            context.Request.Query.Count != 2 || context.Request.Query["from"].Count != 1 || context.Request.Query["to"].Count != 1)
            return Results.BadRequest(new { error = "InvalidDateRange" });
        var ct = context.RequestAborted;
        if (!await _slots.WaitAsync(0, ct)) return Results.StatusCode(429);
        try
        {
            var agent = publisher.Latest?.Agents.FirstOrDefault(a => a.Provider == provider);
            // Do not expose a misleading zero before the first successful ingestion attempt.
            if (agent?.RecordedLifetime is null) return Results.StatusCode(503);
            var key = new SourceKey(MonitoringDomain.Agent, provider, options.Agents.Subject ?? Environment.MachineName);
            var history = statistics.ReadDays(key, start, end, clock.GetUtcNow(), ct);
            return Results.Ok(new AgentHistoryView(1, provider, agent.Consumption, agent.Coverage, history));
        }
        catch (ArgumentException) { return Results.BadRequest(new { error = "InvalidDateRange" }); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return Results.StatusCode(503); }
        finally { _slots.Release(); }
    }

    public void Dispose() => _slots.Dispose();
}
