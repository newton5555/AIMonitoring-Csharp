using System.Text;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Qoder;

public sealed class QoderCliNotInstalledException() : IOException("Independent Qoder CLI not installed.");
public sealed class QoderCliAuthRequiredException() : IOException("Qoder CLI login required.");
public sealed class QoderCliAuthExpiredException() : IOException("Qoder CLI login expired.");
public sealed class QoderCliProtocolException() : IOException("Qoder CLI daemon protocol unsupported.");
public sealed class QoderCliCapabilityException() : IOException("Qoder CLI account query capability unavailable.");
public sealed class QoderCliQueryException() : IOException("Qoder CLI quota query failed.");

public sealed class QoderCliQuotaClient(string executable, TimeProvider? clock = null, string edition = "global")
{
    public async Task<SubscriptionObservation> ReadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            await using var transport = new QoderDaemonTransport(executable, edition);
            var init = await transport.RequestAsync("initialize", new()
            {
                ["daemon_protocol_version"] = 2,
                ["sdk_version"] = "1.0.61",
                ["capabilities"] = new[] { "multi_session_v2" },
                ["auth"] = new { type = "qodercli" }
            }, timeout.Token).ConfigureAwait(false);
            if (!init.TryGetProperty("daemon_protocol_version", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var v) || v != 2)
                throw new QoderCliProtocolException();
            if (!init.TryGetProperty("capabilities", out var capabilities) || capabilities.ValueKind != JsonValueKind.Array ||
                !capabilities.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "multi_session_v2") ||
                !capabilities.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "daemon_queries_v1"))
                throw new QoderCliCapabilityException();
            var reply = await transport.RequestAsync("get_usage_info", null, timeout.Token).ConfigureAwait(false);
            if (!reply.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object ||
                !usage.TryGetProperty("usageType", out var usageType) || usageType.ValueKind != JsonValueKind.String ||
                !string.Equals(usageType.GetString(), "credits", StringComparison.OrdinalIgnoreCase))
                throw new QoderCliQueryException();
            var quota = QoderQuotaParser.Parse(Encoding.UTF8.GetBytes(reply.GetRawText()), QoderPercentageFormat.Points, edition)
                ?? throw new QoderCliQueryException();
            ct.ThrowIfCancellationRequested();
            return new SubscriptionObservation((clock ?? TimeProvider.System).GetUtcNow(), quota.Plan, [], null, null)
            { CreditQuota = quota };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { throw new QoderCliQueryException(); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or System.ComponentModel.Win32Exception)
        { throw new QoderCliQueryException(); }
    }
}
