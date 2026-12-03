using System.Globalization;
using AIMonitoring.Core;
using AIMonitoring.Agents.Qoder;
using AIMonitoring.Sdk;

namespace AIMonitoring.Service;

public sealed record AgentHistoryView(int ProtocolVersion, string Provider, SourceHealth Consumption,
    AgentCollectionCoverage? Coverage, LocalDailyHistory History);
public sealed record WallpaperDailyTokens(DateOnly Date, long? TotalTokens);
public sealed record WallpaperDailyCredits(DateOnly Date, decimal? TotalCredits, string Edition = "global");
public sealed record QoderHistoryView(int ProtocolVersion, string Provider, string Unit, SourceHealth Consumption,
    AgentCollectionCoverage? Coverage, QoderDailyHistory History, string Edition = "global");

/// <summary>Bounded aggregate-only history. Only configured agent sources; never exposes paths or session IDs.
/// No queue: two concurrent historical readers, independent of the cached snapshot endpoint.</summary>
public sealed class HistoryEndpoint(ConsumptionStatistics statistics, LocalMonitoringOptions options,
    SnapshotPublisher publisher, TimeProvider clock, QoderCreditStatistics? creditStatistics = null) : IDisposable
{
    private readonly SemaphoreSlim _slots = new(2, 2);

    public async Task<IResult> ReadAsync(HttpContext context, string provider, string? from, string? to)
    {
        if (!options.Agents.IsEnabled(provider))
            return Results.NotFound();
        if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
            !DateOnly.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ||
            context.Request.Query.Count != 2 || context.Request.Query["from"].Count != 1 || context.Request.Query["to"].Count != 1)
            return Results.BadRequest(new { error = "InvalidDateRange" });
        return await ReadRangeAsync(context, provider, start, end, clock.GetUtcNow(), wallpaper: false);
    }

    public Task<IResult> ReadRecentForWallpaperAsync(HttpContext context, string provider)
    {
        if (!options.Agents.IsEnabled(provider)) return Task.FromResult(Results.NotFound());
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, options.ResolveTimeZone()).DateTime);
        return ReadRangeAsync(context, provider, today.AddDays(-14), today.AddDays(1), now, wallpaper: true);
    }

    private async Task<IResult> ReadRangeAsync(HttpContext context, string provider, DateOnly start, DateOnly end,
        DateTimeOffset now, bool wallpaper)
    {
        var ct = context.RequestAborted;
        if (!await _slots.WaitAsync(0, ct)) return Results.StatusCode(429);
        try
        {
            var agent = publisher.Latest?.Agents.FirstOrDefault(a => a.Provider == provider);
            if (provider == "qoder")
            {
                if (creditStatistics is null || agent?.CreditUsage is not { Complete: true } ||
                    agent.Consumption.State != "fresh" || agent.CreditUsage.Edition != options.Agents.QoderEdition)
                    return Results.StatusCode(503);
                var creditHistory = creditStatistics.ReadDays(options.Agents.QoderEdition == "cn" ? QoderEdition.China : QoderEdition.Global, start, end, now, ct);
                if (wallpaper)
                    return Results.Ok(creditHistory.Days.Select(day =>
                        new WallpaperDailyCredits(day.Date, day.Period.BillableCredits, options.Agents.QoderEdition)).ToArray());
                return Results.Ok(new QoderHistoryView(1, provider, "credits", agent.Consumption, agent.Coverage, creditHistory, options.Agents.QoderEdition));
            }
            // Do not expose a misleading zero before the first successful ingestion attempt.
            if (agent?.RecordedLifetime is null || (wallpaper && agent.Consumption.State != "fresh")) return Results.StatusCode(503);
            var key = new SourceKey(MonitoringDomain.Agent, provider, options.Agents.Subject ?? Environment.MachineName);
            var history = statistics.ReadDays(key, start, end, now, ct);
            if (wallpaper)
            {
                var canShowZero = history.ConsistentRead && agent.Coverage is { FailedFiles: 0, DeferredFiles: 0 };
                return Results.Ok(history.Days.Select(day =>
                {
                    var total = day.Period.TotalTokens;
                    return new WallpaperDailyTokens(day.Date, total == 0 && !canShowZero ? null : total);
                }).ToArray());
            }
            return Results.Ok(new AgentHistoryView(1, provider, agent.Consumption, agent.Coverage, history));
        }
        catch (ArgumentException) { return Results.BadRequest(new { error = "InvalidDateRange" }); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return Results.StatusCode(503); }
        finally { _slots.Release(); }
    }

    public void Dispose() => _slots.Dispose();
}
