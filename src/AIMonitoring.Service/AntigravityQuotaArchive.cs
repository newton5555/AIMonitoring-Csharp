using System.Collections.Immutable;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Service;

/// <summary>Last observed Gemini quota, never an account credential or a confirmed current balance.</summary>
public sealed record AntigravitySavedQuota(int Version, string SourceId, DateTimeOffset ObservedAt,
    ImmutableArray<QuotaWindow> Windows);

public sealed class AntigravityQuotaArchive
{
    private const int MaxBytes = 16384;
    private readonly string? _path;
    private readonly object _gate = new();
    private readonly ILogger<AntigravityQuotaArchive>? _logger;
    private AntigravitySavedQuota? _latest;
    public AntigravityQuotaArchive(string? path, TimeProvider clock, ILogger<AntigravityQuotaArchive>? logger = null)
    {
        _path = path;
        _logger = logger;
        if (path is null) return;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is < 1 or > MaxBytes ||
                info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length is < 1 or > MaxBytes) return;
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            var stored = JsonSerializer.Deserialize<AntigravitySavedQuota>(bytes);
            if (stored is { Version: 1 } && IsSource(stored.SourceId))
                _latest = Normalize(stored.SourceId, stored.ObservedAt, stored.Windows, clock.GetUtcNow());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        { _logger?.LogWarning("AGY quota archive load failed: {Type}", ex.GetType().Name); }
    }

    public AntigravitySavedQuota? Latest { get { lock (_gate) return _latest; } }

    public void Remember(SourceSnapshot snapshot, DateTimeOffset now)
    {
        if (!snapshot.Enabled || snapshot.Error is not null || snapshot.Key.Domain != MonitoringDomain.Subscription ||
            snapshot.Key.Provider != "antigravity" || !IsSource(snapshot.Key.Subject) ||
            snapshot.LastSuccess is not SubscriptionObservation quota ||
            now - quota.ObservedAt > TimeSpan.FromMinutes(10)) return;
        var value = Normalize(snapshot.Key.Subject, quota.ObservedAt, quota.Quotas, now);
        if (value is null) return;
        lock (_gate)
        {
            if (_latest is { } previous && previous.ObservedAt >= value.ObservedAt) return;
            _latest = value;
            if (_path is null) return;
            string? temp = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
                if (File.Exists(_path) && File.GetAttributes(_path).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Linked quota archive unsupported.");
                temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, value);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, _path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            { _logger?.LogWarning("AGY quota archive save failed: {Type}", ex.GetType().Name); }
            finally
            {
                if (temp is not null)
                    try { File.Delete(temp); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static bool IsSource(string source) => source is "headless" or "statusline" or "current-cli" or "island-cache";
    private static AntigravitySavedQuota? Normalize(string source, DateTimeOffset at,
        ImmutableArray<QuotaWindow> windows, DateTimeOffset now)
    {
        if (at == default || at > now || windows.IsDefaultOrEmpty || windows.Length > 64) return null;
        var result = ImmutableArray.CreateBuilder<QuotaWindow>();
        foreach (var hours in new[] { 168, 5 })
        {
            var duration = TimeSpan.FromHours(hours);
            var matches = windows.Where(w => w is not null && w.LimitId == "gemini" && w.Duration == duration).ToArray();
            if (matches.Length != 1 || matches[0].UsedPercent is not { } used ||
                !double.IsFinite(used) || used is < 0 or > 100) continue;
            var w = matches[0];
            if (w.ResetsAt is { } reset && reset <= at) continue;
            result.Add(new(hours == 5 ? "Gemini 5h" : "Gemini weekly", used, w.ResetsAt)
            { Duration = duration, LimitId = "gemini", Slot = hours == 5 ? "five_hour" : "weekly" });
        }
        return result.Count == 0 ? null : new(1, source, at, result.ToImmutable());
    }
}
