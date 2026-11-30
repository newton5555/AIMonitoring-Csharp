using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Storage;

namespace AIMonitoring.Agents.Codex;

// Adapted from AgentIsland-Csharp CodexLogParser and CodexReplayGuardTests,
// commit 67e8d334f99fdf762e77c1782fb5b59ec4a0187c (MIT; see root LICENSE).
// Unlike the original, state is persisted atomically with the cursor;
// input tokens include the cached subset, and missing model remains unknown.
public sealed record CodexParserState(int Version = 1, string? SessionId = null,
    string? Model = null, long? TotalInput = null, long? TotalOutput = null, long Epoch = 0);

public sealed class CodexRolloutParser : IConsumptionLineParser
{
    private CodexParserState _state;
    public CodexRolloutParser(string? state = null)
    {
        _state = state is null ? new() :
            JsonSerializer.Deserialize<CodexParserState>(state) ?? throw new InvalidDataException("Invalid parser state.");
        if (_state.Version != 1 || _state.Epoch < 0)
            throw new InvalidDataException("Unsupported Codex parser state.");
    }

    public string CaptureState() => JsonSerializer.Serialize(_state);

    public ConsumptionEvent? Parse(ReadOnlyMemory<byte> line)
    {
        if (line.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) line = line[3..];
        if (line.IsEmpty) return null;
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        var type = Text(root, "type");
        var payload = Object(root, "payload");
        if (type == "session_meta")
        {
            var id = Text(payload, "id");
            if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Missing Codex session ID.");
            if (_state.SessionId is not null && _state.SessionId != id)
                throw new InvalidDataException("Session changed inside a rollout.");
            _state = _state with { SessionId = id };
            return null;
        }
        if (type == "turn_context")
        {
            if (Text(payload, "model") is { Length: > 0 } model)
                _state = _state with { Model = model };
            return null;
        }
        if (type != "event_msg" || Text(payload, "type") != "token_count") return null;
        var info = Object(payload, "info");
        var usage = Object(info, "last_token_usage");
        if (usage.ValueKind != JsonValueKind.Object) return null;
        if (_state.SessionId is not { } session)
            throw new InvalidDataException("Token event precedes session metadata.");
        var input = RequiredCount(usage, "input_tokens");
        var output = RequiredCount(usage, "output_tokens");
        var cached = Count(usage, "cached_input_tokens");
        var reasoning = Count(usage, "reasoning_output_tokens");
        if (cached > input || reasoning > output)
            throw new InvalidDataException("Invalid Codex token subset.");
        var totals = Object(info, "total_token_usage");
        var totalIn = Count(totals, "input_tokens");
        var totalOut = Count(totals, "output_tokens");
        if (totalIn.HasValue != totalOut.HasValue)
            throw new InvalidDataException("Incomplete cumulative token pair.");
        var epoch = _state.Epoch;
        string eventId;
        if (totalIn is { } ti && totalOut is { } to)
        {
            if (_state.TotalInput == ti && _state.TotalOutput == to) return null;
            if (ti < _state.TotalInput || to < _state.TotalOutput) epoch = checked(epoch + 1);
            eventId = Hash(JsonSerializer.Serialize(new { session, epoch, ti, to }));
        }
        else
        {
            // Older events have no cumulative counter. Exact raw-record replay
            // is detectable; semantic duplicates with changed timestamps are not.
            eventId = Hash(session + ":legacy:" + Convert.ToHexString(SHA256.HashData(line.Span)));
        }
        if (input == 0 && output == 0) return null;
        if (!DateTimeOffset.TryParse(Text(root, "timestamp"), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var timestamp))
            throw new InvalidDataException("Invalid Codex token timestamp.");
        if (totalIn.HasValue)
            _state = _state with { TotalInput = totalIn, TotalOutput = totalOut, Epoch = epoch };
        return new ConsumptionEvent(eventId, timestamp, session, _state.Model, input, output, cached, reasoning);
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static JsonElement Object(JsonElement root, string key) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.Object ? value : default;
    private static string? Text(JsonElement root, string key) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static long RequiredCount(JsonElement root, string key) =>
        Count(root, key) ?? throw new InvalidDataException("Missing required token count.");
    private static long? Count(JsonElement root, string key)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(key, out var value) ||
            value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number) || number < 0)
            throw new InvalidDataException("Invalid token count.");
        return number;
    }
}
