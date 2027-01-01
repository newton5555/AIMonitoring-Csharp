using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Subscriptions.Antigravity;
using AIMonitoring.Subscriptions.Qoder;

namespace AIMonitoring.Quota.Probe;

// Windows apphost fixtures use the real transports without invoking installed clients.
internal static class CliRecovery
{
    public static async Task<int> RunAsync()
    {
        if (!OperatingSystem.IsWindows()) return 2;
        var dir = Directory.CreateTempSubdirectory("quota-fixture-");
        try
        {
            foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory)
                .Where(f => f.EndsWith(".dll") || f.EndsWith(".deps.json") || f.EndsWith(".runtimeconfig.json")))
                File.Copy(file, Path.Combine(dir.FullName, Path.GetFileName(file)));
            var exe = Path.Combine(dir.FullName, "qodercli.exe");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "AIMonitoring.Quota.Probe.exe"), exe);
            var marker = Path.Combine(dir.FullName, "crash");
            var agy = new GeminiHeadlessQuotaSource(exe, dedicatedOnly: true);
            var qoder = new QoderCliQuotaClient(exe);
            File.WriteAllText(marker, "fixture");
            try { await agy.CollectAsync(default); throw new InvalidOperationException("AGY crash missed."); }
            catch (GeminiHeadlessQueryException) { }
            try { await qoder.ReadAsync(); throw new InvalidOperationException("Qoder EOF missed."); }
            catch (QoderCliQueryException) { }
            File.Delete(marker);
            var sample = (SubscriptionObservation)await agy.CollectAsync(default);
            if (sample.Quotas.Single().UsedPercent != 50 || (await qoder.ReadAsync()).CreditQuota?.OverallUsedPercent != 20)
                throw new InvalidOperationException("Unexpected recovery data.");
            Console.WriteLine("AGY and Qoder nonzero exit: recovered");
            return 0;
        }
        finally { dir.Delete(true); }
    }

    public static async Task<int> ChildAsync(string[] args)
    {
        var crash = File.Exists(Path.Combine(AppContext.BaseDirectory, "crash"));
        if (args is ["--version"]) { Console.WriteLine("1.6.0"); return 0; }
        if (args is ["usage", "--json"])
        {
            if (crash) return 17;
            Console.WriteLine("""
                {"status":"SUCCESS","num_turns":0,"usage":{"input_tokens":0,"output_tokens":0,"thinking_tokens":0,"cache_read_tokens":0,"total_tokens":0},"command":{"name":"usage","data":{"groups":[{"buckets":[{"id":"gemini-5h","window":"5h","remaining_fraction":0.5}]}]}}}
                """);
            return 0;
        }
        while (await Console.In.ReadLineAsync() is { } line)
        {
            using var doc = JsonDocument.Parse(line);
            var id = doc.RootElement.GetProperty("request_id").GetString();
            var method = doc.RootElement.GetProperty("request").GetProperty("type").GetString();
            if (method == "daemon.get_usage_info" && crash) return 17;
            object result = method switch
            {
                "daemon.initialize" => new { daemon_protocol_version = 2, capabilities = new[] { "multi_session_v2", "daemon_queries_v1" } },
                "daemon.get_usage_info" => new { usage = new { usageType = "credits", totalUsagePercentage = 20 } },
                "daemon.shutdown" => new { },
                _ => throw new InvalidOperationException()
            };
            Console.WriteLine(JsonSerializer.Serialize(new { type = "control_response",
                response = new { request_id = id, subtype = "success", response = result } }));
            if (method == "daemon.shutdown") return 0;
        }
        return 1;
    }
}
