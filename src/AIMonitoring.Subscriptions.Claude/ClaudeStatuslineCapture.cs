using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Claude;

public sealed class ClaudeQuotaUnavailableException() : InvalidOperationException("No Claude status-line quota is available.");
public sealed class ClaudeQuotaStaleException() : InvalidOperationException("Claude status-line quota capture is stale.");

/// <summary>Opt-in local exchange file. Stores only documented quota windows and capture time,
/// not the status-line payload, workspace, transcript, session ID, credentials or account details.
/// Each capture replaces the previous one atomically within the same directory.</summary>
public static class ClaudeStatuslineCapture
{
    private const int MaxFileBytes = 64 * 1024;
    public static SubscriptionObservation? Write(string path, JsonElement statusline, DateTimeOffset capturedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var observation = ClaudeStatuslineQuotaParser.Parse(statusline, capturedAt);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, ".aimonitoring-statusline-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", 1);
                writer.WriteString("captured_at", capturedAt.ToUniversalTime());
                writer.WriteStartObject("rate_limits");
                if (observation is not null)
                {
                    foreach (var quota in observation.Quotas)
                    {
                        writer.WriteStartObject(quota.Slot!);
                        if (quota.UsedPercent is { } percent) writer.WriteNumber("used_percentage", percent);
                        if (quota.ResetsAt is { } reset) writer.WriteNumber("resets_at", reset.ToUnixTimeSeconds());
                        writer.WriteEndObject();
                    }
                }
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.Flush();
            }
            File.Move(temp, fullPath, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return observation;
    }

    public static SubscriptionObservation Read(string path, DateTimeOffset now, TimeSpan maxAge,
        CancellationToken cancellationToken = default)
    {
        if (maxAge <= TimeSpan.Zero || maxAge > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(maxAge));
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length is < 1 or > MaxFileBytes)
            throw new InvalidDataException("Invalid status-line capture size.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var v) || v != 1 ||
            !root.TryGetProperty("captured_at", out var captured) || captured.ValueKind != JsonValueKind.String ||
            !captured.TryGetDateTimeOffset(out var at))
            throw new InvalidDataException("Invalid status-line capture.");
        if (at > now || now - at > maxAge) throw new ClaudeQuotaStaleException();
        return ClaudeStatuslineQuotaParser.Parse(root, at) ?? throw new ClaudeQuotaUnavailableException();
    }
}

/// <summary>Unverified local quota feed, deliberately not ISubscriptionSource:
/// it cannot be passed directly to RecordedSubscriptionSource as an account-bound source.
/// A fresh capture is not proof that the service has just refreshed its quota.</summary>
public sealed class ClaudeStatuslineQuotaSource : IMonitoringSource
{
    private readonly string _path;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _maxAge;

    public ClaudeStatuslineQuotaSource(string path, string sourceName = "local", TimeProvider? clock = null,
        TimeSpan? interval = null, TimeSpan? maxAge = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        _clock = clock ?? TimeProvider.System;
        _maxAge = maxAge ?? TimeSpan.FromMinutes(10);
        if (_maxAge <= TimeSpan.Zero || _maxAge > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(maxAge));
        Interval = interval ?? TimeSpan.FromSeconds(30);
        if (Interval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(interval));
        Key = new(MonitoringDomain.Subscription, "claude", "statusline/" + sourceName);
    }

    public SourceKey Key { get; }
    public TimeSpan Interval { get; }
    public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<Observation>(ClaudeStatuslineCapture.Read(_path, _clock.GetUtcNow(), _maxAge, cancellationToken));
}
