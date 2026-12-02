using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Globalization;

if (args.Length != 2 || !File.Exists(args[0]) || !File.Exists(args[1]))
{
    Console.Error.WriteLine("Usage: AIMonitoring.Service.Probe <built service dll> <built native quota probe apphost>");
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
    var fixtureAccount = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("codex-account:fixture")));
    var quotaHome = Path.Combine(dir, "quota-home");
    Directory.CreateDirectory(quotaHome);
    File.WriteAllText(Path.Combine(quotaHome, "mode"), "success");
    var quotaExe = Path.GetFullPath(args[1]);
    // Only the existing synthetic quota probe apphost is accepted here.
    var quotaAppHost = OperatingSystem.IsWindows() ? "AIMonitoring.Quota.Probe.exe" : "AIMonitoring.Quota.Probe";
    Require(Path.GetFileName(quotaExe) == quotaAppHost, "Expected synthetic quota probe apphost.");
    var project = Path.Combine(dir, "claude", "projects", "fixture");
    Directory.CreateDirectory(project);
    File.WriteAllText(Path.Combine(project, "session.jsonl"), JsonSerializer.Serialize(new
    {
        type = "assistant", sessionId = "private-fixture-session", timestamp = now.AddDays(-1),
        message = new { id = "fixture-message", model = "fixture-model",
            usage = new { input_tokens = 30, output_tokens = 3 } }
    }) + Environment.NewLine);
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
        claudeStatuslinePath = capture, timeZoneId = "UTC",
        codexAccounts = new { accounts = new[] { new { accountKey = fixtureAccount,
            executable = quotaExe, codexHome = quotaHome, intervalSeconds = 300 } } },
        quotaHistoryPath = Path.Combine(dir, "quota.db")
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
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
    using var client = new HttpClient(new SocketsHttpHandler { MaxResponseDrainSize = 0, UseProxy = false })
    { Timeout = TimeSpan.FromSeconds(15) };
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

    async Task<string> WaitForFrame()
    {
        while (true)
        {
        ct.ThrowIfCancellationRequested();
        Require(child is not null && !child.HasExited, "Service exited during startup.");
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
                    && quotas.GetArrayLength() == 2
                    && quotas.EnumerateArray().Any(q => q.GetProperty("provider").GetString() == "claude" &&
                        q.GetProperty("windows").GetArrayLength() == 2)
                    && quotas.EnumerateArray().Any(q => q.GetProperty("provider").GetString() == "codex" &&
                        q.GetProperty("accountVerified").GetBoolean())
                    && agents.EnumerateArray().Any(a => a.GetProperty("provider").GetString() == "claude" &&
                        a.GetProperty("recordedLifetime").GetProperty("eventCount").GetInt64() == 1))
                    return candidate;
            }
        }
        catch (HttpRequestException) { }
        await Task.Delay(250, ct);
        }
    }

    var frame = await WaitForFrame();
    Require(!frame.Contains(token, StringComparison.Ordinal) && !frame.Contains(dir, StringComparison.Ordinal)
        && !frame.Contains("private-fixture-subject", StringComparison.Ordinal), "Private fields leaked.");
    using (var doc = JsonDocument.Parse(frame))
    {
        Require(doc.RootElement.GetProperty("protocolVersion").GetInt32() == 1, "Protocol mismatch.");
        Require(!doc.RootElement.GetProperty("quotas").EnumerateArray().Single(q =>
            q.GetProperty("provider").GetString() == "claude").GetProperty("accountVerified").GetBoolean(),
            "Passive quota became verified.");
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
        Require(days.GetArrayLength() == 2 && days.EnumerateArray().Sum(d =>
            d.GetProperty("period").GetProperty("totalTokens").GetInt64()) == (provider == "claude" ? 33 : 0),
            "Historical token totals failed.");
    }
    var quotaPath = $"quotas/history?sourceId={fixtureAccount}&from={from}&to={now.UtcDateTime.Date.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}&pageSize=1";
    await CheckStatus(HttpStatusCode.Unauthorized, quotaPath);
    await CheckStatus(HttpStatusCode.NoContent, quotaPath, requestOrigin: origin, method: HttpMethod.Options);
    await CheckStatus(HttpStatusCode.NotFound, quotaPath.Replace(fixtureAccount, new string('F', 64), StringComparison.Ordinal), token);
    using (var response = await Send(quotaPath, token, origin))
    {
        Require(response.IsSuccessStatusCode, "Quota history HTTP failed.");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Require(doc.RootElement.GetProperty("samples").GetArrayLength() == 1 &&
            doc.RootElement.GetProperty("samples")[0].GetProperty("windows")[0].GetProperty("remainingPercent").GetDouble() == 58,
            "Incorrect quota history projection.");
        Require(doc.RootElement.GetProperty("nextAfter").ValueKind == JsonValueKind.Null, "Unexpected initial quota page.");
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
    // Sixteen held response streams must not block cached reads or admit a seventeenth.
    // Disposal closes their connections, rather than consuming an unbounded response body.
    var held = new List<HttpResponseMessage>();
    try
    {
        for (var i = 0; i < 16; i++)
        {
            // Previous streaming response disposal can take a moment to release its server slot.
            while (true)
            {
                var response = await Send("stream", token, origin, completion: HttpCompletionOption.ResponseHeadersRead);
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    response.Dispose();
                    await Task.Delay(100, ct);
                    continue;
                }
                held.Add(response);
                Require(response.IsSuccessStatusCode, "SSE admission failed.");
                break;
            }
        }
        using var excess = await Send("stream", token, origin, completion: HttpCompletionOption.ResponseHeadersRead);
        Require(excess.StatusCode == HttpStatusCode.TooManyRequests, "SSE capacity was not enforced.");
        await CheckStatus(HttpStatusCode.OK, "snapshot", token);
        await CheckStatus(HttpStatusCode.OK, historyPath, token);
    }
    finally { foreach (var response in held) response.Dispose(); }
    while (true)
    {
        using var recovered = await Send("stream", token, origin, completion: HttpCompletionOption.ResponseHeadersRead);
        if (recovered.IsSuccessStatusCode) break;
        Require(recovered.StatusCode == HttpStatusCode.TooManyRequests, "SSE capacity did not recover.");
        await Task.Delay(100, ct);
    }
    using (var live = await Send("stream", token, origin, completion: HttpCompletionOption.ResponseHeadersRead))
    {
        Require(live.IsSuccessStatusCode, "Shutdown stream failed to open.");
        child.StandardInput.Close();
        await child.WaitForExitAsync(ct);
        Require(child.ExitCode == 0, "Supervised service did not exit cleanly.");
    }
    Require(!(await stdout).Contains(token, StringComparison.Ordinal) && !(await stderr).Contains(token, StringComparison.Ordinal),
        "API token appeared in logs.");
    child.Dispose();
    child = Process.Start(start) ?? throw new InvalidOperationException("Service restart failed.");
    stdout = child.StandardOutput.ReadToEndAsync();
    stderr = child.StandardError.ReadToEndAsync();
    var restarted = await WaitForFrame();
    using (var doc = JsonDocument.Parse(restarted))
    {
        var usage = doc.RootElement.GetProperty("agents").EnumerateArray().Single(a => a.GetProperty("provider").GetString() == "claude")
            .GetProperty("recordedLifetime");
        Require(usage.GetProperty("eventCount").GetInt64() == 1 &&
            usage.GetProperty("inputTokens").GetInt64() == 30 && usage.GetProperty("outputTokens").GetInt64() == 3,
            "Restart duplicated or lost consumption.");
    }
    string nextAfter;
    using (var response = await Send(quotaPath, token))
    {
        Require(response.IsSuccessStatusCode, "Quota history restart failed.");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Require(doc.RootElement.GetProperty("samples").GetArrayLength() == 1, "Invalid restart quota page.");
        nextAfter = doc.RootElement.GetProperty("nextAfter").GetString() ??
            throw new InvalidOperationException("Prior quota observation was not retained.");
    }
    using (var response = await Send(quotaPath + "&after=" + Uri.EscapeDataString(nextAfter), token))
    {
        Require(response.IsSuccessStatusCode, "Quota cursor roundtrip failed.");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Require(doc.RootElement.GetProperty("samples").GetArrayLength() == 1 &&
            doc.RootElement.GetProperty("nextAfter").ValueKind == JsonValueKind.Null, "Quota pagination failed after restart.");
    }
    child.StandardInput.Close();
    await child.WaitForExitAsync(ct);
    Require(child.ExitCode == 0, "Restarted service failed to exit.");
    Require(!(await stdout).Contains(token, StringComparison.Ordinal) && !(await stderr).Contains(token, StringComparison.Ordinal),
        "API token appeared in restart logs.");
    Console.WriteLine("SERVICE_PROBE_OK: authenticated history, account isolation, SSE cap (16/17), capacity recovery, supervised exit and persisted usage/quota restart paging.");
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
