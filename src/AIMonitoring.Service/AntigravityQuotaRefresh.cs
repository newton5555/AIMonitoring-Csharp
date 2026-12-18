using AIMonitoring.Core;
using AIMonitoring.Subscriptions.Antigravity;

namespace AIMonitoring.Service;

public sealed record AntigravityQuotaAttempt(DateTimeOffset StartedAt, string Status);

/// <summary>Runs one explicit quota query. This service is never registered as a scheduled monitoring source.</summary>
public sealed class AntigravityQuotaRefresh(IMonitoringSource query, TimeProvider clock,
    Func<CancellationToken, Task<bool>> canReachProvider, bool enabled = true,
    CancellationToken applicationStopping = default, ILogger<AntigravityQuotaRefresh>? logger = null, AntigravityQuotaArchive? archive = null)
{
    private static readonly HttpClient Connectivity = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };
    private readonly object _gate = new();
    private long? _lastStart;
    private SourceSnapshot? _latest;
    private AntigravityQuotaAttempt? _attempt;

    public SourceSnapshot? Latest => Volatile.Read(ref _latest);
    public AntigravityQuotaAttempt? Attempt => Volatile.Read(ref _attempt);

    public AntigravityQuotaAttempt BeginRefresh()
    {
        var startedAt = clock.GetUtcNow();
        if (!enabled || applicationStopping.IsCancellationRequested) return new(startedAt, "unavailable");
        lock (_gate)
        {
            if (Attempt is { } previous && (previous.Status == "pending" ||
                (_lastStart is { } last && clock.GetElapsedTime(last) < TimeSpan.FromSeconds(30))))
                return previous;

            var attempt = new AntigravityQuotaAttempt(startedAt, "pending");
            _lastStart = clock.GetTimestamp();
            Volatile.Write(ref _attempt, attempt);
            _ = Task.Run(() => QueryAsync(attempt));
            return attempt;
        }
    }

    private async Task QueryAsync(AntigravityQuotaAttempt attempt)
    {
        string status;
        try
        {
            if (!await canReachProvider(applicationStopping)) status = "preflight-unconfirmed";
            else if (await query.CollectAsync(applicationStopping) is SubscriptionObservation quota &&
                quota.Quotas.Any(w => w.UsedPercent is not null))
            {
                var snapshot = new SourceSnapshot(query.Key, quota, attempt.StartedAt, null, (Latest?.Version ?? 0) + 1);
                archive?.Remember(snapshot, clock.GetUtcNow());
                Volatile.Write(ref _latest, snapshot);
                status = "updated";
            }
            else status = "no-quota";
        }
        catch (GeminiHeadlessTimeoutException) { status = "query-timeout"; }
        catch (GeminiHeadlessFormatException) { status = "format-incompatible"; }
        catch (GeminiQuotaAuthorizationRequiredException) { status = "authorization-required"; }
        catch (GeminiHeadlessNotInstalledException) { status = "cli-not-installed"; }
        catch (GeminiHeadlessUnsupportedVersionException) { status = "cli-version-unsupported"; }
        catch (PlatformNotSupportedException) { status = "unavailable"; }
        catch (OperationCanceledException) when (applicationStopping.IsCancellationRequested) { status = "unavailable"; }
        catch (Exception error)
        {
            logger?.LogWarning("Manual AGY quota query failed: {ErrorType}.", error.GetType().Name);
            status = "query-failed";
        }
        Volatile.Write(ref _attempt, attempt with { Status = status });
    }

    internal static async Task<bool> CanReachProviderAsync(CancellationToken cancellationToken)
    {
        // Use the provider's public site to avoid launching the CLI when the network is unreachable.
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, "https://antigravity.google/");
            using var response = await Connectivity.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return (int)response.StatusCode is >= 200 and < 400;
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }
}
