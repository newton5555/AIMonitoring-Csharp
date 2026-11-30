using System.Collections.Immutable;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Claude;

/// <summary>Parses the documented Claude Code status-line rate_limits object.
/// It is an unbound preview of the producer's last reported quota, not an authenticated
/// account query. The caller supplies the actual capture time; reading later is not refreshing.
/// https://code.claude.com/docs/en/statusline</summary>
public static class ClaudeStatuslineQuotaParser
{
    public static SubscriptionObservation? Parse(JsonElement payload, DateTimeOffset capturedAt)
    {
        if (payload.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid status-line payload.");
        if (!payload.TryGetProperty("rate_limits", out var limits) || limits.ValueKind == JsonValueKind.Null)
            return null;
        if (limits.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid rate limits.");
        var windows = ImmutableArray.CreateBuilder<QuotaWindow>();
        Add("five_hour", "5h", TimeSpan.FromHours(5));
        Add("seven_day", "weekly", TimeSpan.FromDays(7));
        return windows.Count == 0 ? null : new SubscriptionObservation(capturedAt, null, windows.ToImmutable(), null, null);

        void Add(string field, string name, TimeSpan duration)
        {
            if (!limits.TryGetProperty(field, out var value) || value.ValueKind == JsonValueKind.Null) return;
            if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid quota window.");
            double? percent = null;
            DateTimeOffset? resets = null;
            if (value.TryGetProperty("used_percentage", out var used) && used.ValueKind != JsonValueKind.Null)
            {
                if (used.ValueKind != JsonValueKind.Number || !used.TryGetDouble(out var n) ||
                    !double.IsFinite(n) || n is < 0 or > 100)
                    throw new InvalidDataException("Invalid quota percentage.");
                percent = n;
            }
            if (value.TryGetProperty("resets_at", out var reset) && reset.ValueKind != JsonValueKind.Null)
            {
                if (reset.ValueKind != JsonValueKind.Number || !reset.TryGetInt64(out var n) ||
                    n is < -62135596800L or > 253402300799L)
                    throw new InvalidDataException("Invalid quota reset time.");
                resets = DateTimeOffset.FromUnixTimeSeconds(n);
            }
            windows.Add(new QuotaWindow(name, percent, resets) { Duration = duration, LimitId = "claude", Slot = field });
        }
    }
}
