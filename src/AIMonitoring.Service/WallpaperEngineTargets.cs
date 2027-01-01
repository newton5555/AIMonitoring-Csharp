using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace AIMonitoring.Service;

internal sealed record EngineTarget(string Executable, int ProcessId, int Monitor, string Entry);

internal sealed class WallpaperEngineTargets
{
    private static readonly Lazy<Dictionary<string, byte[]>> Fingerprints = new(BuildFingerprints);
    private static readonly string[] Scripts = ["wallpaper-config.js", "telemetry-adapter.js", "stellar-events.js",
        "stellar-demo-data.js", "stellar-data-panel.js", "renderer.js", "connection.js", "lively-adapter.js", "we-push.js"];

    // No caller-supplied executable, PATH lookup, fallback to all monitors, or config writes.
    [SupportedOSPlatform("windows")]
    internal static (string Path, int Id)? RunningEngine()
    {
        const string registration = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 431960";
        if (Registry.GetValue(registration, "InstallLocation", null) is not string root ||
            !Path.IsPathFullyQualified(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        using var current = Process.GetCurrentProcess();
        (string Path, int Id)? engine = null;
        foreach (var name in new[] { "wallpaper32", "wallpaper64" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            using (process)
            {
                if (process.SessionId != current.SessionId) continue;
                var expected = Path.Combine(root, name + ".exe");
                if (engine != null || !string.Equals(process.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase))
                    return null;
                engine = (expected, process.Id);
            }
        }
        return engine;
    }

    public IReadOnlyList<EngineTarget> Find()
    {
        if (!OperatingSystem.IsWindows() || RunningEngine() is not { } we) return [];
        var file = Path.Combine(Path.GetDirectoryName(we.Path)!, "config.json");
        using var input = OpenBounded(file, 8 * 1024 * 1024);
        using var config = JsonDocument.Parse(input);
        return Selected(config.RootElement).Where(kv => Verified(kv.Value))
            .Select(kv => new EngineTarget(we.Path, we.Id, kv.Key, kv.Value)).ToArray();
    }

    internal static Dictionary<int, string> Selected(JsonElement config)
    {
        var result = new Dictionary<int, string>();
        if (config.ValueKind != JsonValueKind.Object) return result;
        foreach (var profile in config.EnumerateObject())
        {
            var node = profile.Value;
            foreach (var field in new[] { "general", "wallpaperconfig", "selectedwallpapers" })
                if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(field, out node)) { node = default; break; }
            if (node.ValueKind != JsonValueKind.Object) continue;
            foreach (var screen in node.EnumerateObject())
            {
                if (!screen.Name.StartsWith("Monitor", StringComparison.Ordinal) ||
                    !int.TryParse(screen.Name.AsSpan(7), out var index) || index is < 0 or > 31 ||
                    screen.Name != "Monitor" + index || screen.Value.ValueKind != JsonValueKind.Object ||
                    !screen.Value.TryGetProperty("file", out var path) || path.ValueKind != JsonValueKind.String) continue;
                if (!result.TryAdd(index, path.GetString()!)) return []; // ambiguous active profile
            }
        }
        return result;
    }

    private static FileStream OpenBounded(string path, int max)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length > max || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException();
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    internal static bool Verified(string entry)
    {
        try
        {
            if (!Path.IsPathFullyQualified(entry) || entry.StartsWith(@"\\", StringComparison.Ordinal) ||
                entry.StartsWith("//", StringComparison.Ordinal) ||
                !string.Equals(Path.GetFileName(entry), "index.html", StringComparison.OrdinalIgnoreCase)) return false;
            var folder = Path.GetDirectoryName(Path.GetFullPath(entry))!;
            if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(folder)!).DriveType != DriveType.Fixed)
                return false;
            for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            using var project = OpenBounded(Path.Combine(folder, "project.json"), 512 * 1024);
            using var json = JsonDocument.Parse(project);
            var root = json.RootElement;
            if (root.GetProperty("type").GetString() != "web" || root.GetProperty("file").GetString() != "index.html" ||
                root.GetProperty("general").GetProperty("properties").GetProperty("stellarframe").GetProperty("type").GetString() != "textinput")
                return false;
            foreach (var (name, expected) in Fingerprints.Value)
            {
                using var file = OpenBounded(Path.Combine(folder, name), 2 * 1024 * 1024);
                if (!SHA256.HashData(file).AsSpan().SequenceEqual(expected)) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            ArgumentException or JsonException or KeyNotFoundException or InvalidOperationException or NotSupportedException)
        { return false; }
    }

    private static Dictionary<string, byte[]> BuildFingerprints()
    {
        var assembly = typeof(WallpaperEngineTargets).Assembly;
        Stream Resource(string name) => assembly.GetManifestResourceStream("Stellar." + name) ?? throw new InvalidDataException();
        string Read(string name) { using var reader = new StreamReader(Resource(name)); return reader.ReadToEnd(); }
        var version = assembly.GetName().Version!.ToString(3);
        var html = Read("index.html")
            .Replace("<body>", $"<body data-stellar-version=\"{version}\">")
            .Replace("<link rel=\"stylesheet\" href=\"style.css\">", $"<style>\n{Read("style.css")}\n</style>")
            .Replace("<script src=\"connection.js\">", "<script src=\"we-push.js\"></script><script src=\"connection.js\">");
        var result = new Dictionary<string, byte[]> { ["index.html"] = SHA256.HashData(Encoding.UTF8.GetBytes(html)) };
        foreach (var name in Scripts)
        {
            using var stream = Resource(name);
            result[name] = SHA256.HashData(stream);
        }
        return result;
    }
}
