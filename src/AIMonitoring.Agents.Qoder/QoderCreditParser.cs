using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIMonitoring.Agents.Qoder;

public sealed record QoderCreditEvent(string RequestKey, DateTimeOffset OccurredAt,
    decimal Credits, decimal? OriginalCredits, bool Billable);

/// <summary>Parses only observed credits; never estimates tokens or reads credentials.</summary>
public static class QoderCreditParser
{
    public static QoderCreditEvent? Parse(ReadOnlyMemory<byte> line)
    {
        if (line.IsEmpty) return null;
        using var doc = JsonDocument.Parse(line);
        var row = doc.RootElement;
        if (row.ValueKind != JsonValueKind.Object ||
            !row.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
            type.GetString() != "assistant") return null;
        if (!row.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object ||
            !message.TryGetProperty("usage", out var usage) || usage.ValueKind == JsonValueKind.Null) return null;
        if (usage.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid Qoder usage.");
        if (!usage.TryGetProperty("request_id", out var id) || id.ValueKind != JsonValueKind.String ||
            id.GetString() is not { Length: > 0 and <= 512 } requestId || string.IsNullOrWhiteSpace(requestId))
            throw new InvalidDataException("Missing Qoder request identity.");
        if (!row.TryGetProperty("timestamp", out var timestamp) || timestamp.ValueKind != JsonValueKind.String ||
            !timestamp.TryGetDateTimeOffset(out var at) || timestamp.GetString() is not { } text ||
            !(text.EndsWith('Z') || (text.Length >= 6 && text[^6] is '+' or '-')))
            throw new InvalidDataException("Missing Qoder event timestamp.");
        if (!usage.TryGetProperty("billable", out var billable) ||
            billable.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException("Missing Qoder billable flag.");
        return new(Hash(requestId), at.ToUniversalTime(), Read(usage, "credits"),
            ReadOptional(usage, "original_credits"), billable.GetBoolean());
    }

    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static decimal? ReadOptional(JsonElement usage, string field) =>
        !usage.TryGetProperty(field, out var value) || value.ValueKind == JsonValueKind.Null
            ? null : Read(usage, field);

    private static decimal Read(JsonElement usage, string field)
    {
        if (!usage.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetDecimal(out var amount) || amount < 0)
            throw new InvalidDataException("Invalid Qoder credits.");
        return amount;
    }
}
