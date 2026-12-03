namespace AIMonitoring.Configuration;

public static class QoderEditionPreference
{
    public const string Global = "global";
    public const string China = "cn";
    public static bool IsValid(string? edition) => edition is Global or China;
    public static string HomeName(string edition) => edition switch
    {
        Global => ".qoder", China => ".qoder-cn", _ => throw new ArgumentException("Invalid Qoder edition.")
    };
    public static string DesktopName(string edition) => edition switch
    {
        Global => "com.qoder.app.stable", China => "com.qodercn.app.stable", _ => throw new ArgumentException("Invalid Qoder edition.")
    };
    public static string? Read(string state)
    {
        var path = Path.Combine(state, "qoder-edition");
        if (!File.Exists(path)) return null;
        var info = new FileInfo(path);
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length > 16)
            throw new IOException("Invalid Qoder edition preference.");
        var edition = File.ReadAllText(path).Trim();
        return IsValid(edition) ? edition : throw new InvalidDataException("Invalid Qoder edition preference.");
    }
    public static void Save(string state, string edition)
    {
        if (!IsValid(edition)) throw new ArgumentException("Invalid Qoder edition.");
        _ = Read(state);
        Directory.CreateDirectory(state);
        var path = Path.Combine(state, "qoder-edition");
        var temp = Path.Combine(state, ".qoder-edition-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(temp, edition);
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
