using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AIMonitoring.Processes;

namespace AIMonitoring.Subscriptions.Qoder;

/// <summary>Bounded, single-query native daemon protocol. Never sends tasks or auth triggers.</summary>
internal sealed class QoderDaemonTransport : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Microsoft.Win32.SafeHandles.SafeFileHandle? _job;
    private readonly Task _stderr;
    private readonly CancellationTokenSource _drain = new();
    private readonly char[] _buffer = new char[8192];
    private int _position, _length;
    private const int MaxLine = 1024 * 1024;

    public QoderDaemonTransport(string executable, string edition = "global")
    {
        if (!QoderCliDiscovery.IsNativePath(executable, edition) || !File.Exists(executable))
            throw new QoderCliNotInstalledException();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        start.ArgumentList.Add("--sdk");
        start.Environment["QODER_AGENT_SDK_DAEMON"] = "1";
        // Only the CLI login already established by the user is accepted.
        foreach (var name in new[] { "QODER_PERSONAL_ACCESS_TOKEN", "QODERCN_PERSONAL_ACCESS_TOKEN",
            "QODER_SERVICE_ACCOUNT_KEY", "QODERCN_SERVICE_ACCOUNT_KEY", "QODER_SDK_AUTH_PAYLOAD_FILE",
            "QODER_CLI_HOME", "QODERCN_CLI_HOME", "QODER_CONFIG_DIR", "QODERCN_CONFIG_DIR",
            "QODER_CONFIG_DIR_NAME", "QODERCN_CONFIG_DIR_NAME" })
            start.Environment.Remove(name);
        _process = Process.Start(start) ?? throw new QoderCliQueryException();
        _job = QuotaProcessJob.TryAttach(_process);
        _stderr = _process.StandardError.BaseStream.CopyToAsync(Stream.Null, _drain.Token);
    }

    private async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        var line = new StringBuilder();
        while (true)
        {
            if (_position == _length)
            {
                _length = await _process.StandardOutput.ReadAsync(_buffer.AsMemory(), ct).ConfigureAwait(false);
                _position = 0;
                if (_length == 0) return null; // incomplete terminal frame
            }
            var newline = Array.IndexOf(_buffer, '\n', _position, _length - _position);
            var end = newline >= 0 ? newline : _length;
            if (line.Length + end - _position > MaxLine) throw new QoderCliQueryException();
            line.Append(_buffer, _position, end - _position);
            _position = end;
            if (newline >= 0)
            {
                _position++;
                return line.ToString();
            }
        }
    }

    public async Task<JsonElement> RequestAsync(string method, Dictionary<string, object>? parameters, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N");
        var request = parameters ?? new();
        request["type"] = "daemon." + method;
        var frame = JsonSerializer.Serialize(new { type = "control_request", request_id = id, request });
        await _process.StandardInput.WriteLineAsync(frame.AsMemory(), ct).ConfigureAwait(false);
        await _process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
        for (var n = 0; n < 128; n++)
        {
            var line = await ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null) throw new QoderCliQueryException();
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new QoderCliQueryException();
            if (!root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) continue;
            if (type.GetString() == "protocol_error") throw new QoderCliProtocolException();
            if (type.GetString() != "control_response" || !root.TryGetProperty("response", out var response) ||
                response.ValueKind != JsonValueKind.Object ||
                !response.TryGetProperty("request_id", out var requestId) || requestId.ValueKind != JsonValueKind.String ||
                requestId.GetString() != id) continue;
            if (!response.TryGetProperty("subtype", out var subtype) || subtype.ValueKind != JsonValueKind.String)
                throw new QoderCliQueryException();
            if (subtype.GetString() != "success")
            {
                var code = response.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String
                    ? c.GetString()?.ToUpperInvariant() : null;
                throw code switch
                {
                    "AUTH_REQUIRED" or "AUTH_NOT_LOGGED_IN" => new QoderCliAuthRequiredException(),
                    "AUTH_EXPIRED" or "TOKEN_EXPIRED" => new QoderCliAuthExpiredException(),
                    "INVALID_REQUEST" or "UNSUPPORTED_PROTOCOL" or "METHOD_NOT_FOUND" => new QoderCliProtocolException(),
                    _ => new QoderCliQueryException()
                };
            }
            return response.TryGetProperty("response", out var result) && result.ValueKind == JsonValueKind.Object
                ? result.Clone() : JsonSerializer.SerializeToElement(new { });
        }
        throw new QoderCliQueryException();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await RequestAsync("shutdown", null, shutdown.Token).ConfigureAwait(false); }
                catch (Exception) { }
            }
        }
        finally
        {
            try { _process.StandardInput.Close(); } catch (Exception) { }
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); } catch (Exception) { }
            }
            _job?.Dispose();
            _drain.Cancel();
            try { await _stderr.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch (Exception) { }
            _drain.Dispose();
            _process.Dispose();
        }
    }
}
