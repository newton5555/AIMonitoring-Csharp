using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Win32;

namespace AIMonitoring.Tray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var instance = new Mutex(true, @"Local\STELLAR.Host.Tray", out var first);
        if (!first)
        {
            MessageBox.Show("STELLAR 已在运行。", "STELLAR");
            return;
        }
        using var context = new TrayContext();
        if (args is ["--agent-settings"])
        {
            void OpenOnce(object? sender, EventArgs e)
            {
                Application.Idle -= OpenOnce;
                context.ShowAgentSettings();
            }
            Application.Idle += OpenOnce;
        }
        Application.Run(context);
    }
}

internal sealed class TrayContext : ApplicationContext
{
    private const string BaseUrl = "http://127.0.0.1:18765";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "STELLAR Host";
    private static readonly string State = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIMonitoring");
    private static readonly string Logs = Path.Combine(State, "logs");
    private readonly NotifyIcon _icon;
    private readonly TrayPopupForm _popup;
    private readonly StellarIcons _icons = new();


    private HostState _state = HostState.Starting;
    private DateTimeOffset _startedAt;
    private bool _startupEnabled;
    private bool _pairing;
    private bool _drawerVisible;
    private bool _drawerChanging;
    private long _drawerRevision;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };
    private readonly HttpClient _http = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false
    }) { Timeout = TimeSpan.FromSeconds(3) };
    private readonly object _logGate = new();
    private Process? _child;
    private bool _polling;
    private bool _closing;

    public TrayContext()
    {
        _popup = new TrayPopupForm(
            () => Open(BaseUrl + "/wallpaper/#preview"),
            async () => await ToggleSettingsPanelAsync(),
            async () => await ShowConnectionSettingsAsync(),
            ShowAgentSettings,
            () => { StopChild(); StartChild(); },
            ToggleStartup,
            () =>
            {
                try { Directory.CreateDirectory(Logs); Open(Logs); }
                catch (Exception) { Show("无法打开日志。"); }
            },
            () => Open("https://github.com/newton5555/AIMonitoring-Csharp/releases"),
            ExitThread);
        _icon = new NotifyIcon
        {
            Icon = _icons[HostState.Starting], Text = "STELLAR · 启动中", Visible = true
        };
        _icon.MouseClick += (_, e) =>
        {
            if (_closing || e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;
            ReadStartup();
            _popup.ShowNear(Cursor.Position);
        };
        _timer.Tick += async (_, _) => await PollAsync();
        Application.ApplicationExit += OnApplicationExit;
        StartChild();
        _timer.Start();
    }


    private void StartChild()
    {
        _drawerRevision++;
        _drawerVisible = false;
        _popup.SetSettingsPanelState(false, false);
        try
        {
            var exe = ResolveHostExecutable();
            if (exe is null) { SetStatus(HostState.Error, "缺少后台程序"); return; }
            Directory.CreateDirectory(Logs);
            var log = Path.Combine(Logs, "host.log");
            lock (_logGate)
            {
                if (File.Exists(log)) File.Move(log, log + ".previous", true);
            }
            var start = new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            // Use the persisted per-user key, never forward an environment override.
            start.Environment.Remove("AIMONITORING_API_TOKEN");
            start.ArgumentList.Add("--background");
            start.ArgumentList.Add("--stop-on-stdin-close");
            var child = new Process { StartInfo = start };
            child.OutputDataReceived += (_, e) => WriteLog(e.Data);
            child.ErrorDataReceived += (_, e) => WriteLog(e.Data);
            try
            {
                if (!child.Start()) throw new InvalidOperationException("Start failed");
                _child = child;
                child.BeginOutputReadLine();
                child.BeginErrorReadLine();
                _startedAt = DateTimeOffset.UtcNow;
                SetStatus(HostState.Starting, "启动中…");
            }
            catch { if (_child == child) StopChild(); else child.Dispose(); throw; }
        }
        catch (Exception ex)
        {
            SetStatus(HostState.Error, "启动失败");
            WriteLog("Tray start failed: " + ex.GetType().Name);
        }
    }

    private static string? ResolveHostExecutable()
    {
        var packaged = ValidateExecutable(Path.Combine(AppContext.BaseDirectory, "..", "Host", "AIMonitoring.Service.exe"));
        if (packaged is not null) return packaged;

        var configs =
#if DEBUG
            new[] { "Debug", "Release" };
#else
            new[] { "Release", "Debug" };
#endif
        var dir = new DirectoryInfo(Path.GetFullPath(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        var rid = dir.Parent?.Name.StartsWith("net", StringComparison.OrdinalIgnoreCase) == true ? dir.Name : null;
        for (var depth = 0; dir is not null && depth < 10; depth++, dir = dir.Parent)
        {
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) break;
            if (!File.Exists(Path.Combine(dir.FullName, "AIMonitoring.slnx")) ||
                !File.Exists(Path.Combine(dir.FullName, "src", "AIMonitoring.Service", "AIMonitoring.Service.csproj")))
                continue;

            foreach (var config in configs)
            {
                if (rid is not null)
                {
                    var ridCandidate = ValidateExecutable(Path.Combine(
                        dir.FullName, "src", "AIMonitoring.Service", "bin", config, "net10.0", rid, "AIMonitoring.Service.exe"));
                    if (ridCandidate is not null) return ridCandidate;
                }
                var candidate = ValidateExecutable(Path.Combine(
                    dir.FullName, "src", "AIMonitoring.Service", "bin", config, "net10.0", "AIMonitoring.Service.exe"));
                if (candidate is not null) return candidate;
            }
            break;
        }
        return null;
    }

    private static string? ValidateExecutable(string path)
    {
        var full = Path.GetFullPath(path);
        return File.Exists(full) && !File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint) ? full : null;
    }

    private void WriteLog(string? line)
    {
        if (line is null) return;
        lock (_logGate)
        {
            try
            {
                var log = Path.Combine(Logs, "host.log");
                if (File.Exists(log) && new FileInfo(log).Length >= 2 * 1024 * 1024) return;
                File.AppendAllText(log, line + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void StopChild()
    {
        var child = _child;
        _child = null;
        if (child is null) return;
        try
        {
            if (!child.HasExited)
            {
                try { child.StandardInput.Close(); } catch (IOException) { }
                if (!child.WaitForExit(8000))
                {
                    child.Kill(entireProcessTree: true);
                    child.WaitForExit(3000);
                }
            }
        }
        catch (Exception ex) { WriteLog("Tray stop failed: " + ex.GetType().Name); }
        finally { child.Dispose(); }
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var keyPath = Path.Combine(State, "api-key");
        if (new FileInfo(keyPath).Length != 64 || (File.GetAttributes(keyPath) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Invalid local key");
        var key = File.ReadAllText(keyPath);
        if (key.Length != 64 || !key.All(Uri.IsHexDigit)) throw new IOException("Invalid local key");
        var request = new HttpRequestMessage(method, BaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return request;
    }

    private async Task PollAsync()
    {
        if (_polling || _closing) return;
        _polling = true;
        var child = _child;
        try
        {
            if (child is null) return;
            if (child.HasExited)
            {
                _popup.SetSettingsPanelState(false, false);
                SetStatus(child.ExitCode == 0 ? HostState.Offline : HostState.Error,
                    child.ExitCode == 0 ? "已停止" : "后台异常 · 查看日志");
                return;
            }
            using var request = Request(HttpMethod.Get, "/api/v1/snapshot");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            if (!_closing && _child == child)
                switch (response.StatusCode)
                {
                    case HttpStatusCode.OK: SetStatus(HostState.Online, "运行中"); break;
                    case HttpStatusCode.ServiceUnavailable: SetStatus(HostState.Starting, "等待数据…"); break;
                    default: SetStatus(HostState.Error, "连接异常"); break;
                }
            if (!_closing && _child == child) await RefreshSettingsPanelAsync(child);
        }
        catch (Exception)
        {
            if (!_closing && _child == child)
            {
                _popup.SetSettingsPanelState(false, false);
                var starting = DateTimeOffset.UtcNow - _startedAt < TimeSpan.FromSeconds(30);
                SetStatus(starting ? HostState.Starting : HostState.Offline,
                    starting ? "连接中…" : "连接中断");
            }
        }
        finally { _polling = false; }
    }

    private async Task ToggleSettingsPanelAsync()
    {
        if (_closing || _drawerChanging || _child is not { HasExited: false }) return;
        var child = _child;
        _drawerChanging = true;
        _drawerRevision++;
        _popup.SetSettingsPanelState(_drawerVisible, false);
        try
        {
            using var request = Request(HttpMethod.Post, "/api/v1/wallpaper/settings-panel/toggle");
            using var response = await _http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var visible = await ReadPanelStateAsync(response);
            if (!_closing && _child == child)
            {
                _drawerVisible = visible;
                _popup.SetSettingsPanelState(visible, true);
            }
        }
        catch (Exception)
        {
            if (!_closing && _child == child)
            {
                _popup.SetSettingsPanelState(_drawerVisible, false);
                Show("无法切换壁纸设置，请检查后台。");
            }
        }
        finally { _drawerChanging = false; }
    }

    private static async Task<bool> ReadPanelStateAsync(HttpResponseMessage response)
    {
        var value = await response.Content.ReadAsStringAsync();
        if (bool.TryParse(value, out var visible)) return visible;
        throw new InvalidDataException("Invalid settings panel state.");
    }

    private async Task RefreshSettingsPanelAsync(Process child)
    {
        if (_drawerChanging || _closing || _child != child) return;
        var revision = _drawerRevision;
        try
        {
            using var request = Request(HttpMethod.Get, "/api/v1/wallpaper/settings-panel");
            using var response = await _http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var visible = await ReadPanelStateAsync(response);
            if (!_closing && _child == child && !_drawerChanging && revision == _drawerRevision)
            {
                _drawerVisible = visible;
                _popup.SetSettingsPanelState(visible, true);
            }
        }
        catch (Exception)
        {
            if (!_closing && _child == child && !_drawerChanging && revision == _drawerRevision)
                _popup.SetSettingsPanelState(_drawerVisible, false);
        }
    }

    private async Task<Dictionary<string,string>> ReadQuotasAsync(string? provider)
    {
        if (provider is "antigravity" or "qoder" or "claude")
        {
            using var trigger = Request(HttpMethod.Post, $"/api/v1/quotas/{provider}/refresh");
            using var started = await _http.SendAsync(trigger);
            started.EnsureSuccessStatusCode();
        }
        using var request = Request(HttpMethod.Get, "/api/v1/snapshot");
        using var response = await _http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var frame = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
        return QuotaStatus.Describe(frame.RootElement);
    }

    internal void ShowAgentSettings()
    {
        if (_closing || _pairing) return;
        try
        {
            var selected = AIMonitoring.Configuration.QoderEditionPreference.Read(State);
            bool explicitEdition = selected != null;
            if (selected is null)
            {
                var path = Path.Combine(State, "monitoring.local.json");
                if (File.Exists(path))
                {
                    using var stream = File.OpenRead(path);
                    if (stream.Length > 1024 * 1024) throw new InvalidDataException("Invalid configuration size.");
                    using var document = System.Text.Json.JsonDocument.Parse(stream);
                    var agents = document.RootElement.EnumerateObject().LastOrDefault(p =>
                        p.Name.Equals("agents", StringComparison.OrdinalIgnoreCase)).Value;
                    if (agents.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        var value = agents.EnumerateObject().LastOrDefault(p =>
                            p.Name.Equals("qoderEdition", StringComparison.OrdinalIgnoreCase)).Value;
                        if (value.ValueKind == System.Text.Json.JsonValueKind.String) selected = value.GetString();
                    }
                }
            }
            if (!AIMonitoring.Configuration.QoderEditionPreference.IsValid(selected))
                selected = AIMonitoring.Configuration.QoderEditionPreference.Global;
            var marker = Path.Combine(State, "agy-auto-refresh");
            var automatic = File.Exists(marker);
            using var dialog = new QoderEditionDialog(selected!, automatic, ReadQuotasAsync, State, explicitEdition);
            if (dialog.ShowDialog() != DialogResult.OK || _closing) return;
            if (dialog.ClaudeInstalled)
            {
                StopChild();
                StartChild();
                return;
            }
            if (selected != dialog.Edition || dialog.EnableQoder) AIMonitoring.Configuration.QoderEditionPreference.Save(State, dialog.Edition);
            if (automatic != dialog.Automatic)
            {
                if (dialog.Automatic) File.Open(marker, FileMode.CreateNew, FileAccess.Write).Dispose();
                else File.Delete(marker);
            }
            StopChild();
            StartChild();
        }
        catch (Exception) { if (!_closing) Show("无法保存或应用 Agent 监控设置，请检查后台及本地配置。"); }
    }

    private async Task ShowConnectionSettingsAsync()
    {
        if (_pairing || _closing) return;
        _pairing = true;
        _popup.SetPairEnabled(false);
        try
        {
            while (!_closing)
            {
                var automatic = WallpaperConnectionSettings.IsAutomatic(State);
                var hostAvailable = _child is { HasExited: false } && _state is HostState.Online or HostState.Starting;
                using var dialog = new ConnectionSettingsDialog(automatic, hostAvailable);
                var result = dialog.ShowDialog();
                if (_closing) return;
                if (result == DialogResult.OK)
                {
                    WallpaperConnectionSettings.SetAutomatic(State, dialog.Automatic);
                    // Host reads the marker for every request; no service restart required.
                    continue;
                }
                if (result != DialogResult.Retry) return;

                // Re-check after the dialog to cover external changes while it was open.
                if (WallpaperConnectionSettings.IsAutomatic(State)) continue;
                if (_child is null || _child.HasExited) { Show("后台未启动。"); continue; }
                using var request = Request(HttpMethod.Post, "/api/v1/wallpaper/pairing-code");
                using var response = await _http.SendAsync(request);
                if (response.StatusCode == HttpStatusCode.Forbidden &&
                    WallpaperConnectionSettings.IsAutomatic(State)) continue;
                if (!response.IsSuccessStatusCode)
                {
                    Show(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                        ? "授权失败，请检查后台设置。" : "后台暂不可用，请稍后重试。");
                    continue;
                }
                var code = await response.Content.ReadAsStringAsync();
                if (code.Length != 8 || !code.All(char.IsAsciiDigit))
                    throw new InvalidDataException("Invalid pairing code");
                if (!_closing)
                {
                    using var pairing = new PairingDialog(code);
                    pairing.ShowDialog();
                }
                return;
            }
        }
        catch (Exception) { if (!_closing) Show("无法读取或修改连接设置，请检查后台及本地配置。"); }
        finally { _pairing = false; if (!_closing) _popup.SetPairEnabled(true); }
    }


    private void SetStatus(HostState state, string message)
    {
        if (_closing) return;
        if (_state != state)
        {
            _icon.Icon = _icons[state];
            _state = state;
        }
        _popup.SetStatus(state, message);
        _icon.Text = "STELLAR · " + message;
    }

    private void ReadStartup()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            _startupEnabled = key?.GetValue(RunName) is string value &&
                string.Equals(value, QuoteExe(), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { _startupEnabled = false; }
        _popup.SetStartup(_startupEnabled);
    }

    private static string QuoteExe() => "\"" + Application.ExecutablePath + "\"";

    private void ToggleStartup()
    {
        try
        {
            ReadStartup();
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (_startupEnabled) key.DeleteValue(RunName, false);
            else key.SetValue(RunName, QuoteExe());
            ReadStartup();
        }
        catch (Exception) { Show("无法修改开机启动。"); }
    }

    private static void Open(string target)
    {
        try { using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception) { Show("无法打开。"); }
    }

    private static void Show(string message) => MessageBox.Show(message, "STELLAR");

    private void OnApplicationExit(object? sender, EventArgs e) => StopChild();

    protected override void ExitThreadCore()
    {
        _closing = true;
        _timer.Stop();
        _popup.Hide();
        _icon.Visible = false;
        StopChild();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing = true;
            Application.ApplicationExit -= OnApplicationExit;
            _timer.Dispose();
            StopChild();
            _http.Dispose();
            _icon.Dispose();
            _popup.Dispose();
            _icons.Dispose();


        }
        base.Dispose(disposing);
    }
}