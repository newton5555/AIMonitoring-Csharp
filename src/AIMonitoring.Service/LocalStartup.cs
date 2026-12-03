using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AIMonitoring.Sdk;
using AIMonitoring.Configuration;
using AIMonitoring.Subscriptions.Codex;

namespace AIMonitoring.Service;

/// <summary>Windows-first local bootstrap. No provider credential extraction or login mutation.</summary>
public static class LocalStartup
{
    public static string StateDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIMonitoring");
    public static string DefaultConfig => Path.Combine(StateDirectory, "monitoring.local.json");
    public static string LocalWallpaperOptIn => Path.Combine(StateDirectory, "allow-local-wallpaper");
    public static string GetOrCreateKey(string directory)
    {
        Directory.CreateDirectory(directory);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var path = Path.Combine(directory, "api-key");
        if (!File.Exists(path))
        {
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var temp = Path.Combine(directory, ".key-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    using var writer = new StreamWriter(stream);
                    writer.Write(key);
                }
                try { File.Move(temp, path, false); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Invalid local key file.");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        if (new FileInfo(path).Length != 64) throw new InvalidDataException("Invalid local key.");
        var result = File.ReadAllText(path);
        if (result.Length != 64 || !result.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid local key.");
        return result;
    }

    public static async Task<LocalMonitoringOptions> PrepareAsync(string path, bool discover, ILogger? logger = null)
    {
        logger ??= NullLogger.Instance;
        if (discover && !File.Exists(path))
        {
            LocalConfigInitializer.WriteDefaults(path);
            logger.LogInformation("Created default local monitoring configuration.");
        }
        // AGY can enter its own login flow. This host only uses passive Antigravity sources.
        var options = LocalMonitoringOptions.Load(path, out var qoderHomeSpecified) with
        {
            AntigravityAutoDiscover = false,
            AntigravityCurrentExecutable = null
        };
        if (!discover) return options;
        if (options.Agents.AntigravityRoots is null)
        {
            var roots = LocalConfigInitializer.FindAntigravityRoots();
            if (roots.Length > 0)
            {
                options = (options with { Agents = options.Agents with { AntigravityRoots = roots } }).Validate();
                logger.LogInformation("AGY: local conversation roots discovered.");
            }
        }
        if (options.Agents.IsEnabled("antigravity"))
        {
            var cache = options.AntigravityIslandCachePath;
            if (cache is null)
            {
                var candidate = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AgentIsland", "settings.json");
                if (File.Exists(candidate)) cache = candidate;
            }
            var statusline = options.AntigravityStatuslinePath;
            var agyHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity-cli");
            if (statusline is null && (File.Exists(Path.Combine(agyHome, "aimonitoring-statusline.ps1")) ||
                File.Exists(Path.Combine(agyHome, "aimonitoring-gemini-quota.json"))))
                statusline = Path.Combine(agyHome, "aimonitoring-gemini-quota.json");
            options = (options with { AntigravityIslandCachePath = cache,
                AntigravityStatuslinePath = statusline }).Validate();
            logger.LogInformation("AGY passive quota sources: statusline={Statusline}, Island cache={Cache}.",
                statusline is not null, cache is not null);
        }
        // A deliberate tray choice overrides only the Qoder paths; the underlying config is preserved.
        var preferredEdition = QoderEditionPreference.Read(StateDirectory);
        if (preferredEdition is not null)
        {
            options = ApplyQoderEdition(options, preferredEdition,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            qoderHomeSpecified = true;
        }
        var discovered = DiscoverLegacyQoder(options, qoderHomeSpecified,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        if (discovered.Agents.QoderHome != options.Agents.QoderHome)
            logger.LogInformation("Qoder: international local home discovered for legacy configuration.");
        options = discovered;
        if (options.Agents.IsEnabled("qoder"))
            options = options with { QoderAutoDiscover = true };
        if (options.Agents.IsEnabled("qoder") && options.QoderDesktopLogsRoot is null)
        {
            var qoderLogs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                QoderEditionPreference.DesktopName(options.Agents.QoderEdition), "logs");
            if (Directory.Exists(qoderLogs))
            {
                options = (options with { QoderDesktopLogsRoot = qoderLogs }).Validate();
                logger.LogInformation("Qoder: selected-edition desktop account-usage log source discovered.");
            }
        }
        if (options.ClaudeStatuslinePath is null && options.Agents.ClaudeHome is { } claudeHome)
        {
            var capture = Path.Combine(claudeHome, "aimonitoring-quota.json");
            if (File.Exists(capture) || File.Exists(Path.Combine(claudeHome, "aimonitoring-statusline.ps1")))
            {
                options = (options with { ClaudeStatuslinePath = capture }).Validate();
                logger.LogInformation("Claude quota: local statusline capture discovered.");
            }
        }
        if (options.CodexAccounts is not null || options.CodexCurrentExecutable is not null || options.Agents.CodexHome is not { } home) return options;
        logger.LogDebug("Discovering native Codex CLI for subscription quota.");
        var executable = FindCodex(logger);
        if (executable is null) { logger.LogWarning("Codex quota: native CLI not discovered."); return options; }
        try
        {
            logger.LogDebug("Querying Codex app-server account/rateLimits/read.");
            var timer = Stopwatch.StartNew();
            var reading = await new CodexAppServerQuotaClient(executable, home).ReadAsync();
            logger.LogDebug("Codex app-server replied in {ElapsedMs} ms; windows={WindowCount}, account bound={Bound}",
                timer.ElapsedMilliseconds, reading.Observation.Quotas.Length, reading.AccountKey is not null);
            if (reading.AccountKey is not { } key || !reading.Observation.Quotas.Any(q => q.UsedPercent is not null))
            {
                logger.LogInformation("Codex quota: current CLI live-only source enabled; account history disabled.");
                return (options with { CodexCurrentExecutable = executable }).Validate();
            }
            // Runtime-only auto-discovery; do not change explicitly configured accounts or local files.
            logger.LogInformation("Codex quota: current CLI account discovered.");
            return (options with
            {
                CodexAccounts = new([new(key, executable, home)]),
                QuotaHistoryPath = options.QuotaHistoryPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "quota.db")
            }).Validate();
        }
        catch (Exception ex)
        {
            logger.LogWarning("Initial Codex quota query failed: {ErrorType}. Current CLI source will retry.", ex.GetType().Name);
            try
            {
                _ = new CodexAppServerQuotaClient(executable, home);
                return (options with { CodexCurrentExecutable = executable }).Validate();
            }
            catch (Exception invalid) { logger.LogWarning("Codex CLI source unavailable: {ErrorType}", invalid.GetType().Name); return options; }
        }
    }

    public static LocalMonitoringOptions ApplyQoderEdition(LocalMonitoringOptions options,
        string edition, string home, string appData)
    {
        var selectedHome = Path.Combine(home, QoderEditionPreference.HomeName(edition));
        var logs = Path.Combine(appData, QoderEditionPreference.DesktopName(edition), "logs");
        return (options with
        {
            Agents = options.Agents with { QoderHome = selectedHome, QoderEdition = edition },
            QoderCurrentExecutable = null, QoderAutoDiscover = true,
            QoderDesktopLogsRoot = Directory.Exists(logs) ? logs : null
        }).Validate();
    }

    // Only called in automatic mode; explicit null means disabled, whereas a legacy
    // config with no qoderHome property can discover the single international home.
    public static LocalMonitoringOptions DiscoverLegacyQoder(LocalMonitoringOptions options,
        bool qoderHomeSpecified, string home, string appData)
    {
        if (qoderHomeSpecified || options.Agents.QoderHome is not null || options.Agents.QoderEdition != "global") return options;
        var qoderHome = LocalConfigInitializer.FindQoderHome(home, appData);
        return qoderHome is null ? options :
            (options with { Agents = options.Agents with { QoderHome = qoderHome } }).Validate();
    }

    public static string? FindCodex(ILogger? logger = null)
    {
        // Explicit absolute override wins. Do not execute cmd/ps1 shims or search the current directory.
        var configured = Environment.GetEnvironmentVariable("AIMONITORING_CODEX_EXE");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            logger?.LogDebug("Codex discovery: explicit native executable override.");
            return Path.IsPathFullyQualified(configured) && File.Exists(configured) &&
                (!OperatingSystem.IsWindows() || Path.GetExtension(configured).Equals(".exe", StringComparison.OrdinalIgnoreCase)) ? configured : null;
        }
        var name = OperatingSystem.IsWindows() ? "codex.exe" : "codex";
        var candidates = new List<string>();
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Path.IsPathFullyQualified(dir)) candidates.Add(Path.Combine(dir, name));
        // Prefer the native CLI that the current user already has on PATH.
        var cli = candidates.FirstOrDefault(File.Exists);
        if (cli is not null) { logger?.LogDebug("Codex discovery: native executable found on PATH."); return cli; }
        candidates.Clear();
        if (OperatingSystem.IsWindows())
        {
            logger?.LogDebug("Codex discovery: checking Windows desktop installation fallback.");
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            candidates.Add(Path.Combine(local, "Programs", "OpenAI", "Codex", "resources", name));
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            try
            {
                candidates.AddRange(Directory.EnumerateDirectories(root, "OpenAI.Codex_*")
                    .OrderByDescending(x => Directory.GetLastWriteTimeUtc(x))
                    .Select(x => Path.Combine(x, "app", "resources", name)));
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            // WindowsApps root can deny enumeration even though the registered package is executable.
            if (!candidates.Any(File.Exists))
            {
                try
                {
                    var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
                    var start = new ProcessStartInfo(powershell) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", "Get-AppxPackage -Name OpenAI.Codex | ForEach-Object { Join-Path $_.InstallLocation 'app\\resources\\codex.exe' }" }) start.ArgumentList.Add(arg);
                    using var child = Process.Start(start);
                    if (child is not null)
                    {
                        var output = child.StandardOutput.ReadToEndAsync();
                        var error = child.StandardError.ReadToEndAsync();
                        if (child.WaitForExit(5000) && child.ExitCode == 0)
                            candidates.AddRange(output.GetAwaiter().GetResult().Split(['\r','\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
                        else if (!child.HasExited) child.Kill(entireProcessTree:true);
                    }
                }
                catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        }
        var found = candidates.FirstOrDefault(x => Path.IsPathFullyQualified(x) && File.Exists(x));
        logger?.LogDebug("Codex desktop fallback found={Found}.", found is not null);
        return found;
    }
}
