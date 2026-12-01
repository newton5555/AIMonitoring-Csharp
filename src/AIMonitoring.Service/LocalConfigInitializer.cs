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
        Write(path, Find("CODEX_HOME", ".codex"), Find("CLAUDE_CONFIG_DIR", ".claude"), TimeZoneInfo.Local.Id);
    }

    public static void Write(string path, string? codexHome, string? claudeHome, string zone)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Use an absolute configuration path.");
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full)!;
        var options = new LocalMonitoringOptions(new(Path.Combine(directory, "usage.db"), codexHome, claudeHome),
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
