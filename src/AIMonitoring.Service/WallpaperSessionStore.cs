using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIMonitoring.Service;

/// <summary>Bounded browser sessions, optional persistence under the local profile. Store hashes only.
/// Session file is keyed to the service API key fingerprint; explicit env-key mode stays memory-only.</summary>
public sealed class WallpaperSessionStore
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(365);
    private readonly object _gate = new();
    private readonly string? _path;
    private readonly string _keyTag;
    private readonly Dictionary<string,DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private sealed record Saved(string KeyTag, Dictionary<string,DateTimeOffset> Sessions);
    public WallpaperSessionStore(string key, string? directory)
    {
        _keyTag = Hash("wallpaper-sessions:" + key);
        if (directory is null) return;
        _path = Path.Combine(directory, "wallpaper-sessions.json");
        try
        {
            if (File.Exists(_path) && new FileInfo(_path).Length <= 65536 &&
                (File.GetAttributes(_path) & FileAttributes.ReparsePoint) == 0)
            {
                var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path));
                if (saved?.KeyTag == _keyTag && saved.Sessions is { Count: <= 16 })
                    foreach (var entry in saved.Sessions)
                        if (entry.Key.Length == 64 && entry.Key.All(Uri.IsHexDigit) && entry.Value > DateTimeOffset.UtcNow &&
                            entry.Value <= DateTimeOffset.UtcNow.Add(Lifetime).AddMinutes(1)) _sessions[entry.Key] = entry.Value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }
    public string? Create(string? previous)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var old in _sessions.Where(x => x.Value <= now).Select(x => x.Key).ToArray()) _sessions.Remove(old);
            if (previous is { Length:64 }) _sessions.Remove(Hash(previous));
            if (_sessions.Count >= 16) return null;
            var session = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _sessions[Hash(session)] = now.Add(Lifetime);
            Save();
            return session;
        }
    }
    public bool IsValid(string? session)
    {
        lock (_gate) return session is { Length:64 } && _sessions.TryGetValue(Hash(session),out var until) && until > DateTimeOffset.UtcNow;
    }
    public void Revoke(string? session)
    {
        lock (_gate) if (session is { Length:64 } && _sessions.Remove(Hash(session))) Save();
    }
    private void Save()
    {
        if (_path is null) return;
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new Saved(_keyTag,_sessions)));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp,_path,true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
