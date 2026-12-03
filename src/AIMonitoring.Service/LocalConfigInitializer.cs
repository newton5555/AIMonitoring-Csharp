using System.Text.Json;
using System.Text.Json.Serialization;
using AIMonitoring.Sdk;

namespace AIMonitoring.Service;

/// <summary>Explicit initialization only. Discover existing home directories, never read credentials,
/// alter provider configuration, launch providers or overwrite an existing config.</summary>
public static class LocalConfigInitializer
{
    public static void WriteDefaults(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? Find(string variable, string directory)
        {
            var candidate = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrWhiteSpace(candidate)) candidate = Path.Combine(home, directory);
            return Path.IsPathFullyQualified(candidate) && Directory.Exists(candidate) ? Path.GetFullPath(candidate) : null;
        }
        var global = FindQoderHome(home, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        Write(path, Find("CODEX_HOME", ".codex"), Find("CLAUDE_CONFIG_DIR", ".claude"), TimeZoneInfo.Local.Id, FindAntigravityRoots(), global);
    }

    public static string? FindQoderHome(string home, string appData)
    {
        var qoder = Path.Combine(home, ".qoder");
        return Directory.Exists(Path.Combine(qoder, "projects")) &&
            !Directory.Exists(Path.Combine(home, ".qoder-cn")) &&
            !Directory.Exists(Path.Combine(appData, "QoderCN"))
            ? qoder : null;
    }

    public static string[] FindAntigravityRoots()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var configured = Environment.GetEnvironmentVariable("ANTIGRAVITY_DATA_DIR");
        var roots = string.IsNullOrWhiteSpace(configured)
            ? new[] { Path.Combine(home, ".gemini", "antigravity"), Path.Combine(home, ".gemini", "antigravity-cli"),
                Path.Combine(home, ".gemini", "antigravity-ide"), Path.Combine(home, ".config", "antigravity") }
            : configured.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return roots.Where(Path.IsPathFullyQualified).Select(p =>
                Directory.Exists(Path.Combine(p, "conversations")) ? Path.Combine(p, "conversations") : p)
            .Where(p => Directory.Exists(p) && Path.GetFileName(p).Equals("conversations", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
    }

    public static void Write(string path, string? codexHome, string? claudeHome, string zone, string[]? antigravityRoots = null, string? qoderHome = null)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Use an absolute configuration path.");
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full)!;
        var options = new LocalMonitoringOptions(new(Path.Combine(directory, "usage.db"), codexHome, claudeHome, AntigravityRoots: antigravityRoots, QoderHome: qoderHome),
            TimeZoneId: zone).Validate();
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, ".aimonitoring-config-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(stream, options, new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    WriteIndented = true,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                });
            File.Move(temp, full, overwrite: false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
