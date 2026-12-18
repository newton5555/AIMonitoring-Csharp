using System.Diagnostics;
using System.Text.Json;

namespace AIMonitoring.Tray;

internal static class ClaudeSetup
{
    internal static string? Home(string state)
    {
        using var file = File.OpenRead(Path.Combine(state, "monitoring.local.json"));
        if (file.Length > 1024 * 1024) throw new InvalidDataException();
        using var doc = JsonDocument.Parse(file);
        static JsonElement Field(JsonElement node, string key) => node.EnumerateObject()
            .LastOrDefault(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;
        var agents = Field(doc.RootElement, "agents");
        if (agents.ValueKind != JsonValueKind.Object) return null;
        var home = Field(agents, "claudeHome");
        if (home.ValueKind != JsonValueKind.String || home.GetString() is not { } path ||
            !Path.IsPathFullyQualified(path) || !Directory.Exists(path)) return null;
        var explicitPath = Field(doc.RootElement, "claudeStatuslinePath");
        if (explicitPath.ValueKind == JsonValueKind.String && !string.Equals(explicitPath.GetString(),
            Path.Combine(path, "aimonitoring-quota.json"), StringComparison.OrdinalIgnoreCase)) return null;
        return path;
    }

    // A user-initiated, bounded status query. Project only the login bit and never retain CLI output.
    private static async Task<string> LoginStatusAsync(string home)
    {
        const string unknown = "未能确认 CLI 登录状态";
        var paths = new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe")
        };
        var path = paths.FirstOrDefault(File.Exists);
        if (path == null || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return unknown;
        try
        {
            var start = new ProcessStartInfo(path, "auth status --json")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = home,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
            };
            start.Environment.Remove("AIMONITORING_API_TOKEN");
            start.Environment["CLAUDE_CONFIG_DIR"] = home;
            using var process = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                process.StandardInput.Close();
                var error = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                var buffer = new byte[16384];
                int size = await process.StandardOutput.BaseStream.ReadAtLeastAsync(buffer, buffer.Length, false, timeout.Token);
                if (size == 0 || size == buffer.Length) return unknown;
                await Task.WhenAll(error, process.WaitForExitAsync(timeout.Token));
                using var doc = JsonDocument.Parse(buffer.AsMemory(0,size));
                if (!doc.RootElement.TryGetProperty("loggedIn",out var login)) return unknown;
                return login.ValueKind switch
                {
                    JsonValueKind.True when process.ExitCode == 0 => "CLI 已登录",
                    JsonValueKind.False => "CLI 未登录，请使用官方登录",
                    _ => unknown
                };
            }
            finally { if (!process.HasExited) process.Kill(entireProcessTree:true); }
        }
        catch (Exception) { return unknown; }
    }

    internal static async Task<bool> DiagnoseAsync(Form owner, string state)
    {
        try
        {
            var home = Home(state);
            if (home == null)
            {
                MessageBox.Show(owner, "未启用标准 Claude 目录或使用了自定义额度路径，请核对后台配置。");
                return false;
            }
            var path = Path.Combine(home, "settings.json");
            var script = Path.Combine(home, "aimonitoring-statusline.ps1");
            var capture = Path.Combine(home, "aimonitoring-quota.json");
            foreach (var entry in new[] { home, path, script, capture })
                if ((Directory.Exists(entry) || File.Exists(entry)) && File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException();
            bool installed = File.Exists(script), hooked = false;
            if (File.Exists(path))
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (file.Length > 1024 * 1024) throw new InvalidDataException();
                using var settings = JsonDocument.Parse(file);
                if (settings.RootElement.TryGetProperty("statusLine", out var line))
                {
                    var expected = "powershell.exe -NoProfile -NonInteractive -File \"" + script.Replace('\\','/') + "\"";
                    hooked = line.ValueKind == JsonValueKind.Object && line.TryGetProperty("command", out var cmd)
                        && cmd.GetString() == expected && line.TryGetProperty("type", out var type) && type.GetString() == "command";
                    if (!hooked)
                    {
                        MessageBox.Show(owner, "检测到自定义状态栏，已保留。请让现有命令同时转发 rate_limits 给采集脚本。");
                        return false;
                    }
                }
            }
            if (installed && hooked)
            {
                var login = await LoginStatusAsync(home);
                if (owner.IsDisposed) return false;
                var last = File.Exists(capture) ? $"最近写入 {File.GetLastWriteTime(capture):yyyy-MM-dd HH:mm:ss}" : "尚未收到状态栏上报";
                MessageBox.Show(owner, $"{login}。状态栏命令和采集脚本已配置。{last}。\n\n请重启交互式 Claude Code，在正常使用后检查额度。CLI 登录成功不保证会话提供 rate_limits。", "Claude 诊断");
                return false;
            }
            if (installed)
            {
                MessageBox.Show(owner, "已有未挂接的采集脚本。为保留本地修改，请检查 Claude 的 settings.json。");
                return false;
            }
            if (MessageBox.Show(owner, $"为以下目录{(hooked ? "补回缺失脚本" : "安装状态栏采集")}？\n{home}\n只保存额度窗口。若需要修改已有设置，将先备份。完成后重启 STELLAR 后台。",
                "Claude 状态栏", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            var temp = Directory.CreateTempSubdirectory("stellar-claude-");
            try
            {
                foreach (var name in new[] { "ClaudeStatuslineCapture.ps1", "Install-ClaudeStatusline.ps1" })
                {
                    using var resource = typeof(ClaudeSetup).Assembly.GetManifestResourceStream("Stellar." + name)!;
                    using var output = File.Open(Path.Combine(temp.FullName, name), FileMode.CreateNew, FileAccess.Write);
                    resource.CopyTo(output);
                }
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
                    { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = temp.FullName };
                foreach (var arg in new[] { "-NoProfile","-NonInteractive","-File",Path.Combine(temp.FullName,"Install-ClaudeStatusline.ps1"),"-ClaudeHome",home })
                    start.ArgumentList.Add(arg);
                start.Environment.Remove("AIMONITORING_API_TOKEN");
                using var process = Process.Start(start)!;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try { await process.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException) { process.Kill(true); throw; }
                if (process.ExitCode != 0 || !File.Exists(script)) throw new IOException();
                if (!owner.IsDisposed) MessageBox.Show(owner, "安装完成。请重启 Claude Code，等待正常会话上报。");
                return true;
            }
            finally
            {
                File.Delete(Path.Combine(temp.FullName, "Install-ClaudeStatusline.ps1"));
                File.Delete(Path.Combine(temp.FullName, "ClaudeStatuslineCapture.ps1"));
                temp.Delete();
            }
        }
        catch (Exception)
        {
            if (!owner.IsDisposed) MessageBox.Show(owner, "无法完成诊断或安装，请检查设置文件、脚本运行策略和目录权限。");
            return false;
        }
    }
}
