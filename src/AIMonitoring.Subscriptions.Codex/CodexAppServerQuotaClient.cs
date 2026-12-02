using AIMonitoring.Processes;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AIMonitoring.Subscriptions.Codex;

public sealed class CodexQuotaRpcException() : InvalidOperationException("Codex quota RPC failed.");
public sealed class CodexQuotaCleanupException() : InvalidOperationException("Codex quota child cleanup failed.");
public sealed class CodexQuotaProtocolException() : InvalidOperationException("Invalid Codex app-server response.");

/// <summary>One explicitly authorized local app-server session per read. Invokes only initialize,
/// initialized, account/rateLimits/read and optional account/usage/read. No login, token extraction, thread start or reset redemption.
/// Caller chooses a trusted native executable and Codex home. No raw responses or stderr are logged.</summary>
public sealed class CodexAppServerQuotaClient : ICodexQuotaClient
{
    private readonly string _exe;
    private readonly string _home;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _clock;

    public CodexAppServerQuotaClient(string executable, string codexHome, TimeSpan? timeout = null,
        TimeProvider? clock = null)
    {
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable))
            throw new ArgumentException("Use an existing absolute Codex executable path.", nameof(executable));
        if (OperatingSystem.IsWindows() && !string.Equals(Path.GetExtension(executable), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Windows requires a native Codex exe, not a command wrapper.", nameof(executable));
        _exe = executable;
        _home = Path.GetFullPath(codexHome);
        if (!Directory.Exists(_home)) throw new DirectoryNotFoundException("Codex home does not exist.");
        _timeout = timeout ?? TimeSpan.FromSeconds(20);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _clock = clock ?? TimeProvider.System;
    }

    public async ValueTask<CodexQuotaReading> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = new CancellationTokenSource(_timeout);
        using var combined = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        var ct = combined.Token;
        var start = new ProcessStartInfo(_exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var feature in new[] { "plugins", "remote_plugin", "apps" })
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add($"features.{feature}=false");
        }
        start.ArgumentList.Add("app-server");
        start.ArgumentList.Add("--listen");
        start.ArgumentList.Add("stdio://");
        start.Environment["CODEX_HOME"] = _home;
        using var process = Process.Start(start) ?? throw new CodexQuotaProtocolException();
        using var job = QuotaProcessJob.TryAttach(process);
        using var drainStop = new CancellationTokenSource();
        var drain = DrainAsync(process.StandardError, drainStop.Token);
        try
        {
            var reader = new BoundedRpcReader(process.StandardOutput);
            await SendAsync(process.StandardInput, new { id = 1, method = "initialize",
                @params = new { clientInfo = new { name = "aimonitoring", title = "AI Monitoring", version = "0.1.0" } } }, ct);
            _ = await reader.ReadResultAsync(1, ct);
            await SendAsync(process.StandardInput, new { method = "initialized" }, ct);
            await SendAsync(process.StandardInput, new { id = 2, method = "account/rateLimits/read" }, ct);
            var result = await reader.ReadResultAsync(2, ct);
            var reading = CodexQuotaParser.Parse(result, _clock.GetUtcNow());
            // Optional read-only endpoint on newer desktop builds. Older builds, delayed data
            // or errors must never break the independent quota sample.
            if (reading.AccountKey is not null)
            {
                using var usageDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                usageDeadline.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await SendAsync(process.StandardInput, new { id = 3, method = "account/usage/read" }, usageDeadline.Token);
                    var usage = await reader.ReadResultAsync(3, usageDeadline.Token);
                    var days = CodexAccountUsageParser.Parse(usage);
                    reading = reading with { Observation = reading.Observation with { AccountTokenDays = days } };
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
                catch (Exception error) when (error is CodexQuotaRpcException or CodexQuotaProtocolException or
                    JsonException or InvalidDataException or OverflowException or IOException) { }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return reading;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Codex quota read timed out.");
        }
        catch (JsonException)
        {
            throw new CodexQuotaProtocolException();
        }
        finally
        {
            // This child belongs only to this request; do not kill any existing
            // user-owned Codex app or CLI process.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync(cleanup.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or
                InvalidOperationException or OperationCanceledException or AggregateException)
            {
                throw new CodexQuotaCleanupException();
            }
            finally
            {
                drainStop.Cancel();
                try { await drain.WaitAsync(cleanup.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (drainStop.IsCancellationRequested) { }
                catch (IOException) { }
            }
        }
    }

    private static async Task SendAsync(StreamWriter writer, object message, CancellationToken ct)
    {
        var line = JsonSerializer.Serialize(message);
        await writer.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
        await writer.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task DrainAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[4096];
        while (await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false) != 0) { }
    }

    private sealed class BoundedRpcReader(StreamReader reader)
    {
        private readonly char[] _buffer = new char[4096];
        private int _index, _count;
        public async Task<JsonElement> ReadResultAsync(int id, CancellationToken ct)
        {
            for (var messages = 0; messages < 4096; messages++)
            {
                var line = await ReadLineAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new CodexQuotaProtocolException();
                // Ignore notifications; never respond to unsolicited server requests.
                if (root.TryGetProperty("method", out _)) continue;
                if (!root.TryGetProperty("id", out var reply) || reply.ValueKind != JsonValueKind.Number ||
                    !reply.TryGetInt32(out var n) || n != id) continue;
                if (root.TryGetProperty("error", out _)) throw new CodexQuotaRpcException();
                if (!root.TryGetProperty("result", out var result)) throw new CodexQuotaProtocolException();
                return result.Clone();
            }
            throw new CodexQuotaProtocolException();
        }

        private async Task<string> ReadLineAsync(CancellationToken ct)
        {
            const int limit = 1024 * 1024;
            var line = new StringBuilder();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (_index == _count)
                {
                    _count = await reader.ReadAsync(_buffer.AsMemory(), ct).ConfigureAwait(false);
                    _index = 0;
                    if (_count == 0) throw new CodexQuotaProtocolException();
                }
                var lf = Array.IndexOf(_buffer, '\n', _index, _count - _index);
                var end = lf < 0 ? _count : lf;
                if (line.Length + end - _index > limit) throw new CodexQuotaProtocolException();
                line.Append(_buffer, _index, end - _index);
                _index = lf < 0 ? _count : lf + 1;
                if (lf >= 0) return line.ToString();
            }
        }
    }
}
