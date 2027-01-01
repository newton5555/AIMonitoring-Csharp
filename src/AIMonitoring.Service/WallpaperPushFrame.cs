using System.Text.Json;
using System.Text.Json.Serialization;
using AIMonitoring.Core;

namespace AIMonitoring.Service;

// Build an allowlist projection. Never serialize source objects or provider-supplied labels.
internal static class WallpaperPushFrame
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal static string Project(MonitoringFrame frame)
    {
        var agents = frame.Agents.Where(a => Known(a.Provider)).Select(a =>
        {
            var stats = a.Consumption.State == "fresh" && a.StatisticsError == null ? a.Statistics : null;
            var usage = a.CreditUsage is { Complete: true } u && u.Edition == a.QoderEdition ? u : null;
            return new
            {
                a.Provider,
                activity = Enum.GetName(a.Activity),
                sessions = new { state = State(a.Sessions) },
                consumption = new { state = State(a.Consumption) },
                qoderEdition = Edition(a.QoderEdition),
                statistics = stats == null ? null : new
                {
                    today = new { totalTokens = stats.Today?.TotalTokens },
                    week = new { stats.Week.TotalTokens },
                    yesterday = new { totalTokens = stats.Yesterday?.TotalTokens },
                    month = new { stats.Month.TotalTokens }, year = new { stats.Year.TotalTokens },
                    stats.ConsistentRead, stats.RecentTokensPerSecond
                },
                coverage = a.Coverage == null ? null : new { a.Coverage.FailedFiles, a.Coverage.DeferredFiles },
                creditUsage = usage == null ? null : new
                {
                    edition = Edition(usage.Edition), complete = true, today = Usage(usage.Today),
                    lastSevenDays = Usage(usage.LastSevenDays), yesterday = Usage(usage.Yesterday),
                    monthToDate = Usage(usage.MonthToDate), yearToDate = Usage(usage.YearToDate)
                }
            };
        });
        var quotas = frame.Quotas.Where(q => Known(q.Provider) && q.Health.State == "fresh").Select(q => new
        {
            q.Provider,
            sourceId = q.AccountVerified ? "bound" : q.SourceId switch
            {
                "current-cli" or "statusline/local" or "headless" or "statusline" or "island-cache"
                    or "desktop-cn" or "desktop-global" => q.SourceId,
                _ => "unknown"
            },
            q.AccountVerified, health = new { state = "fresh", q.Health.ObservedAt },
            windows = q.Windows.Where(w => w.DurationSeconds is 18000 or 604800).Select(w => new
            {
                w.DurationSeconds, w.RemainingPercent, w.ResetsAt,
                limitId = w.LimitId is "gemini" or "claude" or "codex" ? w.LimitId : null
            }),
            accountTokenUsage = q.AccountVerified && q.AccountTokenUsage is { } t
                ? new { t.TodayTokens, t.RecentSevenTokens } : null,
            creditQuota = q.CreditQuota is { } c ? new
            {
                edition = Edition(c.Edition), c.OverallUsedPercent, c.QuotaExceeded, c.ExpiresAt,
                included = Bucket(c.Included), addOn = Bucket(c.AddOn), organization = Bucket(c.Organization)
            } : null
        });
        return JsonSerializer.Serialize(new { agents, quotas }, Options);
    }

    private static bool Known(string name) => name is "codex" or "claude" or "antigravity" or "qoder";
    private static string State(SourceHealth health) => health.State == "fresh" ? "fresh" : "unknown";
    private static string? Edition(string? edition) => edition is "global" or "cn" ? edition : null;
    private static object? Usage(CreditUsagePeriod? p) => p == null ? null : new { p.BillableCredits, p.NonBillableCredits };
    private static object? Bucket(CreditQuotaBucket? b) => b?.Unit != "credits" ? null :
        new { unit = "credits", b.Total, b.Used, b.Remaining, b.UsedPercent, b.Available };
}
