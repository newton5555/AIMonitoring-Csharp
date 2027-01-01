using System.Collections.Immutable;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Runtime;
using AIMonitoring.Sdk;
using AIMonitoring.Service;
using AIMonitoring.Storage;
using AIMonitoring.Subscriptions;
using AIMonitoring.Subscriptions.Claude;
using AIMonitoring.Subscriptions.Codex;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class LocalMonitoringTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-p8-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey Key = new(MonitoringDomain.Agent, "codex", "fixture");
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 30, 0, TimeSpan.Zero);
    private string Db => Path.Combine(_dir, "usage.db");
    private LocalMonitoringOptions Options => new(new(Db, Path.Combine(_dir, "codex"), Path.Combine(_dir, "claude"), "fixture"),
        ClaudeStatuslinePath: Path.Combine(_dir, "capture.json"), TimeZoneId: "UTC");

    [Fact]
    public void UnifiedHostRegistersIndependentSourcesAndSingleRuntime()
    {
        Directory.CreateDirectory(Options.Agents.CodexHome!);
        Directory.CreateDirectory(Options.Agents.ClaudeHome!);
        var exe = Environment.ProcessPath!;
        var opts = Options with
        {
            CodexAccounts = new([new(new string('A', 64), exe, Options.Agents.CodexHome!)]),
            QuotaHistoryPath = Path.Combine(_dir, "quota.db")
        };
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Services.AddAIMonitoringLocalMonitoring(opts);
        using var host = builder.Build();
        var sources = host.Services.GetServices<IMonitoringSource>().ToArray();
        Assert.Equal(6, sources.Length);
        Assert.Equal(6, sources.Select(x => x.Key).Distinct().Count());
        Assert.Equal(4, sources.Count(x => x.Key.Domain == MonitoringDomain.Agent));
        Assert.Single(sources.OfType<RecordedSubscriptionSource>());
        var passive = Assert.Single(sources.OfType<ClaudeStatuslineQuotaSource>());
        Assert.False((IMonitoringSource)passive is ISubscriptionSource);
        Assert.Single(host.Services.GetServices<IHostedService>().OfType<MonitoringRuntime>());
        Assert.Same(host.Services.GetRequiredService<IConsumptionStore>(), host.Services.GetRequiredService<IConsumptionQueryReader>());
        // Do not start this host: the executable is only a fixture for path validation.
    }

    [Fact]
    public void ConfigurationRejectsPathCollisionsAndUnknownJsonFields()
    {
        Assert.Throws<ArgumentException>(() => (Options with { ClaudeStatuslinePath = Db }).Validate());
        Assert.Throws<ArgumentException>(() => (Options with { Agents = Options.Agents with { DatabasePath = "relative.db" } }).Validate());
        Assert.Throws<ArgumentException>(() => (Options with { CodexAccounts = new([new(new string('A', 64), Environment.ProcessPath!, Options.Agents.CodexHome!)]) }).Validate());
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "monitoring.local.json");
        File.WriteAllText(path, """{"agents":{"databasePath":"x"},"unsupported":true}""");
        Assert.Throws<JsonException>(() => LocalMonitoringOptions.Load(path));
    }

    [Theory]
    [InlineData(2026, 4, 5, 25)]
    [InlineData(2026, 10, 4, 23)]
    public void SydneyDayLengthReflectsDstTransitions(int year, int month, int day, int hours)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        var date = new DateOnly(year, month, day);
        var from = ConsumptionStatistics.StartOfDay(date, zone);
        var to = ConsumptionStatistics.StartOfDay(date.AddDays(1), zone);
        Assert.Equal(TimeSpan.FromHours(hours), to - from);
    }

    [Fact]
    public void LocalDayRollingWindowsAndCacheSubsetsUseEventTime()
    {
        var store = new SqliteConsumptionStore(Db);
        var zone = TimeZoneInfo.CreateCustomTimeZone("fixture-plus-eight", TimeSpan.FromHours(8), "fixture", "fixture");
        var midnight = ConsumptionStatistics.StartOfDay(new DateOnly(2026, 11, 30), zone);
        var events = new ConsumptionEvent[]
        {
            new("yesterday", midnight.AddTicks(-1), "s", "m", 5, 2),
            new("today", midnight, "s", "m", 100, 10, 20, 5) { CacheCreationTokens = 30, CacheCreationOneHourTokens = 10 },
            new("five", Now.AddMinutes(-4), "s", "m", 40, 4, 10, 1) { CacheCreationTokens = 0, CacheCreationOneHourTokens = 0 },
            new("minute", Now.AddSeconds(-40), "s", "m", 20, 2, 5, 1) { CacheCreationTokens = 0, CacheCreationOneHourTokens = 0 },
            new("future", Now, "s", "m", 999, 999)
        };
        store.Commit(new(Key, "fixture"), 0, "file", 10, new string('A', 64), events);
        var statistics = new ConsumptionStatistics(store, new FakeTimeProvider(Now), zone);
        var result = statistics.Read(Key);
        Assert.Equal(new DateOnly(2026, 11, 30), result.LocalDate);
        Assert.Equal(midnight, result.Today.FromInclusive);
        Assert.Equal(176L, result.Today.TotalTokens);
        Assert.Equal(7L, result.Yesterday.TotalTokens);
        Assert.Equal(176L, result.WeekToDate.TotalTokens);
        Assert.Equal(183L, result.LastSevenCalendarDays!.TotalTokens);
        Assert.Equal(ConsumptionStatistics.StartOfDay(result.LocalDate.AddDays(-6), zone), result.LastSevenCalendarDays.FromInclusive);
        Assert.Equal(22L, result.LastMinute.TotalTokens);
        Assert.Equal(66L, result.LastFiveMinutes.TotalTokens);
        Assert.Equal(66L, result.LastHour.TotalTokens);
        Assert.Equal(35L, result.Today.Totals.CachedInputTokens);
        Assert.Equal(30L, result.Today.Totals.CacheCreationTokens);
        Assert.Equal(10L, result.Today.Totals.CacheCreationOneHourTokens);
        Assert.Equal(0L, statistics.Read(Key, midnight).Today.TotalTokens);
        Assert.Throws<ArgumentException>(() => statistics.Read(Key with { Domain = MonitoringDomain.Subscription }));
    }

    [Theory]
    [InlineData(SessionActivity.Idle, SessionActivity.Idle)]
    [InlineData(SessionActivity.Unknown, SessionActivity.Unknown)]
    public void SessionAggregationPreservesKnownIdle(SessionActivity other, SessionActivity expected)
    {
        var clock = new FakeTimeProvider(Now);
        var store = new SqliteConsumptionStore(Db);
        var publisher = new SnapshotPublisher(new EmptyReader(), new(store, clock, TimeZoneInfo.Utc), Options, clock);
        var session = new AgentObservation(Now, [new("a", null, SessionActivity.Unknown), new("b", null, other)], null, null);
        var frame = publisher.Build([new(Key with { Subject = "fixture/sessions" }, session, Now, null, 1)], Now);
        Assert.Equal(expected, frame.Agents.Single(a => a.Provider == "codex").Activity);
    }

    [Fact]
    public void ClaudeHistoryDoesNotBecomeLiveWhenStatuslineLosesQuota()
    {
        var clock = new FakeTimeProvider(Now);
        // An explicitly configured Claude quota feed does not require scanning local transcript files.
        var options = Options with { Agents = Options.Agents with { ClaudeHome = null } };
        var publisher = new SnapshotPublisher(new EmptyReader(), new(new SqliteConsumptionStore(Db), clock, TimeZoneInfo.Utc), options, clock);
        var key = new SourceKey(MonitoringDomain.Subscription, "claude", "statusline/local");
        var initial = publisher.Build([], Now);
        Assert.Equal("statusline-waiting", initial.Quotas.Single(q => q.Provider == "claude").FailureCode);
        using var payload = JsonDocument.Parse("""{"rate_limits":{"seven_day":{"used_percentage":31}}}""");
        var sample = ClaudeStatuslineQuotaParser.Parse(payload.RootElement, Now);
        var good = new SourceSnapshot(key, sample, Now, null, 1);
        Assert.Equal("fresh", publisher.Build([good], Now).Quotas.Single(q => q.Provider == "claude").Health.State);

        var failedAt = Now.AddMinutes(2);
        var failed = good with { Error = nameof(ClaudeQuotaUnavailableException), LastAttempt = failedAt };
        var after = publisher.Build([failed], failedAt);
        var quota = after.Quotas.Single(q => q.Provider == "claude");
        Assert.Equal("failed", quota.Health.State);
        Assert.Equal("statusline-no-quota", quota.FailureCode);
        var historical = Assert.Single(after.HistoricalQuotaWindows);
        Assert.Equal(Now, historical.ObservedAt);
        Assert.Equal(69d, historical.Window.RemainingPercent);

        var invalid = publisher.Build([failed with { Error = "InvalidDataException" }], failedAt);
        Assert.Equal("statusline-invalid", invalid.Quotas.Single(q => q.Provider == "claude").FailureCode);
        var stale = publisher.Build([good], Now.AddMinutes(11));
        Assert.Equal("statusline-stale", stale.Quotas.Single(q => q.Provider == "claude").FailureCode);
        Assert.Equal(Now, Assert.Single(stale.HistoricalQuotaWindows).ObservedAt);
    }

    [Theory]
    [InlineData("codex", "current-cli")]
    [InlineData("claude", "statusline/local")]
    public void EmptySiblingDoesNotKeepResetQuotaFresh(string provider, string subject)
    {
        var clock = new FakeTimeProvider(Now);
        using var publisher = new SnapshotPublisher(new EmptyReader(), new(new SqliteConsumptionStore(Db), clock, TimeZoneInfo.Utc), Options, clock);
        var sample = new SubscriptionObservation(Now, null,
            [new("5h", 100, Now.AddMinutes(1)), new("weekly", null, null)], null, null);
        var source = new SourceSnapshot(new(MonitoringDomain.Subscription, provider, subject), sample, Now, null, 1);
        QuotaView Read(DateTimeOffset at) => publisher.Build([source], at).Quotas.Single(q => q.Provider == provider);
        Assert.Equal("fresh", Read(Now).Health.State);
        var expired = Read(Now.AddMinutes(1));
        Assert.Equal("stale", expired.Health.State);
        if (provider == "claude") Assert.Equal("statusline-stale", expired.FailureCode);
        source = source with { LastSuccess = sample with { ObservedAt = Now.AddMinutes(2),
            Quotas = [new("weekly", 0, null)] } };
        Assert.Equal(100d, Read(Now.AddMinutes(2)).Windows.Single().RemainingPercent);
    }

    [Fact]
    public void FreshQuotaDoesNotExposePreResetPercentagesAlongsideLiveWindows()
    {
        var clock = new FakeTimeProvider(Now);
        using var publisher = new SnapshotPublisher(new EmptyReader(), new(new SqliteConsumptionStore(Db), clock, TimeZoneInfo.Utc), Options, clock);
        var reset = Now.AddMinutes(1);
        var weekly = Now.AddMinutes(5);
        using var payload = JsonDocument.Parse($$$"""
            {"rate_limits":{
              "five_hour":{"used_percentage":100,"resets_at":{{{reset.ToUnixTimeSeconds()}}}},
              "seven_day":{"used_percentage":31,"resets_at":{{{weekly.ToUnixTimeSeconds()}}}}
            }}
            """);
        var sample = ClaudeStatuslineQuotaParser.Parse(payload.RootElement, Now)!;
        var source = new SourceSnapshot(new(MonitoringDomain.Subscription, "claude", "statusline/local"), sample, Now, null, 1);
        QuotaView Read(DateTimeOffset at) => publisher.Build([source], at).Quotas.Single(q => q.Provider == "claude");
        Assert.Equal(0d, Read(Now).Windows[0].RemainingPercent);
        var frame = publisher.Build([source], reset);
        var mixed = frame.Quotas.Single(q => q.Provider == "claude");
        Assert.Equal("fresh", mixed.Health.State);
        Assert.Equal(reset, mixed.Windows[0].ResetsAt);
        Assert.Null(mixed.Windows[0].UsedPercent);
        Assert.Null(mixed.Windows[0].RemainingPercent);
        Assert.Equal(69d, mixed.Windows[1].RemainingPercent);
        var json = JsonSerializer.SerializeToElement(frame, JsonSerializerOptions.Web);
        var windows = json.GetProperty("quotas").EnumerateArray()
            .Single(q => q.GetProperty("provider").GetString() == "claude").GetProperty("windows");
        Assert.Equal(JsonValueKind.Null, windows[0].GetProperty("remainingPercent").ValueKind);
        Assert.Equal(69d, windows[1].GetProperty("remainingPercent").GetDouble());
        Assert.Equal(0d, frame.HistoricalQuotaWindows.Single(w => w.Window.Slot == "five_hour").Window.RemainingPercent);
        Assert.Equal("stale", Read(weekly).Health.State);
        source = source with { LastSuccess = sample with { ObservedAt = weekly,
            Quotas = [sample.Quotas[0] with { UsedPercent = 0, ResetsAt = weekly.AddHours(5) }] } };
        Assert.Equal(100d, Read(weekly).Windows[0].RemainingPercent);
    }

    [Fact]
    public void ApiProjectionPreservesUnboundAndStaleQuotasAndOmitsPrivateSessionData()
    {
        var store = new SqliteConsumptionStore(Db);
        var opts = Options with
        {
            CodexAccounts = new([new(new string('A', 64), Environment.ProcessPath!, Options.Agents.CodexHome!)]),
            QuotaHistoryPath = Path.Combine(_dir, "quota.db")
        };
        var clock = new FakeTimeProvider(Now);
        var publisher = new SnapshotPublisher(new EmptyReader(), new(store, clock, TimeZoneInfo.Utc), opts, clock);
        var session = new AgentObservation(Now, [new("private-session", "private-project", SessionActivity.Working)], null, null);
        var usage = new AgentObservation(Now, [], 0, 0) { RecordedConsumption = new(0, 0, 0, null, null), Coverage = new(4, 0, 1) };
        var quota = new SubscriptionObservation(Now, "fixture", [new("weekly", 30, Now.AddDays(1)) { Duration = TimeSpan.FromDays(7) }], null, null);
        var frame = publisher.Build([
            new(Key with { Subject = "fixture/sessions" }, session, Now, null, 1),
            new(Key, usage, Now, null, 1),
            new(new(MonitoringDomain.Subscription, "codex", new string('A', 64)), quota, Now, null, 1),
            new(new(MonitoringDomain.Subscription, "claude", "statusline/local"), quota with { ObservedAt = Now.AddMinutes(-11) }, Now, null, 1)
        ], Now);
        var codex = frame.Agents.Single(a => a.Provider == "codex");
        Assert.Equal(SessionActivity.Working, codex.Activity);
        Assert.Equal(1, codex.SessionCount);
        Assert.Equal(1, codex.Coverage!.DeferredFiles);
        Assert.NotNull(codex.Statistics);
        Assert.Equal(SessionActivity.Unknown, frame.Agents.Single(a => a.Provider == "claude").Activity);
        var bound = frame.Quotas.Single(q => q.Provider == "codex");
        Assert.True(bound.AccountVerified);
        Assert.Equal(70d, Assert.Single(bound.Windows).RemainingPercent);
        var unbound = frame.Quotas.Single(q => q.Provider == "claude");
        Assert.False(unbound.AccountVerified);
        Assert.Equal("stale", unbound.Health.State);
        var json = JsonSerializer.Serialize(frame);
        Assert.DoesNotContain("private-session", json);
        Assert.DoesNotContain("private-project", json);
    }


    [Fact]
    public void WeeklyTokenWireFieldDistinguishesKnownZeroFromUnavailableAndKeepsValidQuotaWindow()
    {
        var store = new SqliteConsumptionStore(Db);
        var clock = new FakeTimeProvider(Now);
        var publisher = new SnapshotPublisher(new EmptyReader(), new(store, clock, TimeZoneInfo.Utc), Options, clock);
        var usage = new AgentObservation(Now, [], 0, 0) { Coverage = new(1, 0, 0) };
        var snapshot = new SourceSnapshot(Key, usage, Now, null, 1);
        AgentStatisticsView Read(SourceSnapshot s) => publisher.Build([s], Now).Agents.Single(a => a.Provider == "codex").Statistics;
        Assert.Equal(0L, Read(snapshot).Week.TotalTokens);
        Assert.Equal(0L, Read(snapshot).Today!.TotalTokens);
        Assert.Null(Read(snapshot with { LastSuccess = usage with { Coverage = new(1, 0, 1) } }).Today);
        Assert.Null(Read(snapshot with { LastSuccess = usage with { Coverage = new(1, 1, 0) } }).Today);
        store.Commit(new(Key, "weekly-fixture"), 0, "file", 10, new string('A', 64),
            [new("week-event", Now.AddMinutes(-10), "s", "m", 100, 25),
             new("prior-week", Now.AddDays(-1), "s", "m", 1000, 500),
             new("outside-window", Now.AddDays(-7), "s", "m", 5000, 1000)]);
        Assert.Equal(1625L, Read(snapshot).Week.TotalTokens);
        Assert.Equal(125L, Read(snapshot).WeekToDate!.TotalTokens);
        Assert.Null(Read(snapshot with { Error = "FixtureFailure" }).Week.TotalTokens);
        Assert.Null(Read(snapshot with { LastSuccess = null }).Week.TotalTokens);
        Assert.Null(Read(snapshot with { LastSuccess = usage with { ObservedAt = Now.AddMinutes(-4) } }).Week.TotalTokens);
        Assert.Null(Read(snapshot with { LastSuccess = usage with { Coverage = new(1, 1, 0) } }).Week.TotalTokens);
        Assert.Null(Read(snapshot with { LastSuccess = usage with { Coverage = new(1, 0, 1) } }).Week.TotalTokens);
        var quota = new SubscriptionObservation(Now, null,
            [new("5h", 20, Now.AddMinutes(-1)) { Duration = TimeSpan.FromHours(5) },
             new("weekly", 30, Now.AddDays(1)) { Duration = TimeSpan.FromDays(7) }], null, null);
        var frame = publisher.Build([snapshot,
            new(new(MonitoringDomain.Subscription, "codex", "current-cli"), quota, Now, null, 1)], Now);
        Assert.Equal("fresh", Assert.Single(frame.Quotas.Where(q => q.Provider == "codex")).Health.State);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(frame, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var agents = json.RootElement.GetProperty("agents");
        var codex = agents.EnumerateArray().Single(a => a.GetProperty("provider").GetString() == "codex");
        var claude = agents.EnumerateArray().Single(a => a.GetProperty("provider").GetString() == "claude");
        Assert.Equal(1625L, codex.GetProperty("statistics").GetProperty("week").GetProperty("totalTokens").GetInt64());
        Assert.Equal(JsonValueKind.Null, claude.GetProperty("statistics").GetProperty("week").GetProperty("totalTokens").ValueKind);
    }

    private sealed class EmptyReader : IMonitoringReader
    {
        public ImmutableArray<SourceSnapshot> Read() => [];
    }
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
