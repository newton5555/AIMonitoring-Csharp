using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Qoder;

/// <summary>Projection of documented Qoder getUsageInfo() account quota. Session credits are not account quota.</summary>
public static class QoderQuotaParser
{
    public static CreditAccountQuota? Parse(ReadOnlyMemory<byte> json)
    {
        if (json.Length > 1024 * 1024) throw new InvalidDataException("Qoder quota payload exceeds limit.");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        // The SDK exposes the direct UsageInfo object. Its control response can wrap it as usage.
        if (root.TryGetProperty("usage", out var wrapped))
        {
            if (wrapped.ValueKind != JsonValueKind.Object) return null;
            root = wrapped;
        }
        var plan = ReadBucket(root, "userQuota", "total");
        var addOn = ReadBucket(root, "addOnQuota", "total");
        var org = ReadBucket(root, "orgResourcePackage", "cap");
        var percent = Percentage(root, "totalUsagePercentage");
        // A session-only reply must not be presented as a successful account reading.
        if (plan is null && addOn is null && org is null && percent is null) return null;
        return new("global", Text(root, "userType"), plan, addOn, org, percent,
            Expiry(root), Boolean(root, "isQuotaExceeded"), Boolean(root, "isPlanQuotaProrated"));
    }

    private static CreditQuotaBucket? ReadBucket(JsonElement root, string key, string capacityField)
    {
        if (!root.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.Object) return null;
        var unit = Text(v, "unit");
        // Unknown units are not assumed to be Credits.
        if (!string.Equals(unit, "credits", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(unit, "credit", StringComparison.OrdinalIgnoreCase)) return null;
        var total = Amount(v, capacityField);
        var used = Amount(v, "used");
        var remaining = Amount(v, "remaining");
        var percent = Percentage(v, "percentage");
        if (total is null && used is null && remaining is null && percent is null) return null;
        return new(total, used, remaining, percent, "credits", Boolean(v, "available"));
    }

    private static decimal? Amount(JsonElement obj, string field) =>
        obj.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetDecimal(out var n) && n >= 0 ? n : null;

    private static decimal? Percentage(JsonElement obj, string field) =>
        Amount(obj, field) is { } n && n <= 1 ? n * 100 : null;

    private static bool? Boolean(JsonElement obj, string field) =>
        obj.TryGetProperty(field, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : null;

    private static string? Text(JsonElement obj, string field) =>
        obj.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String &&
        v.GetString() is { Length: > 0 and <= 100 } text ? text : null;

    private static DateTimeOffset? Expiry(JsonElement obj)
    {
        if (!obj.TryGetProperty("expiresAt", out var v) || v.ValueKind != JsonValueKind.Number ||
            !v.TryGetInt64(out var ms) || ms <= 0) return null;
        try { var date = DateTimeOffset.FromUnixTimeMilliseconds(ms); return date.Year == 9999 ? null : date; }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
