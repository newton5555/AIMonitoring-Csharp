using System.Collections.Immutable;
using AIMonitoring.Core;
using AIMonitoring.Sdk;

namespace AIMonitoring.Service;

public sealed record SourceHealth(string State, DateTimeOffset? ObservedAt, DateTimeOffset? LastAttempt,
    DateTimeOffset? NextRefreshAt, int ConsecutiveFailures);
public sealed record TokenTotalView(long? TotalTokens);

/// <summary>Wire projection of existing local-calendar statistics. Week is the additive V7 field;
/// unknown or incomplete coverage never masquerades as a confirmed zero.</summary>
public sealed record AgentStatisticsView(DateTimeOffset? AsOf, string? TimeZoneId, DateOnly? LocalDate,
    ConsumptionPeriod? Today, ConsumptionPeriod? Yesterday, ConsumptionPeriod? WeekToDate,
    ConsumptionPeriod? LastMinute, ConsumptionPeriod? LastFiveMinutes, ConsumptionPeriod? LastHour,
    bool? ConsistentRead, double? RecentTokensPerSecond, TokenTotalView Week)
{
    public TokenTotalView Month { get; init; } = new(null);
    public TokenTotalView Year { get; init; } = new(null);

    public static AgentStatisticsView From(LocalConsumptionStatistics? stats, bool completeWeek)
    {
        long? week = null;
        if (completeWeek && stats is not null)
        {
            try { var total = stats.LastSevenCalendarDays?.TotalTokens; if (total >= 0) week = total; }
            catch (OverflowException) { }
        }
        // A bounded or failed scan cannot establish a genuine zero. Keep recorded nonzero totals
        // visible, but report an empty daily period as unknown until scan coverage is complete.
        var today = stats?.Today;
        if (!completeWeek && today?.TotalTokens == 0) today = null;
        return new(stats?.AsOf, stats?.TimeZoneId, stats?.LocalDate, today, stats?.Yesterday, stats?.WeekToDate,
            stats?.LastMinute, stats?.LastFiveMinutes, stats?.LastHour, stats?.ConsistentRead,
            stats?.RecentTokensPerSecond, new(week))
        {
            Month = CalendarTotal(stats?.MonthToDate, completeWeek && stats?.ConsistentRead == true),
            Year = CalendarTotal(stats?.YearToDate, completeWeek && stats?.ConsistentRead == true)
        };
    }

    private static TokenTotalView CalendarTotal(ConsumptionPeriod? period, bool zeroVerified)
    {
        try
        {
            var total = period?.TotalTokens;
            if (total > 0 || (total == 0 && zeroVerified)) return new(total);
        }
        catch (OverflowException) { }
        return new(null);
    }
}

public sealed record AgentView(string Provider, SessionActivity Activity, int? SessionCount, int? WorkingCount, int? NeedsUserCount,
    SourceHealth Sessions, SourceHealth Consumption, AgentCollectionCoverage? Coverage,
    ConsumptionTotals? RecordedLifetime, AgentStatisticsView Statistics, string? StatisticsError)
{
    public AgentCreditUsage? CreditUsage { get; init; }
    public string? QoderEdition { get; init; }
}
public sealed record QuotaWindowView(string Name, string? LimitId, string? Slot, double? UsedPercent,
    double? RemainingPercent, DateTimeOffset? ResetsAt, double? DurationSeconds)
{
    public static QuotaWindowView From(QuotaWindow window) => new(window.Name, window.LimitId, window.Slot,
        window.UsedPercent, window.UsedPercent is { } used && double.IsFinite(used) && used is >= 0 and <= 100 ? 100 - used : null,
        window.ResetsAt, window.Duration?.TotalSeconds);
}
public sealed record AccountTokenUsageView(long? TodayTokens, long? RecentSevenTokens,
    DateOnly? LastReportedDate, int ReportedDays)
{
    public static AccountTokenUsageView? From(ImmutableArray<AccountTokenDay>? days, DateOnly today)
    {
        if (days is not { } values || values.IsDefault) return null;
        var reported = values.Where(d => d.Date <= today).ToArray();
        var recent = reported.Where(d => d.Date >= today.AddDays(-6)).ToArray();
        long? sum = null;
        try { if (recent.Length != 0) sum = recent.Sum(d => d.Tokens); }
        catch (OverflowException) { }
        return new(reported.SingleOrDefault(d => d.Date == today)?.Tokens, sum,
            reported.Length == 0 ? null : reported.Max(d => d.Date), recent.Length);
    }
}
public sealed record QuotaView(string Provider, string SourceId, bool AccountVerified, SourceHealth Health,
    string? Plan, ImmutableArray<QuotaWindowView> Windows, SubscriptionCredits? Credits, bool? OrdinaryUsageAllowed,
    long? AvailableResetCredits)
{
    public AccountTokenUsageView? AccountTokenUsage { get; init; }
    public CreditAccountQuota? CreditQuota { get; init; }
    public CreditAccountQuota? LastCreditQuota { get; init; }
    public string? FailureCode { get; init; }
}
public sealed record MonitoringFrame(int ProtocolVersion, DateTimeOffset GeneratedAt, ImmutableArray<AgentView> Agents,
    ImmutableArray<QuotaView> Quotas)
{
    public AntigravityQuotaAttempt? AntigravityRefresh { get; init; }
    public QuotaView? AntigravityLastQuota { get; init; }
}

