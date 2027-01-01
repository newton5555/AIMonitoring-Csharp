using System.Globalization;
using System.Text;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Qoder;

/// <summary>Reads only the selected desktop client's own account-usage response summaries.
/// The observation time is the original response time, never the poll time.</summary>
public sealed class QoderDesktopQuotaSource : IMonitoringSource
{
    private const int TailBytes = 4 * 1024 * 1024;
    private const string ResponseMarker = "[INFO] [main] [Auth] [AccountUsage] ";
    private const string Summary = "\u7528\u91cf\u54cd\u5e94\u6458\u8981";
    private readonly string _root;
    private readonly TimeProvider _clock;
    private readonly string _edition;

    public QoderDesktopQuotaSource(string logsRoot, TimeProvider? clock = null, string edition = "global")
    {
        if (edition is not ("global" or "cn")) throw new ArgumentException("Invalid Qoder edition.");
        _edition = edition;
        _root = Path.GetFullPath(logsRoot);
        _clock = clock ?? TimeProvider.System;
    }

    public SourceKey Key => new(MonitoringDomain.Subscription, "qoder", _edition == "cn" ? "desktop-cn" : "desktop-global");
    public TimeSpan Interval => TimeSpan.FromSeconds(30);

    public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken = default)
    {
        var root = new DirectoryInfo(_root);
        if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new QoderDesktopQuotaUnavailableException();
        // Do not scan unrelated folders or follow links. A newer process log supersedes older sessions.
        var candidates = root.EnumerateDirectories()
            .Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(d => new FileInfo(Path.Combine(d.FullName, "main.log")))
            .Append(new FileInfo(Path.Combine(root.FullName, "main.log")))
            .Where(f => f.Exists && !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.FullName, StringComparer.Ordinal)
            .Take(1).ToArray();
        if (candidates.Length == 0) throw new QoderDesktopQuotaUnavailableException();

        var current = candidates[0];
        var latest = await ReadLatestAsync(current.FullName, _edition, cancellationToken).ConfigureAwait(false);
        // Qoder rotates main.log at 10 MiB. Only consult its immediate predecessor when
        // the complete current file was scanned and contained no account response.
        if (latest is null && current.Length <= TailBytes)
        {
            var rotated = new FileInfo(Path.Combine(current.DirectoryName!, "main.1.log"));
            if (rotated.Exists && !rotated.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                rotated.LastWriteTimeUtc <= current.LastWriteTimeUtc)
                latest = await ReadLatestAsync(rotated.FullName, _edition, cancellationToken).ConfigureAwait(false);
        }
        if (latest is null || latest.Value.Quota is null || latest.Value.At > _clock.GetUtcNow())
            throw new QoderDesktopQuotaUnavailableException();
        var quota = latest.Value.Quota;
        return new SubscriptionObservation(latest.Value.At, quota.Plan, [], null, null)
        {
            CreditQuota = quota
        };
    }

    private static async Task<(DateTimeOffset At, CreditAccountQuota? Quota)?> ReadLatestAsync(
        string path, string edition, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var length = stream.Length;
        var start = Math.Max(0, length - TailBytes);
        stream.Position = start;
        var bytes = new byte[(int)(length - start)];
        var read = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false,
            cancellationToken).ConfigureAwait(false);
        var from = start == 0 ? 0 : Array.IndexOf(bytes, (byte)'\n', 0, read) + 1;
        if (start != 0 && from == 0) return null;
        var until = read == 0 ? -1 : Array.LastIndexOf(bytes, (byte)'\n', read - 1);
        if (until < from) return null; // a still-being-written line is not a snapshot
        var text = Encoding.UTF8.GetString(bytes, from, until - from + 1);
        (DateTimeOffset At, CreditAccountQuota? Quota)? latest = null;
        foreach (var raw in text.Split('\n'))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = raw.TrimEnd('\r');
            var close = line.IndexOf(']');
            if (close <= 1 || !line.StartsWith('[') ||
                !line.AsSpan(close + 1).StartsWith(" " + ResponseMarker + Summary + " ", StringComparison.Ordinal))
                continue;
            if (!DateTimeOffset.TryParseExact(line.AsSpan(1, close - 1), "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at))
                continue;
            if (latest is not null && at < latest.Value.At) continue;
            var jsonStart = line.IndexOf('{', close + 1);
            if (jsonStart < 0) { latest = (at, null); continue; }
            try
            {
                using var doc = JsonDocument.Parse(line[jsonStart..]);
                var obj = doc.RootElement;
                if (Text(obj, "operation") != "account.getQuotaUsage") continue;
                // Newer unsuccessful/enterprise/other-region responses invalidate an older value.
                latest = (at, null);
                if (!obj.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.Number || !status.TryGetInt32(out var code) || code != 200 ||
                    Text(obj, "environment") != "prod" || Text(obj, "region") != edition ||
                    Text(obj, "displayMode") != "qoder" || !IsBool(obj, "hasQoderUsage", true) ||
                    !IsBool(obj, "hasEnterpriseUsage", false) ||
                    !obj.TryGetProperty("qoderUsage", out var usage) || usage.ValueKind != JsonValueKind.Object ||
                    Text(usage, "usageType") != "credits") continue;
                latest = (at, QoderQuotaParser.Parse(Encoding.UTF8.GetBytes(usage.GetRawText()), QoderPercentageFormat.Fraction, edition));
            }
            // A rejected payload invalidates the prior reading, but later lines may recover.
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { latest = (at, null); }
        }
        return latest;
    }

    private static string? Text(JsonElement obj, string field) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(field, out var v) &&
        v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool IsBool(JsonElement obj, string field, bool expected) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(field, out var v) &&
        v.ValueKind == (expected ? JsonValueKind.True : JsonValueKind.False);
}

public sealed class QoderDesktopQuotaUnavailableException : IOException
{
    public QoderDesktopQuotaUnavailableException() : base("No usable selected-edition desktop quota snapshot.") { }
}
