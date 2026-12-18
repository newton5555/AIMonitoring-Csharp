using System.Diagnostics;

namespace AIMonitoring.Tray;

internal static class ProviderAccounts
{
    // Only fixed native commands. No shell, pasted URLs, token files or CLI output capture.
    public static void SignIn(IWin32Window owner, string provider, string edition)
    {
        var cn = edition == "cn";
        var (name, args) = provider switch
        {
            "claude" => ("claude.exe", "auth login"),
            "antigravity" => ("agy.exe", "login"),
            "qoder" => (cn ? "qoderclicn.exe" : "qodercli.exe", ""),
            _ => throw new ArgumentException(nameof(provider))
        };
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules");
            var desktop = cn ? "QoderCN" : "Qoder";
            var qoder = Path.Combine(home, cn ? ".qoder-cn" : ".qoder");
            string[] preferred = provider switch
            {
                "claude" => [Path.Combine(home, ".local", "bin"), Path.Combine(npm, "@anthropic-ai", "claude-code", "bin")],
                "antigravity" => [Path.Combine(local, "agy", "bin"), Path.Combine(home, ".gemini", "bin")],
                "qoder" => [Path.Combine(qoder, "bin", Path.GetFileNameWithoutExtension(name)), Path.Combine(qoder, "local")],
                _ => []
            };
            var path = preferred.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                .Where(Path.IsPathFullyQualified).Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
            var hint = "在官方客户端完成登录。切换账号会影响此客户端的其他会话。";
            if (provider == "qoder")
            {
                hint = "在 CLI 输入 /login。桌面端与 CLI 的登录状态可能不同。";
                if (path == null)
                {
                    name = desktop + ".exe";
                    hint = "未找到独立 CLI，请在桌面端登录并打开账号用量页。";
                    path = Path.Combine(local, "Programs", desktop, name);
                    if (!File.Exists(path))
                    {
                        path = null;
                        foreach (var process in Process.GetProcessesByName(desktop))
                        {
                            using (process)
                            {
                                try { path ??= process.MainModule?.FileName; }
                                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                            }
                        }
                    }
                }
            }
            if (path == null)
            {
                using var picker = new OpenFileDialog { Title = "请选择官方客户端 " + name, Filter = $"{name}|{name}", CheckFileExists = true };
                if (picker.ShowDialog(owner) != DialogResult.OK) return;
                path = picker.FileName;
            }
            if (!Path.IsPathFullyQualified(path) || !Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase)
                || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
            if (MessageBox.Show(owner, $"{hint}\n\n{path} {args}\n\n确认这是可信的官方程序并打开？",
                "STELLAR · 账号授权", MessageBoxButtons.OKCancel, MessageBoxIcon.Information,
                MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            var start = new ProcessStartInfo(path, args) { WorkingDirectory = home, UseShellExecute = false };
            start.Environment.Remove("AIMONITORING_API_TOKEN");
            Process.Start(start)?.Dispose();
        }
        catch (Exception) { MessageBox.Show(owner, "无法启动官方客户端，请检查安装路径或直接在客户端登录。"); }
    }

}
