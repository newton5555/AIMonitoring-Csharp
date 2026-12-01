using System.Collections.Immutable;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Antigravity;

/// <summary>Official statusline quota exchange. Capture time is not a guarantee of a provider refresh.
/// Only the latest unbound local CLI observation is shown, not account history.</summary>
public sealed class GeminiStatuslineQuotaSource(string path, TimeProvider? clock = null) : IMonitoringSource
{
    public SourceKey Key { get; } = new(MonitoringDomain.Subscription, "antigravity", "statusline");
    public TimeSpan Interval => TimeSpan.FromSeconds(15);
    public async ValueTask<Observation> CollectAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked AGY statusline capture is unsupported.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length is < 1 or > 65536) throw new InvalidDataException("Invalid AGY statusline capture size.");
        var bytes = new byte[(int)file.Length];
        await file.ReadExactlyAsync(bytes, ct);
        using var doc = JsonDocument.Parse(bytes);
        return Parse(doc.RootElement, (clock ?? TimeProvider.System).GetUtcNow())
            ?? throw new GeminiQuotaCacheUnavailableException();
    }

    public static SubscriptionObservation? Parse(JsonElement root, DateTimeOffset now)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var version) || version != 1 ||
            !root.TryGetProperty("captured_at", out var t) || t.ValueKind != JsonValueKind.String ||
            !t.TryGetDateTimeOffset(out var at) || at > now || now - at > TimeSpan.FromMinutes(10) ||
            !root.TryGetProperty("quota", out var quota) || quota.ValueKind != JsonValueKind.Object) return null;
        string? plan = root.TryGetProperty("plan_tier", out var tier) && tier.ValueKind == JsonValueKind.String ? tier.GetString() : null;
        if (plan is not null && (plan.Length > 100 || plan.Any(char.IsControl) || plan.Contains('@'))) plan = null;
        var windows = ImmutableArray.CreateBuilder<QuotaWindow>();
        foreach (var (id, hours) in new[] { ("gemini-weekly", 168), ("gemini-5h", 5) })
        {
            if (!quota.TryGetProperty(id, out var row) || row.ValueKind != JsonValueKind.Object ||
                (row.TryGetProperty("disabled", out var disabled) && disabled.ValueKind == JsonValueKind.True) ||
                !row.TryGetProperty("remaining_fraction", out var value) || value.ValueKind != JsonValueKind.Number ||
                !value.TryGetDouble(out var remaining) || !double.IsFinite(remaining) || remaining < 0 || remaining > 1) continue;
            DateTimeOffset? reset = row.TryGetProperty("reset_time", out var r) && r.ValueKind == JsonValueKind.String &&
                r.TryGetDateTimeOffset(out var date) ? date : null;
            if (reset is { } when && when <= now) continue;
            windows.Add(new(hours == 5 ? "Gemini 5h" : "Gemini weekly", (1 - remaining) * 100, reset)
            { Duration = TimeSpan.FromHours(hours), LimitId = "gemini", Slot = hours == 5 ? "five_hour" : "weekly" });
        }
        return new(at, plan, windows.ToImmutable(), null, null);
    }
}
