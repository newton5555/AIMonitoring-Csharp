using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AIMonitoring.Subscriptions.Codex;

namespace AIMonitoring.Quota.Probe;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is ["--read-local", var provider])
            return await LocalQuotaCheck.RunAsync(provider);
        if (args is ["--cli-recovery"]) return await CliRecovery.RunAsync();
        if (args is ["--sdk"] or ["--version"] or ["usage", "--json"])
            return await CliRecovery.ChildAsync(args);
        if (args is ["--soak", var seconds] && int.TryParse(seconds, out var duration) && duration is >= 10 and <= 86400)
            return await QuotaSoak.RunAsync(duration);
        if (args is ["job-descendant"])
        {
            await Task.Delay(TimeSpan.FromSeconds(25));
            return 0;
        }

        if (args is ["-c", "features.plugins=false", "-c", "features.remote_plugin=false",
            "-c", "features.apps=false", "app-server", "--listen", "stdio://"])
            return await RunChildAsync();
        if (args.Length != 0) return 2;

        var executable = Path.Combine(AppContext.BaseDirectory,
            "AIMonitoring.Quota.Probe" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        if (!File.Exists(executable)) throw new InvalidOperationException("Native apphost missing.");
        var root = Path.Combine(Path.GetTempPath(), "aimonitoring-quota-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string? account = null;
            for (var i = 0; i < 3; i++)
            {
                var home = Setup(root, "success-" + i, "success");
                var sw = Stopwatch.StartNew();
                var reading = await new CodexAppServerQuotaClient(executable, home, TimeSpan.FromSeconds(10)).ReadAsync();
                Require(reading.AccountKey is not null, "Account missing.");
                account ??= reading.AccountKey;
                Require(reading.AccountKey == account, "Unexpected account identity.");
                Require(reading.Observation.Quotas.Length == 1 &&
                    reading.Observation.Quotas[0].UsedPercent == 42, "Incorrect quota.");
                AssertExited(home);
                Console.WriteLine(JsonSerializer.Serialize(new { scenario = "success", elapsedMs = sw.Elapsed.TotalMilliseconds }));
            }
            await VerifyFailure<CodexQuotaRpcException>(root, executable, "rpc-error");
            await VerifyFailure<CodexQuotaProtocolException>(root, executable, "malformed");
            await VerifyFailure<CodexQuotaProtocolException>(root, executable, "oversized");
            await VerifyFailure<CodexQuotaProtocolException>(root, executable, "eof");
            var recovery = Setup(root, "recovery", "crash");
            var client = new CodexAppServerQuotaClient(executable, recovery);
            try { await client.ReadAsync(); throw new InvalidOperationException("Expected premature EOF."); }
            catch (CodexQuotaProtocolException) { }
            AssertExited(recovery);
            File.WriteAllText(Path.Combine(recovery, "mode"), "unsupported-usage");
            Require((await client.ReadAsync()).Observation.Quotas.Single().UsedPercent == 42, "Recovery failed.");
            AssertExited(recovery);
            Console.WriteLine("Codex nonzero exit: recovered");
            if (OperatingSystem.IsWindows())
                await VerifyFailure<TimeoutException>(root, executable, "parent-first", TimeSpan.FromSeconds(3));
            await VerifyFailure<TimeoutException>(root, executable, "timeout", TimeSpan.FromSeconds(3));
            var cancelledHome = Setup(root, "cancel", "timeout");
            using var cancel = new CancellationTokenSource();
            var task = new CodexAppServerQuotaClient(executable, cancelledHome, TimeSpan.FromSeconds(15))
                .ReadAsync(cancel.Token).AsTask();
            try
            {
                using var readyDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                while (!File.Exists(Path.Combine(cancelledHome, "ready")))
                    await Task.Delay(20, readyDeadline.Token);
            }
            finally { cancel.Cancel(); }
            try { await task; throw new InvalidOperationException("Expected caller cancellation."); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            AssertExited(cancelledHome);
            Console.WriteLine("caller cancellation: child exited");
            Console.WriteLine("P4_QUOTA_PROBE_OK");
            return 0;
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string Setup(string root, string name, string mode)
    {
        var home = Path.Combine(root, name);
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, "mode"), mode);
        return home;
    }

    private static async Task VerifyFailure<T>(string root, string exe, string mode, TimeSpan? timeout = null)
        where T : Exception
    {
        var home = Setup(root, mode, mode);
        var sw = Stopwatch.StartNew();
        try
        {
            await new CodexAppServerQuotaClient(exe, home, timeout ?? TimeSpan.FromSeconds(10)).ReadAsync();
            throw new InvalidOperationException("Expected failure: " + mode);
        }
        catch (T) { }
        AssertExited(home);
        if (mode == "parent-first")
        {
            var descendant = Path.Combine(home, "descendant-pid");
            Require(File.Exists(descendant), "Probe did not start a descendant.");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var pid = int.Parse(File.ReadAllText(descendant), CultureInfo.InvariantCulture);
            try
            {
                using var child = Process.GetProcessById(pid);
                await child.WaitForExitAsync(deadline.Token);
            }
            catch (ArgumentException) { }
        }
        Console.WriteLine(JsonSerializer.Serialize(new { scenario = mode, elapsedMs = sw.Elapsed.TotalMilliseconds }));
    }

    private static void AssertExited(string home)
    {
        var pid = int.Parse(File.ReadAllText(Path.Combine(home, "pid")), CultureInfo.InvariantCulture);
        try
        {
            using var process = Process.GetProcessById(pid);
            Require(process.HasExited, "Probe child remained alive.");
        }
        catch (ArgumentException) { }
    }

    private static async Task<int> RunChildAsync()
    {
        var home = Environment.GetEnvironmentVariable("CODEX_HOME") ?? throw new InvalidOperationException();
        File.WriteAllText(Path.Combine(home, "pid"), Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        var mode = File.ReadAllText(Path.Combine(home, "mode"));
        await ExpectMethod("initialize", 1);
        Console.WriteLine("""{"id":1,"result":{}}""");
        await ExpectMethod("initialized", null);
        await ExpectMethod("account/rateLimits/read", 2);
        File.WriteAllText(Path.Combine(home, "ready"), "");
        if (mode == "parent-first")
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add("job-descendant");
            using var child = Process.Start(start) ?? throw new InvalidOperationException("Descendant did not start.");
            File.WriteAllText(Path.Combine(home, "descendant-pid"), child.Id.ToString(CultureInfo.InvariantCulture));
            return 0;
        }
        if (mode == "eof") return 0;
        if (mode == "crash") return 17;
        if (mode == "timeout") await Task.Delay(Timeout.InfiniteTimeSpan);
        else if (mode == "rpc-error") Console.WriteLine("""{"id":2,"error":{"code":-32000,"message":"synthetic"}}""");
        else if (mode == "malformed") Console.WriteLine("{invalid");
        else if (mode == "oversized") Console.WriteLine(new string('x', 1024 * 1024 + 1));
        else
        {
            // More than typical pipe capacity: stderr must be drained concurrently.
            for (var i = 0; i < 128; i++) Console.Error.WriteLine(new string('x', 4096));
            Console.WriteLine("""{"method":"account/rateLimits/updated","params":{}}""");
            Console.WriteLine("""{"id":99,"result":{}}""");
            Console.WriteLine("""{"id":2,"result":{"accountId":"fixture","rateLimits":{"primary":{"usedPercent":42,"windowDurationMins":300}}}}""");
            if (mode == "unsupported-usage")
            {
                await ExpectMethod("account/usage/read", 3);
                Console.WriteLine("""{"id":3,"error":{"code":-32601,"message":"unsupported"}}""");
            }
        }
        Console.Out.Flush();
        await Task.Delay(Timeout.InfiniteTimeSpan);
        return 0;
    }

    private static async Task ExpectMethod(string expected, int? id)
    {
        using var doc = JsonDocument.Parse(await Console.In.ReadLineAsync() ?? throw new EndOfStreamException());
        var root = doc.RootElement;
        Require(root.GetProperty("method").GetString() == expected, "Unexpected RPC.");
        Require(id is null ? !root.TryGetProperty("id", out _) : root.GetProperty("id").GetInt32() == id,
            "Unexpected request ID.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
