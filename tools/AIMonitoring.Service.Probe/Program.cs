using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

if (args.Length != 1 || !File.Exists(args[0]))
{
    Console.Error.WriteLine("Usage: AIMonitoring.Service.Probe <built service dll>");
    return 2;
}
var dir = Path.Combine(Path.GetTempPath(), "aimonitoring-service-probe-" + Guid.NewGuid().ToString("N"));
var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
const string origin = "http://127.0.0.1:5173";
const string root = "http://127.0.0.1:18765/api/v1/";
Process? child = null;
try
{
    // Fixed-port service; do not interfere with an already-running user's service.
    foreach (var port in new[] { 18765, 18766, 18767 })
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
    }
    Directory.CreateDirectory(Path.Combine(dir, "codex", "sessions"));
    Directory.CreateDirectory(Path.Combine(dir, "claude", "projects"));
    var capture = Path.Combine(dir, "capture.json");
    var config = Path.Combine(dir, "monitoring.local.json");
    var now = DateTimeOffset.UtcNow;
    File.WriteAllText(capture, JsonSerializer.Serialize(new
    {
        version = 1, captured_at = now,
        rate_limits = new
        {
            five_hour = new { used_percentage = 30, resets_at = now.AddHours(2).ToUnixTimeSeconds() },
            seven_day = new { used_percentage = 70, resets_at = now.AddDays(3).ToUnixTimeSeconds() }
        }
    }));
    File.WriteAllText(config, JsonSerializer.Serialize(new
    {
        agents = new { databasePath = Path.Combine(dir, "usage.db"), codexHome = Path.Combine(dir, "codex"),
            claudeHome = Path.Combine(dir, "claude"), subject = "private-fixture-subject" },
        claudeStatuslinePath = capture, timeZoneId = "UTC"
    }));
    var start = new ProcessStartInfo("dotnet")
    {
        UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        CreateNoWindow = true
    };
    start.ArgumentList.Add(Path.GetFullPath(args[0]));
    start.ArgumentList.Add(config);
    start.ArgumentList.Add("--stop-on-stdin-close");
    start.Environment["AIMONITORING_API_TOKEN"] = token;
    start.Environment["AIMONITORING_BROWSER_ORIGINS"] = origin;
    start.Environment["Kestrel__Endpoints__Unexpected__Url"] = "http://127.0.0.1:18766";
    start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:18767";
    child = Process.Start(start) ?? throw new InvalidOperationException("Service did not start.");
    var stdout = child.StandardOutput.ReadToEndAsync();
    var stderr = child.StandardError.ReadToEndAsync();
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(75));
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    var ct = deadline.Token;

    async Task<HttpResponseMessage> Send(string path, string? secret = null, string? requestOrigin = null,
        string? host = null, HttpMethod? method = null, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, root + path);
        if (secret is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        if (requestOrigin is not null) request.Headers.Add("Origin", requestOrigin);
        if (host is not null) request.Headers.Host = host;
        if (method == HttpMethod.Options)
        {
            request.Headers.Add("Access-Control-Request-Method", "GET");
            request.Headers.Add("Access-Control-Request-Headers", "authorization");
        }
        return await client.SendAsync(request, completion, ct);
    }
    async Task CheckStatus(HttpStatusCode expected, string path, string? secret = null, string? requestOrigin = null,
        string? host = null, HttpMethod? method = null)
    {
        using var response = await Send(path, secret, requestOrigin, host, method);
        Require(response.StatusCode == expected, "Unexpected HTTP status.");
    }

    string? frame = null;
    while (frame is null)
    {
        ct.ThrowIfCancellationRequested();
        Require(!child.HasExited, "Service exited during startup.");
        try
        {
            using var response = await Send("snapshot", token);
            if (response.IsSuccessStatusCode)
            {
                var candidate = await response.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(candidate);
                var agents = doc.RootElement.GetProperty("agents");
                var quotas = doc.RootElement.GetProperty("quotas");
                if (agents.GetArrayLength() == 2 && agents.EnumerateArray().All(a => a.GetProperty("statistics").ValueKind == JsonValueKind.Object)
                    && quotas.GetArrayLength() == 1 && quotas[0].GetProperty("windows").GetArrayLength() == 2)
                    frame = candidate;
            }
        }
        catch (HttpRequestException) { }
        if (frame is null) await Task.Delay(250, ct);
    }
    Require(!frame.Contains(token, StringComparison.Ordinal) && !frame.Contains(dir, StringComparison.Ordinal)
        && !frame.Contains("private-fixture-subject", StringComparison.Ordinal), "Private fields leaked.");
    using (var doc = JsonDocument.Parse(frame))
    {
        Require(doc.RootElement.GetProperty("protocolVersion").GetInt32() == 1, "Protocol mismatch.");
        Require(!doc.RootElement.GetProperty("quotas")[0].GetProperty("accountVerified").GetBoolean(), "Passive quota became verified.");
    }
    await CheckStatus(HttpStatusCode.Unauthorized, "snapshot");
    await CheckStatus(HttpStatusCode.Unauthorized, "snapshot", "wrong");
    await CheckStatus(HttpStatusCode.Unauthorized, "stream");
    await CheckStatus(HttpStatusCode.Forbidden, "snapshot", token, "https://untrusted.example");
    await CheckStatus(HttpStatusCode.Forbidden, "snapshot", token, "null");
    await CheckStatus(HttpStatusCode.Forbidden, "snapshot", token, host: "untrusted.example:18765");
    await CheckStatus(HttpStatusCode.MethodNotAllowed, "snapshot", token, method: HttpMethod.Post);
    await CheckStatus(HttpStatusCode.NoContent, "stream", requestOrigin: origin, method: HttpMethod.Options);
    await CheckStatus(HttpStatusCode.Unauthorized, "snapshot", requestOrigin: origin);
    using (var response = await Send("snapshot", token, origin))
    {
        Require(response.StatusCode == HttpStatusCode.OK, "Trusted origin failed.");
        Require(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values) &&
            values.Single() == origin, "Missing exact CORS response.");
    }
    var from = now.UtcDateTime.Date.AddDays(-2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    var to = now.UtcDateTime.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    var historyPath = $"consumption/codex/days?from={from}&to={to}";
    await CheckStatus(HttpStatusCode.Unauthorized, historyPath);
    await CheckStatus(HttpStatusCode.NoContent, historyPath, requestOrigin: origin, method: HttpMethod.Options);
    await CheckStatus(HttpStatusCode.BadRequest, "consumption/codex/days?from=invalid&to=2026-01-02", token);
    await CheckStatus(HttpStatusCode.BadRequest, historyPath + "&from=" + from, token);
    await CheckStatus(HttpStatusCode.BadRequest, "consumption/codex/days?from=1970-01-01&to=2026-01-01", token);
    await CheckStatus(HttpStatusCode.NotFound, $"consumption/unknown/days?from={from}&to={to}", token);
    foreach (var provider in new[] { "codex", "claude" })
    {
        using var response = await Send($"consumption/{provider}/days?from={from}&to={to}", token, origin);
        Require(response.StatusCode == HttpStatusCode.OK, "Daily history failed.");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var history = doc.RootElement.GetProperty("history");
        Require(history.GetProperty("consistentRead").GetBoolean(), "Inconsistent history read.");
        var days = history.GetProperty("days");
        Require(days.GetArrayLength() == 2 && days.EnumerateArray().All(d =>
            d.GetProperty("period").GetProperty("totalTokens").GetInt64() == 0), "Empty history buckets failed.");
    }
    foreach (var port in new[] { 18766, 18767 })
    {
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(IPAddress.Loopback, port, ct);
            throw new InvalidOperationException("Unexpected additional listener.");
        }
        catch (SocketException) { }
    }
    using (var response = await Send("stream", token, origin, completion: HttpCompletionOption.ResponseHeadersRead))
    {
        Require(response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "text/event-stream",
            "SSE response failed.");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        var snapshots = 0;
        while (snapshots < 2)
        {
            var line = await reader.ReadLineAsync(ct) ?? throw new IOException("Stream ended.");
            if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;
            using var doc = JsonDocument.Parse(line[6..]);
            Require(doc.RootElement.GetProperty("protocolVersion").GetInt32() == 1, "Bad SSE data.");
            snapshots++;
        }
    }
    await CheckStatus(HttpStatusCode.OK, "snapshot", token);
    using (var live = await Send("stream", token, origin, completion: HttpCompletionOption.ResponseHeadersRead))
    {
        Require(live.IsSuccessStatusCode, "Shutdown stream failed to open.");
        child.StandardInput.Close();
        await child.WaitForExitAsync(ct);
        Require(child.ExitCode == 0, "Supervised service did not exit cleanly.");
    }
    Console.WriteLine("SERVICE_PROBE_OK: fixture agents, passive quota, HTTP authentication, exact origins, preflight, listener isolation, daily history validation, two SSE frames, reconnect and supervised shutdown.");
    Require(!(await stdout).Contains(token, StringComparison.Ordinal) && !(await stderr).Contains(token, StringComparison.Ordinal),
        "API token appeared in logs.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine("Service probe failed: " + error.GetType().Name + " (" +
        (error is InvalidOperationException ? error.Message : "see local diagnostic context") + ")");
    return 2;
}
finally
{
    if (child is not null)
    {
        if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); }
        child.Dispose();
    }
    if (Directory.Exists(dir)) Directory.Delete(dir, true);
}
static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
