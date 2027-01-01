using System.Collections.Immutable;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Antigravity;

/// <summary>Only Gemini model-pool buckets. Never merge the 3p pool or infer a duration.</summary>
public static class GeminiQuotaParser
{
    public static SubscriptionObservation? ParseLive(JsonElement root, DateTimeOffset observedAt, string? plan = null)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var envelope = Object(root, "response") ?? Object(root, "summary") ?? root;
        if (!envelope.TryGetProperty("groups", out var groups) || groups.ValueKind != JsonValueKind.Array) return null;
        var rows = new List<JsonElement>();
        foreach (var group in groups.EnumerateArray())
            if (group.ValueKind == JsonValueKind.Object && group.TryGetProperty("buckets", out var buckets) && buckets.ValueKind == JsonValueKind.Array)
                rows.AddRange(buckets.EnumerateArray());
        return ParseRows(rows, observedAt, SafePlan(plan), false);
    }

    public static SubscriptionObservation? ParseIslandCache(JsonElement root, DateTimeOffset now, TimeSpan maxAge)
    {
        var cache = Object(root, "AntigravityUsageStore.lastSnapshot.v1");
        if (cache is not { } c || Date(c, "UpdatedAt") is not { } at ||
            at > now || now - at > maxAge || Object(c, "Snapshot") is not { } snapshot ||
            !snapshot.TryGetProperty("Buckets", out var rows) || rows.ValueKind != JsonValueKind.Array) return null;
        return ParseRows(rows.EnumerateArray(), at, SafePlan(String(snapshot, "TierLabel")), true);
    }

    public static string? ParsePlan(JsonElement root)
    {
        var status = Object(root, "userStatus") ?? root;
        return Object(status, "userTier") is { } tier ? SafePlan(String(tier, "name")) : null;
    }

    private static SubscriptionObservation? ParseRows(IEnumerable<JsonElement> rows, DateTimeOffset at, string? plan, bool cache)
    {
        var windows = ImmutableArray.CreateBuilder<QuotaWindow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var id = String(row, cache ? "BucketId" : "bucketId");
            var hours = id switch { "gemini-5h" => 5, "gemini-weekly" => 168, _ => 0 };
            if (hours == 0) continue;
            if (!seen.Add(id!)) return null; // ambiguous, do not choose arbitrarily
            if (row.TryGetProperty("disabled", out var disabled) && disabled.ValueKind == JsonValueKind.True) continue;
            if (cache && row.TryGetProperty("Disabled", out disabled) && disabled.ValueKind == JsonValueKind.True) continue;
            var window = String(row, cache ? "Window" : "window");
            if (window is not null && (hours == 5
                ? window is not ("5h" or "five_hour" or "fivehour")
                : window is not ("weekly" or "7d"))) continue;
            var fraction = Fraction(row, cache ? "UsedPercent" : "remainingFraction");
            if (fraction is not { } f || !double.IsFinite(f) || f < 0 || f > 1) continue;
            if (!TryReadReset(row, cache ? "ResetAt" : "resetTime", out var reset)) continue;
            windows.Add(new(hours == 5 ? "Gemini 5h" : "Gemini weekly", (cache ? f : 1 - f) * 100, reset)
            {
                Duration = TimeSpan.FromHours(hours), LimitId = "gemini", Slot = hours == 5 ? "five_hour" : "weekly"
            });
        }
        return new(at, plan, windows.ToImmutable(), null, null);
    }
    internal static bool TryReadReset(JsonElement row, string field, out DateTimeOffset? reset)
    {
        reset = Date(row, field);
        return reset.HasValue || !row.TryGetProperty(field, out var value) || value.ValueKind == JsonValueKind.Null;
    }

    private static string? SafePlan(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 100 && !value.Any(char.IsControl) && !value.Contains('@') ? value : null;
    private static JsonElement? Object(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;
    private static string? String(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static DateTimeOffset? Date(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out var at) ? at : null;
    private static double? Fraction(JsonElement row, string name)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (value.TryGetProperty("value", out var v)) value = v;
            else if (value.TryGetProperty("remainingFraction", out var f)) value = f;
            else return null;
        }
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n)) return n;
        return value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : null;
    }
}
