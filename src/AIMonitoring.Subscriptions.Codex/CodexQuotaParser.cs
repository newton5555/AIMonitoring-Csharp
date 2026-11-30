using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Codex;

/// <summary>AccountKey is a pseudonymous hash of the backend account ID, not an authentication token.
/// Null means the response cannot be bound to a fixed account.</summary>
public sealed record CodexQuotaReading(string? AccountKey, SubscriptionObservation Observation);

public static class CodexQuotaParser
{
    public static CodexQuotaReading Parse(JsonElement result, DateTimeOffset observedAt)
    {
        var historical = Property(result, "rateLimits");
        if (historical.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Missing Codex rate limit snapshot.");
        var multi = Property(result, "rateLimitsByLimitId");
        var windows = ImmutableArray.CreateBuilder<QuotaWindow>();
        var primaryId = Text(historical, "limitId") ?? "codex";
        var primary = historical;
        if (multi.ValueKind == JsonValueKind.Object)
        {
            var buckets = multi.EnumerateObject().ToArray();
            if (buckets.Length > 128) throw new InvalidDataException("Too many quota buckets.");
            foreach (var bucket in buckets.OrderBy(b => b.Name, StringComparer.Ordinal))
            {
                if (bucket.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid quota bucket.");
                AddWindows(windows, bucket.Name, bucket.Value);
                if (bucket.Name == primaryId) primary = bucket.Value;
            }
            if (!buckets.Any(b => b.Name == primaryId)) AddWindows(windows, primaryId, historical);
        }
        else AddWindows(windows, primaryId, historical);

        var credits = Property(primary, "credits");
        SubscriptionCredits? creditInfo = null;
        if (credits.ValueKind == JsonValueKind.Object)
        {
            var value = Text(credits, "balance");
            decimal? balance = decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture,
                out var parsed) && parsed >= 0 ? parsed : null;
            creditInfo = new(balance, Boolean(credits, "hasCredits"), Boolean(credits, "unlimited"));
        }
        var resetCredits = Integer(Property(result, "rateLimitResetCredits"), "availableCount");
        if (resetCredits < 0) throw new InvalidDataException("Invalid reset credit count.");
        var account = Text(result, "accountId");
        var key = string.IsNullOrWhiteSpace(account) ? null :
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("codex-account:" + account)));
        return new(key, new SubscriptionObservation(observedAt,
            Text(primary, "planType") ?? Text(historical, "planType"), windows.ToImmutable(), null, null)
        {
            Credits = creditInfo,
            AvailableResetCredits = resetCredits,
            OrdinaryUsageAllowed = Boolean(result, "ordinaryUsageAllowed")
        });
    }

    private static void AddWindows(ImmutableArray<QuotaWindow>.Builder output, string limit, JsonElement bucket)
    {
        foreach (var slot in new[] { "primary", "secondary" })
        {
            var window = Property(bucket, slot);
            if (window.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) continue;
            if (window.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid quota window.");
            var value = Property(window, "usedPercent");
            double? percent = null;
            if (value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var parsed) ||
                    !double.IsFinite(parsed) || parsed is < 0 or > 100)
                    throw new InvalidDataException("Invalid quota percent.");
                percent = parsed;
            }
            var minutes = Integer(window, "windowDurationMins");
            TimeSpan? duration = null;
            if (minutes is { } m)
            {
                if (m <= 0 || m > 5256000) throw new InvalidDataException("Invalid quota duration.");
                duration = TimeSpan.FromMinutes(m);
            }
            var seconds = Integer(window, "resetsAt");
            DateTimeOffset? reset = null;
            if (seconds is { } epoch)
            {
                if (epoch is < -62135596800L or > 253402300799L)
                    throw new InvalidDataException("Invalid reset timestamp.");
                reset = DateTimeOffset.FromUnixTimeSeconds(epoch);
            }
            var label = minutes switch { 300 => "5h", 10080 => "weekly", _ => slot };
            output.Add(new QuotaWindow(limit + "/" + slot + "/" + label, percent, reset)
            {
                LimitId = limit, Slot = slot, Duration = duration
            });
        }
    }

    private static JsonElement Property(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) ? value : default;
    private static string? Text(JsonElement root, string name) =>
        Property(root, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    private static bool? Boolean(JsonElement root, string name) => Property(root, name).ValueKind switch
    {
        JsonValueKind.True => true, JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => throw new InvalidDataException("Invalid quota boolean.")
    };
    private static long? Integer(JsonElement root, string name)
    {
        var value = Property(root, name);
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var n))
            throw new InvalidDataException("Invalid quota integer.");
        return n;
    }
}
