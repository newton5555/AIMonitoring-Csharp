using System.Collections.Immutable;
using AIMonitoring.Core;
using AIMonitoring.Sdk;

namespace AIMonitoring.Service;

public sealed record SourceHealth(string State, DateTimeOffset? ObservedAt, DateTimeOffset? LastAttempt,
    DateTimeOffset? NextRefreshAt, int ConsecutiveFailures);
public sealed record AgentView(string Provider, SessionActivity Activity, int? SessionCount, int? WorkingCount, int? NeedsUserCount,
    SourceHealth Sessions, SourceHealth Consumption, AgentCollectionCoverage? Coverage,
    ConsumptionTotals? RecordedLifetime, LocalConsumptionStatistics? Statistics, string? StatisticsError);
public sealed record QuotaWindowView(string Name, string? LimitId, string? Slot, double? UsedPercent,
    double? RemainingPercent, DateTimeOffset? ResetsAt, double? DurationSeconds)
{
    public static QuotaWindowView From(QuotaWindow window) => new(window.Name, window.LimitId, window.Slot,
        window.UsedPercent, window.UsedPercent is { } used && double.IsFinite(used) && used is >= 0 and <= 100 ? 100 - used : null,
        window.ResetsAt, window.Duration?.TotalSeconds);
}
public sealed record QuotaView(string Provider, string SourceId, bool AccountVerified, SourceHealth Health,
    string? Plan, ImmutableArray<QuotaWindowView> Windows, SubscriptionCredits? Credits, bool? OrdinaryUsageAllowed,
    long? AvailableResetCredits);
public sealed record MonitoringFrame(int ProtocolVersion, DateTimeOffset GeneratedAt, ImmutableArray<AgentView> Agents,
    ImmutableArray<QuotaView> Quotas);

/// <summary>Projects local snapshots into a bounded privacy-minimized API view. No project paths, session IDs,
/// raw transcripts, executable paths or credentials. Quota accounts are not attached to local token totals.</summary>
public sealed class SnapshotPublisher(IMonitoringReader reader, ConsumptionStatistics statistics,
    LocalMonitoringOptions options, TimeProvider clock) : BackgroundService
{
    private MonitoringFrame? _latest;
    public MonitoringFrame? Latest => Volatile.Read(ref _latest);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var frame = Build(reader.Read(), clock.GetUtcNow(), stoppingToken);
            Volatile.Write(ref _latest, frame);
            await Task.Delay(TimeSpan.FromSeconds(5), clock, stoppingToken);
        }
    }

    public MonitoringFrame Build(ImmutableArray<SourceSnapshot> snapshots, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var agents = ImmutableArray.CreateBuilder<AgentView>();
        var subject = options.Agents.Subject ?? Environment.MachineName;
        foreach (var provider in new[] { "codex", "claude" })
        {
            if (provider == "codex" ? options.Agents.CodexHome is null : options.Agents.ClaudeHome is null) continue;
            var key = new SourceKey(MonitoringDomain.Agent, provider, subject);
            var usage = snapshots.FirstOrDefault(s => s.Key == key);
            var sessions = snapshots.FirstOrDefault(s => s.Key == (key with { Subject = subject + "/sessions" }));
            var u = usage?.LastSuccess as AgentObservation;
            var s = sessions?.LastSuccess as AgentObservation;
            LocalConsumptionStatistics? totals = null;
            string? error = null;
            if (u is not null)
            {
                try { totals = statistics.Read(key, now, cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception) { error = "StatisticsUnavailable"; }
            }
            var sessionHealth = Health(sessions, now, TimeSpan.FromMinutes(1));
            var activity = sessionHealth.State != "fresh" || s is null ? SessionActivity.Unknown :
                s.Sessions.Any(x => x.Activity == SessionActivity.Working) ? SessionActivity.Working :
                s.Sessions.Any(x => x.Activity == SessionActivity.NeedsUser) ? SessionActivity.NeedsUser :
                s.Sessions.Any(x => x.Activity == SessionActivity.Unknown) ? SessionActivity.Unknown : SessionActivity.Idle;
            agents.Add(new(provider, activity, s?.Sessions.Length, s?.Sessions.Count(x => x.Activity == SessionActivity.Working),
                s?.Sessions.Count(x => x.Activity == SessionActivity.NeedsUser),
                sessionHealth, Health(usage, now, TimeSpan.FromMinutes(3)),
                u?.Coverage, u?.RecordedConsumption, totals, error));
        }
        var quotas = ImmutableArray.CreateBuilder<QuotaView>();
        foreach (var snapshot in snapshots.Where(s => s.Key.Domain == MonitoringDomain.Subscription))
        {
            var q = snapshot.LastSuccess as SubscriptionObservation;
            var account = snapshot.Key.Provider == "codex"
                ? options.CodexAccounts?.Accounts.FirstOrDefault(a => a.Enabled && a.AccountKey == snapshot.Key.Subject)
                : null;
            var verified = account is not null && q is not null;
            var maxAge = snapshot.Key.Provider == "claude" ? TimeSpan.FromMinutes(10) :
                TimeSpan.FromSeconds((account?.IntervalSeconds ?? 300) * 2);
            var health = Health(snapshot, now, maxAge);
            if (health.State == "fresh" && q is not null && q.Quotas.Any(w => w.ResetsAt is { } reset && reset <= now))
                health = health with { State = "stale" };
            quotas.Add(new(snapshot.Key.Provider, snapshot.Key.Subject, verified, health, q?.Plan,
                q?.Quotas.Select(QuotaWindowView.From).ToImmutableArray() ?? [],
                q?.Credits, q?.OrdinaryUsageAllowed, q?.AvailableResetCredits));
        }
        return new(1, now, agents.ToImmutable(), quotas.ToImmutable());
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
