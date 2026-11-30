using System.Diagnostics;
using System.Text.Json;

if (args.Length != 1) throw new ArgumentException("Supply the built AIMonitoring CLI DLL path.");
var cli = Path.GetFullPath(args[0]);
var root = Path.Combine(Path.GetTempPath(), "aimonitoring-wire-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var codex = Path.Combine(root, "codex");
    var claude = Path.Combine(root, "claude");
    Directory.CreateDirectory(Path.Combine(codex, "sessions"));
    Directory.CreateDirectory(Path.Combine(claude, "projects", "fixture"));
    var at = DateTimeOffset.UtcNow;
    File.WriteAllLines(Path.Combine(codex, "sessions", "fixture.jsonl"), [
        """{"type":"session_meta","payload":{"id":"c","cwd":"fixture"}}""",
        """{"type":"turn_context","payload":{"model":"fixture"}}""",
        JsonSerializer.Serialize(new { type = "event_msg", timestamp = at,
            payload = new { type = "token_count", info = new { last_token_usage = new { input_tokens = 10, output_tokens = 2 } } } })
    ]);
    File.WriteAllLines(Path.Combine(claude, "projects", "fixture", "a.jsonl"), [
        JsonSerializer.Serialize(new { type = "assistant", sessionId = "a", timestamp = at, cwd = "fixture",
            message = new { id = "m", model = "fixture", stop_reason = "end_turn", usage = new
            { input_tokens = 1, output_tokens = 2, cache_creation_input_tokens = 3, cache_read_input_tokens = 4 } } })
    ]);
    var start = new ProcessStartInfo("dotnet")
    {
        RedirectStandardOutput = true, RedirectStandardError = true,
        UseShellExecute = false, CreateNoWindow = true
    };
    foreach (var arg in new[] { cli, "watch-agents-jsonl", codex, claude, Path.Combine(root, "usage.db") })
        start.ArgumentList.Add(arg);
    using var child = Process.Start(start) ?? throw new InvalidOperationException("CLI launch failed.");
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var errors = child.StandardError.ReadToEndAsync(deadline.Token);
    try
    {
        while (true)
        {
            var line = await child.StandardOutput.ReadLineAsync(deadline.Token)
                ?? throw new InvalidOperationException("CLI exited before a complete frame.");
            using var doc = JsonDocument.Parse(line);
            var frame = doc.RootElement;
            if (frame.GetProperty("protocolVersion").GetInt32() != 1 ||
                !frame.GetProperty("generatedAt").TryGetDateTimeOffset(out _))
                throw new InvalidOperationException("Unexpected frame version.");
            var sources = frame.GetProperty("sources").EnumerateArray().ToArray();
            if (sources.Length != 4) throw new InvalidOperationException("Unexpected source count.");
            if (sources.Any(s => s.GetProperty("error").ValueKind != JsonValueKind.Null))
                throw new InvalidOperationException("Sidecar source error.");
            if (sources.Any(s => s.GetProperty("lastSuccess").ValueKind == JsonValueKind.Null)) continue;
            foreach (var provider in new[] { "codex", "claude" })
            {
                var subset = sources.Where(s => s.GetProperty("key").GetProperty("provider").GetString() == provider).ToArray();
                if (subset.Length != 2 || subset.Any(s => s.GetProperty("key").GetProperty("domain").GetString() != "Agent"))
                    throw new InvalidOperationException("Provider identity mismatch.");
                var observations = subset.Select(s => s.GetProperty("lastSuccess")).ToArray();
                if (observations.Any(s => s.GetProperty("$kind").GetString() != "agent"))
                    throw new InvalidOperationException("Unexpected observation type.");
                var consumption = observations.Single(o => o.GetProperty("recordedConsumption").ValueKind != JsonValueKind.Null)
                    .GetProperty("recordedConsumption");
                if (consumption.GetProperty("eventCount").GetInt64() != 1 ||
                    consumption.GetProperty("inputTokens").GetInt64() != (provider == "codex" ? 10 : 8))
                    throw new InvalidOperationException("Sidecar totals mismatch.");
                var sessions = observations.Single(o => o.GetProperty("sessions").GetArrayLength() == 1).GetProperty("sessions");
                if (sessions[0].GetProperty("sessionId").GetString() != (provider == "codex" ? "c" : "a"))
                    throw new InvalidOperationException("Sidecar session mismatch.");
            }
            Console.WriteLine("NET8_SIDECAR_CONSUMER_OK");
            break;
        }
    }
    finally
    {
        if (!child.HasExited) child.Kill(entireProcessTree: true);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await child.WaitForExitAsync(stop.Token);
    }
    if (!string.IsNullOrWhiteSpace(await errors)) throw new InvalidOperationException("Unexpected sidecar stderr.");
}
finally { Directory.Delete(root, true); }
