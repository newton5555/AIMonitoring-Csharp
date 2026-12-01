using System.Collections.Immutable;
using System.Globalization;
using AIMonitoring.Core;
using AIMonitoring.Sdk;

namespace AIMonitoring.Service;

public sealed record QuotaHistorySample(DateTimeOffset ObservedAt, string? Plan,
    ImmutableArray<QuotaWindowView> Windows, SubscriptionCredits? Credits, bool? OrdinaryUsageAllowed,
    long? AvailableResetCredits);
public sealed record QuotaHistoryView(int ProtocolVersion, string Provider, string SourceId, bool AccountVerified,
    DateTimeOffset FromInclusive, DateTimeOffset ToExclusive, ImmutableArray<QuotaHistorySample> Samples,
    DateTimeOffset? NextAfter);

/// <summary>Read-only sampled quota history. Only explicitly enabled identity-bound accounts.
/// No inference of reset events, no unbound Claude capture history, and no arbitrary ledger keys.</summary>
public sealed class QuotaHistoryEndpoint(LocalMonitoringOptions options, ISubscriptionHistoryStore? store = null) : IDisposable
{
    private readonly SemaphoreSlim _slots = new(2, 2);

    public async Task<IResult> ReadAsync(HttpContext context)
    {
        var query = context.Request.Query;
        if (query.Keys.Any(k => k is not ("sourceId" or "from" or "to" or "pageSize" or "after")) ||
            query.Any(x => x.Value.Count != 1) ||
            query["sourceId"].ToString() is not { Length: 64 } sourceId || !sourceId.All(Uri.IsHexDigit) ||
            !DateOnly.TryParseExact(query["from"].ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from) ||
            !DateOnly.TryParseExact(query["to"].ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to) ||
            from.Year < 1970 || to.DayNumber - from.DayNumber is < 1 or > 92)
            return BadQuery();
        var size = 100;
        if (query.ContainsKey("pageSize") &&
            (!int.TryParse(query["pageSize"], NumberStyles.None, CultureInfo.InvariantCulture, out size) || size is < 1 or > 100))
            return BadQuery();
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(to.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset? after = null;
        if (query.ContainsKey("after"))
        {
            // The response uses ISO 8601 UTC with variable fractional digits. Round-trip without truncating ticks.
            var value = query["after"].ToString();
            string[] formats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"];
            if (!DateTimeOffset.TryParseExact(value, formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var parsed) || parsed.Offset != TimeSpan.Zero || parsed < start || parsed >= end)
                return BadQuery();
            after = parsed;
        }
        var key = sourceId.ToUpperInvariant();
        if (options.CodexAccounts?.Accounts.Any(a => a.Enabled && a.AccountKey == key) != true)
            return Results.NotFound();
        if (store is null) return Results.StatusCode(503);
        var ct = context.RequestAborted;
        if (!await _slots.WaitAsync(0, ct)) return Results.StatusCode(429);
        try
        {
            var page = store.Read(new(new(MonitoringDomain.Subscription, "codex", key), start, end, size, after), ct);
            var samples = page.Observations.Select(q => new QuotaHistorySample(q.ObservedAt, q.Plan,
                q.Quotas.Select(QuotaWindowView.From).ToImmutableArray(), q.Credits,
                q.OrdinaryUsageAllowed, q.AvailableResetCredits)).ToImmutableArray();
            return Results.Ok(new QuotaHistoryView(1, "codex", key, true, start, end, samples, page.NextAfter));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return Results.StatusCode(503); }
        finally { _slots.Release(); }
    }

    private static IResult BadQuery() => Results.BadRequest(new { error = "InvalidQuotaHistoryQuery" });
    public void Dispose() => _slots.Dispose();
}
