namespace AIMonitoring.Subscriptions.Qoder;

public static class QoderCliDiscovery
{
    private static string Name(string edition) => edition switch
    {
        "global" => "qodercli", "cn" => "qoderclicn", _ => throw new ArgumentException("Invalid Qoder edition.")
    };
    public static bool IsNativePath(string path, string edition = "global") => Path.IsPathFullyQualified(path) &&
        string.Equals(Path.GetFileName(path), Name(edition) + (OperatingSystem.IsWindows() ? ".exe" : ""),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public static string? Find(string? configured = null, string edition = "global")
    {
        if (configured is not null) return IsNativePath(configured, edition) && File.Exists(configured) ? configured : null;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var stem = Name(edition);
        var name = stem + (OperatingSystem.IsWindows() ? ".exe" : "");
        var directory = edition == "cn" ? ".qoder-cn" : ".qoder";
        var candidates = new List<string>
        {
            Path.Combine(home, directory, "bin", stem, name),
            Path.Combine(home, directory, "local", name)
        };
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var dir = entry.Trim().Trim('"');
            if (Path.IsPathFullyQualified(dir)) candidates.Add(Path.Combine(dir, name));
        }
        return candidates.FirstOrDefault(p => IsNativePath(p, edition) && File.Exists(p));
    }
}
