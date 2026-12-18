using System.Collections.Immutable;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Service;

/// <summary>Last observed Gemini quota, never an account credential or a confirmed current balance.</summary>
public sealed record AntigravitySavedQuota(int Version, string SourceId, DateTimeOffset ObservedAt,
    ImmutableArray<QuotaWindow> Windows);

public sealed record SavedQuotaWindow(string SourceId, DateTimeOffset ObservedAt, QuotaWindow Window);

/// <summary>Unbound samples, indexed by source and window. Never combine them into a live balance.</summary>
public sealed class AntigravityQuotaArchive
{
    private const int MaxBytes = 16384;
    private readonly string? _path;
    private readonly object _gate = new();
    private readonly ILogger<AntigravityQuotaArchive>? _logger;
    private ImmutableArray<SavedQuotaWindow> _windows = [];
    private sealed record DiskArchive(int Version, ImmutableArray<SavedQuotaWindow> Samples);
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
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("Version", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var schema)) return;
            var now = clock.GetUtcNow();
            if (schema == 1 && JsonSerializer.Deserialize<AntigravitySavedQuota>(bytes) is { } legacy)
                Add(legacy.SourceId, legacy.ObservedAt, legacy.Windows, now);
            else if (schema == 2 && JsonSerializer.Deserialize<DiskArchive>(bytes) is { Samples.IsDefaultOrEmpty: false } stored &&
                stored.Samples.Length <= 8)
                foreach (var sample in stored.Samples)
                    if (sample is { Window: not null })
                        Add(sample.SourceId, sample.ObservedAt, [sample.Window], now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        { _logger?.LogWarning("AGY quota archive load failed: {Type}", ex.GetType().Name); }
    }

    public ImmutableArray<SavedQuotaWindow> Windows { get { lock (_gate) return _windows; } }

    // Compatibility projection for clients which don't read the individual observations.
    public AntigravitySavedQuota? Latest
    {
        get
        {
            var samples = Windows;
            if (samples.IsDefaultOrEmpty) return null;
            var latest = samples.OrderByDescending(s => s.ObservedAt).First();
            return new(1, latest.SourceId, latest.ObservedAt, samples
                .Where(s => s.SourceId == latest.SourceId && s.ObservedAt == latest.ObservedAt)
                .OrderByDescending(s => s.Window.Duration).Select(s => s.Window).ToImmutableArray());
        }
    }

    public void Remember(SourceSnapshot snapshot, DateTimeOffset now)
    {
        if (!snapshot.Enabled || snapshot.Error is not null || snapshot.Key.Domain != MonitoringDomain.Subscription ||
            snapshot.Key.Provider != "antigravity" || !IsSource(snapshot.Key.Subject) ||
            snapshot.LastSuccess is not SubscriptionObservation quota ||
            now - quota.ObservedAt > TimeSpan.FromMinutes(10)) return;
        lock (_gate)
        {
            if (!Add(snapshot.Key.Subject, quota.ObservedAt, quota.Quotas, now) || _path is null) return;
            string? temp = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
                if (File.Exists(_path) && File.GetAttributes(_path).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Linked quota archive unsupported.");
                temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, new DiskArchive(2, _windows));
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

    private bool Add(string source, DateTimeOffset at, ImmutableArray<QuotaWindow> windows, DateTimeOffset now)
    {
        if (!IsSource(source) || Normalize(source, at, windows, now) is not { } observation) return false;
        var changed = false;
        foreach (var window in observation.Windows)
        {
            var prior = _windows.FirstOrDefault(s => s.SourceId == source && s.Window.Duration == window.Duration);
            if (prior is not null && prior.ObservedAt >= at) continue;
            if (prior is not null) _windows = _windows.Remove(prior);
            _windows = _windows.Add(new(source, at, window));
            changed = true;
        }
        return changed;
    }

    internal static bool IsSource(string source) => source is "headless" or "statusline" or "current-cli" or "island-cache";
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