/// <summary>Projects local snapshots into a bounded privacy-minimized API view. No project paths, session IDs,
/// raw transcripts, executable paths or credentials. Quota accounts are not attached to local token totals.</summary>
public sealed class SnapshotPublisher(IMonitoringReader reader, ConsumptionStatistics statistics,
    LocalMonitoringOptions options, TimeProvider clock, ILogger<SnapshotPublisher>? logger = null,
    AntigravityQuotaRefresh? antigravity = null, AntigravityQuotaArchive? agyArchive = null) : BackgroundService
{
    private MonitoringFrame? _latest;
    public MonitoringFrame? Latest => Volatile.Read(ref _latest);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lastReport = DateTimeOffset.MinValue;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var now = clock.GetUtcNow();
                var frame = Build(reader.Read(), now, stoppingToken);
                var first = Latest is null;
                Volatile.Write(ref _latest, frame);
                if (first)
                    logger?.LogInformation("First snapshot published: agents={Agents}, quota sources={Quotas}.",
                        frame.Agents.Length, frame.Quotas.Length);
                if (logger?.IsEnabled(LogLevel.Debug) == true && now - lastReport >= TimeSpan.FromSeconds(30))
                {
                    lastReport = now;
                    foreach (var agent in frame.Agents)
                        logger.LogDebug("Snapshot {Provider}: sessions={SessionHealth}, consumption={ConsumptionHealth}, activity={Activity}, dailyInput={Input}, dailyOutput={Output}, localRecentSevenTokens={RecentSeven}, statisticsError={StatisticsError}.",
                            agent.Provider, agent.Sessions.State, agent.Consumption.State, agent.Activity,
                            agent.Statistics.Today?.Totals.InputTokens, agent.Statistics.Today?.Totals.OutputTokens,
                            agent.Statistics.Week.TotalTokens, agent.StatisticsError);
                    foreach (var quota in frame.Quotas)
                        logger.LogDebug("Snapshot {Provider} quota: health={Health}, account bound={Bound}, windows={Windows}, accountTodayTokens={AccountToday}, accountRecentSevenReportedTokens={AccountSeven}, accountLastReportedDate={AccountDate}.",
                            quota.Provider, quota.Health.State, quota.AccountVerified, quota.Windows.Length,
                            quota.AccountTokenUsage?.TodayTokens, quota.AccountTokenUsage?.RecentSevenTokens,
                            quota.AccountTokenUsage?.LastReportedDate);
                }
                await Task.Delay(TimeSpan.FromSeconds(5), clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            logger?.LogError("Snapshot publisher stopped unexpectedly: {ErrorType}", error.GetType().Name);
            throw;
        }
    }

    public MonitoringFrame Build(ImmutableArray<SourceSnapshot> snapshots, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var manualAttempt = antigravity?.Attempt;
        var agents = ImmutableArray.CreateBuilder<AgentView>();
        var subject = options.Agents.Subject ?? Environment.MachineName;
        foreach (var provider in new[] { "codex", "claude", "antigravity", "qoder" })
        {
            if (!options.Agents.IsEnabled(provider)) continue;
            var key = new SourceKey(MonitoringDomain.Agent, provider, subject);
            var usage = snapshots.FirstOrDefault(s => s.Key == key);
            var sessions = snapshots.FirstOrDefault(s => s.Key == (key with { Subject = subject + "/sessions" }));
            var u = usage?.LastSuccess as AgentObservation;
            var s = sessions?.LastSuccess as AgentObservation;
            LocalConsumptionStatistics? totals = null;
            string? error = null;
            if (u is not null && provider != "qoder")
            {
                try { totals = statistics.ReadWithCalendarTotals(key, now, cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception) { error = "StatisticsUnavailable"; }
            }
            var sessionHealth = Health(sessions, now, TimeSpan.FromMinutes(1));
            var consumptionHealth = Health(usage, now, TimeSpan.FromMinutes(3));
            var completeWeek = consumptionHealth.State == "fresh" && error is null &&
                u?.Coverage is { FailedFiles: 0, DeferredFiles: 0 };
            var activity = sessionHealth.State != "fresh" || s is null ? SessionActivity.Unknown :
                s.Sessions.Any(x => x.Activity == SessionActivity.Working) ? SessionActivity.Working :
                s.Sessions.Any(x => x.Activity == SessionActivity.NeedsUser) ? SessionActivity.NeedsUser :
                s.Sessions.Any(x => x.Activity == SessionActivity.Idle) ||
                (s.Sessions.IsEmpty && s.Coverage is { FailedFiles: 0, DeferredFiles: 0 })
                    ? SessionActivity.Idle : SessionActivity.Unknown;
            if (provider == "qoder" && activity == SessionActivity.Idle &&
                (s?.Coverage is not { DiscoveredFiles: > 0, FailedFiles: 0, DeferredFiles: 0 } ||
                    s.Sessions.Any(x => x.Activity == SessionActivity.Unknown)))
                activity = SessionActivity.Unknown;
            agents.Add(new(provider, activity, s?.Sessions.Length, s?.Sessions.Count(x => x.Activity == SessionActivity.Working),
                s?.Sessions.Count(x => x.Activity == SessionActivity.NeedsUser),
                sessionHealth, consumptionHealth,
                u?.Coverage, u?.RecordedConsumption, AgentStatisticsView.From(totals, completeWeek), error)
            {
                QoderEdition = provider == "qoder" ? options.Agents.QoderEdition : null,
                CreditUsage = consumptionHealth.State == "fresh" ? u?.CreditUsage : null
            });
        }
        var quotas = ImmutableArray.CreateBuilder<QuotaView>();
        if (antigravity?.Latest is { } manual && !snapshots.Any(s => s.Key == manual.Key))
            snapshots = snapshots.Add(manual);
        if (options.Agents.IsEnabled("antigravity") && agyArchive is not null)
            foreach (var candidate in snapshots.Where(s => s.Key.Provider == "antigravity" &&
                s.Key.Domain == MonitoringDomain.Subscription).OrderByDescending(s => s.LastSuccess?.ObservedAt))
                agyArchive.Remember(candidate, now);
        foreach (var snapshot in snapshots.Where(s => s.Key.Domain == MonitoringDomain.Subscription))
        {
            var q = snapshot.LastSuccess as SubscriptionObservation;
            if (snapshot.Key.Provider == "qoder" &&
                (!options.Agents.IsEnabled("qoder") ||
                (q?.CreditQuota is { } cq && cq.Edition != options.Agents.QoderEdition) ||
                (snapshot.Key.Subject.StartsWith("desktop-", StringComparison.Ordinal) &&
                 snapshot.Key.Subject != "desktop-" + options.Agents.QoderEdition))) continue;
            var account = snapshot.Key.Provider == "codex"
                ? options.CodexAccounts?.Accounts.FirstOrDefault(a => a.Enabled && a.AccountKey == snapshot.Key.Subject)
                : null;
            var verified = account is not null && q is not null;
            var maxAge = snapshot.Key.Provider is "claude" or "antigravity" or "qoder" ? TimeSpan.FromMinutes(10) :
                TimeSpan.FromSeconds((account?.IntervalSeconds ?? 300) * 2);
            var health = Health(snapshot, now, maxAge);
            if (snapshot.Key.Provider == "antigravity" && snapshot.Key.Subject == "headless" &&
                manualAttempt is { Status: not ("pending" or "updated") } failed &&
                q is not null && failed.StartedAt >= q.ObservedAt && health.State == "fresh")
                health = health with { State = "stale" };
            if (health.State == "fresh" && q is not null && q.Quotas.Length > 0 &&
                q.Quotas.All(w => w.ResetsAt is { } reset && reset <= now))
                health = health with { State = "stale" };
            quotas.Add(new(snapshot.Key.Provider, snapshot.Key.Subject, verified, health, q?.Plan,
                q?.Quotas.Select(QuotaWindowView.From).ToImmutableArray() ?? [],
                q?.Credits, q?.OrdinaryUsageAllowed, q?.AvailableResetCredits)
            {
                FailureCode = snapshot.Key.Provider == "antigravity" ? snapshot.Error switch
                {
                    "GeminiHeadlessNotInstalledException" => "cli-not-installed",
                    "GeminiHeadlessUnsupportedVersionException" => "cli-version-unsupported",
                    "GeminiHeadlessQueryException" => "headless-query-failed",
                    "GeminiQuotaAuthorizationRequiredException" => "authorization-required",
                    "GeminiQuotaNoListenerException" => "no-listener",
                    "GeminiQuotaEndpointUnavailableException" => "endpoint-unavailable",
                    "GeminiQuotaCacheUnavailableException" => "cache-stale",
                    "GeminiQuotaAmbiguousException" => "ambiguous",
                    _ => null
                } : snapshot.Key.Provider == "qoder" ? snapshot.Error switch
                {
                    "QoderDesktopQuotaUnavailableException" => "desktop-cache-unavailable",
                    "QoderCliNotInstalledException" => "cli-not-installed",
                    "QoderCliAuthRequiredException" => "authorization-required",
                    "QoderCliAuthExpiredException" => "authorization-expired",
                    "QoderCliProtocolException" => "cli-version-unsupported",
                    "QoderCliCapabilityException" => "cli-query-capability-unavailable",
                    null => null,
                    _ => "cli-query-failed"
                } : null,
                CreditQuota = health.State == "fresh" ? q?.CreditQuota : null,
                LastCreditQuota = snapshot.Key.Provider == "qoder" && health.State is "stale" or "failed"
                    ? q?.CreditQuota : null,
                AccountTokenUsage = verified && health.State == "fresh"
                    ? AccountTokenUsageView.From(q?.AccountTokenDays,
                        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, options.ResolveTimeZone()).DateTime))
                    : null
            });
        }
        QuotaView? lastAgy = null;
        if (options.Agents.IsEnabled("antigravity") && agyArchive?.Latest is { } last && last.ObservedAt <= now)
            lastAgy = new("antigravity", last.SourceId, false, new("stale", last.ObservedAt, null, null, 0),
                null, last.Windows.Select(QuotaWindowView.From).ToImmutableArray(), null, null, null);
        return new(1, now, agents.ToImmutable(), quotas.ToImmutable())
        { AntigravityRefresh = manualAttempt, AntigravityLastQuota = lastAgy };
    }

    private static SourceHealth Health(SourceSnapshot? snapshot, DateTimeOffset now, TimeSpan maxAge)
    {
        var at = snapshot?.LastSuccess?.ObservedAt;
        var state = snapshot is null ? "pending" : !snapshot.Enabled ? "disabled" :
            snapshot.Error is not null ? "failed" : at is null ? "pending" :
            at > now || now - at > maxAge ? "stale" : "fresh";
        return new(state, at, snapshot?.LastAttempt, snapshot?.NextRefreshAt, snapshot?.ConsecutiveFailures ?? 0);
    }
}
