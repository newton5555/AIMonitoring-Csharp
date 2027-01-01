using AIMonitoring.Core;
using AIMonitoring.Subscriptions.Antigravity;
using AIMonitoring.Subscriptions.Claude;
using AIMonitoring.Subscriptions.Codex;
using AIMonitoring.Subscriptions.Qoder;

namespace AIMonitoring.Quota.Probe;

// Explicit opt-in only. Never print raw responses, account identifiers, paths or exception messages.
internal static class LocalQuotaCheck
{
    public static async Task<int> RunAsync(string provider)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        try
        {
            IMonitoringSource source = provider switch
            {
                "codex" => new CodexCurrentQuotaSource(new CodexAppServerQuotaClient(
                    Path.Combine(local, "Programs", "OpenAI", "Codex", "bin", "codex.exe"), Path.Combine(home, ".codex"))),
                "claude" => new ClaudeStatuslineQuotaSource(Path.Combine(home, ".claude", "aimonitoring-quota.json")),
                "agy" => new GeminiHeadlessQuotaSource(null, dedicatedOnly: true),
                "agy-cache" => new GeminiIslandQuotaSource(Path.Combine(roaming, "AgentIsland", "settings.json")),
                "agy-statusline" => new GeminiStatuslineQuotaSource(Path.Combine(home, ".gemini", "antigravity-cli", "aimonitoring-gemini-quota.json")),
                "qoder" => new QoderCliQuotaSource(Path.Combine(home, ".qoder", "bin", "qodercli", "qodercli.exe"), TimeProvider.System),
                "qoder-cn" => new QoderCliQuotaSource(Path.Combine(home, ".qoder-cn", "bin", "qoderclicn", "qoderclicn.exe"), TimeProvider.System, "cn"),
                "desktop" => new QoderDesktopQuotaSource(Path.Combine(roaming, "com.qoder.app.stable", "logs")),
                "desktop-cn" => new QoderDesktopQuotaSource(Path.Combine(roaming, "com.qodercn.app.stable", "logs"), edition: "cn"),
                _ => throw new ArgumentException()
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var sample = (SubscriptionObservation)await source.CollectAsync(timeout.Token);
            var now = DateTimeOffset.UtcNow;
            var age = now - sample.ObservedAt;
            if (age < TimeSpan.Zero || age > TimeSpan.FromMinutes(10))
            {
                Console.WriteLine($"{provider}: stale ageMinutes={age.TotalMinutes:F0}");
                return 1;
            }
            var windows = sample.Quotas.Where(w => w.UsedPercent.HasValue && !(w.ResetsAt <= now)).ToArray();
            Console.WriteLine($"{provider}: windows={windows.Length} fiveHour={windows.Any(w => w.Duration == TimeSpan.FromHours(5))} weekly={windows.Any(w => w.Duration == TimeSpan.FromDays(7))} resets={windows.Count(w => w.ResetsAt.HasValue)}");
            if (sample.CreditQuota is { } credit)
            {
                Console.WriteLine($"{provider}: included={credit.Included != null} addOn={credit.AddOn != null} organization={credit.Organization != null} overall={credit.OverallUsedPercent.HasValue}");
                ReportBucket("included", credit.Included);
                ReportBucket("addOn", credit.AddOn);
                ReportBucket("organization", credit.Organization);
            }
            return windows.Length > 0 || sample.CreditQuota != null ? 0 : 1;
        }
        catch (Exception error)
        {
            Console.WriteLine($"Unavailable: {error.GetType().Name}");
            return 1;
        }
    }

    private static void ReportBucket(string name, CreditQuotaBucket? bucket)
    {
        if (bucket is null) return;
        bool? consistent = bucket.Total is { } total && bucket.Used is { } used && bucket.Remaining is { } remaining
            ? total - used == remaining : null;
        Console.WriteLine($"{name}: remainingProvided={bucket.Remaining.HasValue} totalMinusUsedMatches={consistent?.ToString() ?? "unknown"}");
    }
}
