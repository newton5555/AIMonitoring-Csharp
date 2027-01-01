using AIMonitoring.Core;
using AIMonitoring.Subscriptions.Antigravity;

namespace AIMonitoring.Service;

public sealed record AntigravityQuotaAttempt(DateTimeOffset StartedAt, string Status);

/// <summary>Single flight shared by manual and opt-in automatic quota checks.</summary>
public sealed class AntigravityQuotaRefresh(IMonitoringSource query, TimeProvider clock,
    Func<CancellationToken, Task<bool>>? canReachProvider, bool enabled = true,
    CancellationToken applicationStopping = default, ILogger<AntigravityQuotaRefresh>? logger = null, AntigravityQuotaArchive? archive = null, string? pauseFile = null)
{
    private static readonly HttpClient Connectivity = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };
    private readonly object _gate = new();
    private long? _lastStart;
    private SourceSnapshot? _latest;
    private AntigravityQuotaAttempt? _attempt = pauseFile != null && File.Exists(pauseFile)
        ? new(clock.GetUtcNow(), "paused") : null;
    private bool _paused = pauseFile != null && File.Exists(pauseFile);
    private int _failures;

    public SourceSnapshot? Latest => Volatile.Read(ref _latest);
    public AntigravityQuotaAttempt? Attempt => Volatile.Read(ref _attempt);

    public bool AutomaticAllowed => enabled && !Volatile.Read(ref _paused) &&
        Attempt?.Status is not ("cli-not-installed" or "cli-version-unsupported" or "pending");

    public void TryAutomatic()
    {
        lock (_gate)
        {
            if (!AutomaticAllowed) return;
            var interval = TimeSpan.FromMinutes(3 * (1 << Math.Min(Volatile.Read(ref _failures), 3)));
            if (_lastStart is { } last && clock.GetElapsedTime(last) < interval) return;
            BeginRefresh();
        }
    }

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
            applicationStopping.ThrowIfCancellationRequested();
            var reachable = canReachProvider == null || await canReachProvider(applicationStopping);
            applicationStopping.ThrowIfCancellationRequested();
            if (!reachable) status = "preflight-unconfirmed";
            else if (await query.CollectAsync(applicationStopping) is SubscriptionObservation quota &&
                quota.Quotas.Any(w => w.UsedPercent is not null))
            {
                applicationStopping.ThrowIfCancellationRequested();
                var snapshot = new SourceSnapshot(query.Key, quota, attempt.StartedAt, null, (Latest?.Version ?? 0) + 1);
                archive?.Remember(snapshot, clock.GetUtcNow());
                Volatile.Write(ref _latest, snapshot);
                status = "updated";
            }
            else status = "no-quota";
        }
        catch (GeminiLegacyPreflightException) { status = "preflight-unconfirmed"; }
        catch (GeminiHeadlessTimeoutException) { status = "query-timeout"; }
        catch (GeminiHeadlessFormatException) { status = "format-incompatible"; }
        catch (GeminiVerificationRequiredException) { status = "verification-required"; }
        catch (GeminiQuotaAuthorizationRequiredException) { status = "authorization-required"; }
        catch (GeminiHeadlessNotInstalledException) { status = "cli-not-installed"; }
        catch (GeminiHeadlessUnsupportedVersionException) { status = "cli-version-unsupported"; }
        catch (PlatformNotSupportedException) { status = "unavailable"; }
        catch (OperationCanceledException) when (applicationStopping.IsCancellationRequested) { status = "unavailable"; }
        catch (Exception error)
        {
            logger?.LogWarning("AGY quota query failed: {ErrorType}.", error.GetType().Name);
            status = "query-failed";
        }
        Volatile.Write(ref _failures, status == "updated" ? 0 : Math.Min(_failures + 1, 3));
        if (status is "verification-required" or "authorization-required" or "updated")
        {
            bool pause = status != "updated";
            Volatile.Write(ref _paused, pause);
            if (pauseFile != null)
            {
                try
                {
                    if (pause && !File.Exists(pauseFile)) File.Open(pauseFile, FileMode.CreateNew, FileAccess.Write).Dispose();
                    if (!pause && File.Exists(pauseFile)) File.Delete(pauseFile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { logger?.LogWarning("AGY pause state not persisted ({Type}).", ex.GetType().Name); }
            }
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
