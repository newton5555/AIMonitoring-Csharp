using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Storage;

namespace AIMonitoring.Agents.Claude;

/// <summary>Adapts the assistant usage parsing in AgentIsland-Csharp ClaudeLogParser
/// (67e8d334f99fdf762e77c1782fb5b59ec4a0187c, MIT). No transcript content is persisted.
/// Claude input_tokens excludes cache creation/read, unlike the normalized ledger.</summary>
public sealed class ClaudeTranscriptParser : IConsumptionLineParser
{
    public ClaudeTranscriptParser(string? state = null)
    {
        if (state is not null) throw new InvalidDataException("Unexpected Claude parser state.");
    }

    public string? CaptureState() => null;

    public ConsumptionEvent? Parse(ReadOnlyMemory<byte> line)
    {
        if (line.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) line = line[3..];
        if (line.IsEmpty) return null;
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        if (Text(root, "type") != "assistant") return null;
        var message = Property(root, "message");
        var usage = Property(message, "usage");
        if (usage.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (usage.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid Claude usage.");
        var model = Text(message, "model");
        if (model is not null && (model == "<synthetic>" ||
            model.StartsWith("synthetic", StringComparison.OrdinalIgnoreCase))) return null;
        var input = Count(usage, "input_tokens") ?? throw new InvalidDataException("Missing Claude input count.");
        var output = Count(usage, "output_tokens") ?? throw new InvalidDataException("Missing Claude output count.");
        var reportedCreation = Count(usage, "cache_creation_input_tokens");
        var creation = reportedCreation ?? 0;
        var details = Property(usage, "cache_creation");
        long? oneHour = null;
        if (details.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            if (details.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid cache creation lifetime breakdown.");
            var five = Count(details, "ephemeral_5m_input_tokens");
            var hour = Count(details, "ephemeral_1h_input_tokens");
            if (five is { } f && hour is { } h)
            {
                if (f > long.MaxValue - h || reportedCreation is { } total && total != f + h)
                    throw new InvalidDataException("Inconsistent cache creation lifetime breakdown.");
                creation = f + h;
                oneHour = h;
            }
        }
        if (creation == 0) oneHour = 0;
        var read = Count(usage, "cache_read_input_tokens") ?? 0;
        if (input > long.MaxValue - creation || input + creation > long.MaxValue - read)
            throw new InvalidDataException("Claude input count overflow.");
        var totalInput = input + creation + read;
        if (totalInput == 0 && output == 0) return null;
        var session = Text(root, "sessionId");
        if (string.IsNullOrWhiteSpace(session)) throw new InvalidDataException("Missing Claude session ID.");
        if (!DateTimeOffset.TryParse(Text(root, "timestamp"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var timestamp))
            throw new InvalidDataException("Invalid Claude timestamp.");
        var messageId = Text(message, "id");
        var requestId = Text(root, "requestId");
        var uuid = Text(root, "uuid");
        // A response may be copied across transcript lines. Prefer provider IDs;
        // do not derive identity from token shape alone (unrelated calls can match).
        var identity = !string.IsNullOrWhiteSpace(messageId)
            ? JsonSerializer.Serialize(new { kind = "message", messageId })
            : !string.IsNullOrWhiteSpace(requestId)
                ? JsonSerializer.Serialize(new { kind = "request", requestId })
                : !string.IsNullOrWhiteSpace(uuid)
                    ? JsonSerializer.Serialize(new { kind = "uuid", uuid })
                    : "raw:" + Convert.ToHexString(SHA256.HashData(line.Span));
        var eventId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("claude:" + identity)));
        return new(eventId, timestamp, session, string.IsNullOrWhiteSpace(model) ? null : model,
            totalInput, output, read, null)
        {
            CacheCreationTokens = creation,
            CacheCreationOneHourTokens = oneHour,
            ReplayTimestampPolicy = !string.IsNullOrWhiteSpace(messageId) || !string.IsNullOrWhiteSpace(requestId)
                ? ConsumptionReplayTimestampPolicy.KeepFirstAccepted
                : ConsumptionReplayTimestampPolicy.Exact
        };
    }

    private static JsonElement Property(JsonElement root, string key) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value) ? value : default;
    private static string? Text(JsonElement root, string key) =>
        Property(root, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    private static long? Count(JsonElement root, string key)
    {
        var value = Property(root, key);
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var count) || count < 0)
            throw new InvalidDataException("Invalid Claude token count.");
        return count;
    }
}
