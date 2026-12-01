using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Codex;

/// <summary>Provider-reported account daily buckets. Missing dates are not confirmed zero.
/// The provider does not identify the contributing machine or specify a time zone.</summary>
public static class CodexAccountUsageParser
{
    public static ImmutableArray<AccountTokenDay>? Parse(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid account usage.");
        if (!result.TryGetProperty("dailyUsageBuckets", out var buckets) ||
            buckets.ValueKind == JsonValueKind.Null) return null;
        if (buckets.ValueKind != JsonValueKind.Array || buckets.GetArrayLength() > 4096)
            throw new InvalidDataException("Invalid account daily buckets.");
        var days = new SortedDictionary<DateOnly, long>();
        foreach (var bucket in buckets.EnumerateArray())
        {
            if (bucket.ValueKind != JsonValueKind.Object ||
                !bucket.TryGetProperty("startDate", out var date) || date.ValueKind != JsonValueKind.String ||
                !DateOnly.TryParseExact(date.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ||
                !bucket.TryGetProperty("tokens", out var tokens) || tokens.ValueKind != JsonValueKind.Number ||
                !tokens.TryGetInt64(out var count) || count < 0 || !days.TryAdd(day, count))
                throw new InvalidDataException("Invalid or duplicate account daily bucket.");
        }
        return days.Select(d => new AccountTokenDay(d.Key, d.Value)).ToImmutableArray();
    }
}
