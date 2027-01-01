using System.Collections.Immutable;
using AIMonitoring.Core;
using AIMonitoring.Service;
using AIMonitoring.Subscriptions.Antigravity;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class AntigravityQuotaArchiveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "agy-archive-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void ReloadPreservesOriginalTimeAndValuesAfterReset()
    {
        var at = DateTimeOffset.Parse("2026-12-03T00:00:00Z");
        var clock = new FakeTimeProvider(at);
        var path = Path.Combine(_dir, "quota.json");
        var archive = new AntigravityQuotaArchive(path, clock);
        archive.Remember(Snapshot(at, "headless", 25, 100), at);
        Assert.True(File.Exists(path));
        clock.Advance(TimeSpan.FromDays(2));
        var restored = new AntigravityQuotaArchive(path, clock);
        Assert.Equal(at, restored.Latest?.ObservedAt);
        Assert.Equal(25d, restored.Latest?.Windows[0].UsedPercent);
        Assert.Equal(100d, restored.Latest?.Windows[1].UsedPercent);
        Assert.Equal(at.AddHours(1), restored.Latest?.Windows[1].ResetsAt);
        Assert.Equal("headless", restored.Latest?.SourceId);
    }

    [Fact]
    public void NewerPassiveCaptureWinsButOldFailuresCannotEraseIt()
    {
        var at = DateTimeOffset.Parse("2026-12-03T00:00:00Z");
        var clock = new FakeTimeProvider(at);
        var path = Path.Combine(_dir, "quota.json");
        var archive = new AntigravityQuotaArchive(path, clock);
        archive.Remember(Snapshot(at, "headless", 25, 50), at);
        clock.Advance(TimeSpan.FromMinutes(2));
        var now = clock.GetUtcNow();
        archive.Remember(Snapshot(now, "statusline", 40, 60), now);
        archive.Remember(Snapshot(at, "headless", 25, 50), now);
        archive.Remember(Snapshot(now.AddSeconds(1), "headless", 1, 1), now);
        archive.Remember(Snapshot(now, "headless", 1, 1) with { Error = "offline" }, now);
        Assert.Equal("statusline", archive.Latest?.SourceId);
        Assert.Equal(now, archive.Latest?.ObservedAt);
        Assert.Equal(40d, archive.Latest?.Windows[0].UsedPercent);
        var restored = new AntigravityQuotaArchive(path, clock);
        Assert.Equal("statusline", restored.Latest?.SourceId);
        Assert.Equal(60d, restored.Latest?.Windows[1].UsedPercent);
    }

    [Fact]
    public void PartialAndEmptySamplesKeepEachOriginalWindowAndSourceAcrossRestart()
    {
        var at = DateTimeOffset.Parse("2026-12-03T00:00:00Z");
        var clock = new FakeTimeProvider(at);
        var path = Path.Combine(_dir, "quota.json");
        var archive = new AntigravityQuotaArchive(path, clock);
        archive.Remember(Snapshot(at, "headless", 25, 50), at);
        clock.Advance(TimeSpan.FromMinutes(2));
        var now = clock.GetUtcNow();
        var next = Snapshot(now, "statusline", 0, 35);
        var observation = (SubscriptionObservation)next.LastSuccess!;
        archive.Remember(next with { LastSuccess = observation with { Quotas = [observation.Quotas[1]] } }, now);
        archive.Remember(next with { LastSuccess = observation with { Quotas = [] } }, now);
        var restored = new AntigravityQuotaArchive(path, clock);
        Assert.Equal(3, restored.Windows.Length);
        Assert.Contains(restored.Windows, w => w.SourceId == "headless" && w.ObservedAt == at &&
            w.Window.Duration == TimeSpan.FromDays(7) && w.Window.UsedPercent == 25);
        Assert.Contains(restored.Windows, w => w.SourceId == "statusline" && w.ObservedAt == now &&
            w.Window.Duration == TimeSpan.FromHours(5) && w.Window.UsedPercent == 35);
        Assert.Single(restored.Latest!.Windows);
    }

    [Theory]
    [InlineData("query-timeout")]
    [InlineData("format-incompatible")]
    [InlineData("verification-required")]
    [InlineData("authorization-required")]
    [InlineData("query-failed")]
    public async Task ManualFailureKindsAreDistinct(string expected)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-03T00:00:00Z"));
        Exception exception = expected switch
        {
            "query-timeout" => new GeminiHeadlessTimeoutException(),
            "format-incompatible" => new GeminiHeadlessFormatException(),
            "verification-required" => new GeminiVerificationRequiredException(),
            "authorization-required" => new GeminiQuotaAuthorizationRequiredException(),
            _ => new GeminiHeadlessQueryException()
        };
        var refresh = new AntigravityQuotaRefresh(new FakeQuery(clock, exception), clock, _ => Task.FromResult(true));
        refresh.BeginRefresh();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (refresh.Attempt?.Status == "pending") await Task.Delay(10, timeout.Token);
        Assert.Equal(expected, refresh.Attempt?.Status);
        Assert.Equal(expected is not ("authorization-required" or "verification-required"), refresh.AutomaticAllowed);
    }

    [Fact]
    public void CorruptOrUntrustedFilesDoNotBecomeQuotas()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "quota.json");
        File.WriteAllText(path, "{not-json");
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        Assert.Null(new AntigravityQuotaArchive(path, clock).Latest);
        File.WriteAllText(path, new string('x', 20000));
        Assert.Null(new AntigravityQuotaArchive(path, clock).Latest);
    }

    [Fact]
    public async Task ConcurrentRefreshSharesPreflightAndShutdownPreventsCliLaunch()
    {
        using var stopping = new CancellationTokenSource();
        var clock = new FakeTimeProvider();
        var query = new FakeQuery(clock);
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var refresh = new AntigravityQuotaRefresh(query, clock, _ =>
        {
            Interlocked.Increment(ref calls);
            return ready.Task;
        }, applicationStopping: stopping.Token);
        Parallel.For(0, 32, i =>
        {
            if (i % 2 == 0) refresh.TryAutomatic();
            else refresh.BeginRefresh();
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (Volatile.Read(ref calls) == 0) await Task.Delay(10, timeout.Token);
        stopping.Cancel();
        ready.SetResult(true);
        while (refresh.Attempt?.Status == "pending") await Task.Delay(10, timeout.Token);
        Assert.Equal(1, calls);
        Assert.Equal(0, query.Calls);
        Assert.Equal("unavailable", refresh.Attempt?.Status);
        Assert.Null(refresh.Latest);
    }

    [Fact]
    public async Task ManualOfflineAttemptDoesNotLaunchCliOrEraseArchive()
    {
        var at = DateTimeOffset.Parse("2026-12-03T00:00:00Z");
        var clock = new FakeTimeProvider(at);
        var path = Path.Combine(_dir, "quota.json");
        var archive = new AntigravityQuotaArchive(path, clock);
        var query = new FakeQuery(clock);
        bool online = true;
        var refresh = new AntigravityQuotaRefresh(query, clock, _ => Task.FromResult(online), archive: archive);
        Assert.Null(refresh.Attempt);
        Assert.Equal(0, query.Calls);
        refresh.BeginRefresh();
        await Wait();
        Assert.Equal("updated", refresh.Attempt?.Status);
        Assert.Equal(1, query.Calls);
        Assert.True(File.Exists(path));
        clock.Advance(TimeSpan.FromMinutes(11));
        online = false;
        refresh.BeginRefresh();
        await Wait();
        Assert.Equal("preflight-unconfirmed", refresh.Attempt?.Status);
        Assert.Equal(1, query.Calls);
        Assert.Equal(at, new AntigravityQuotaArchive(path, clock).Latest?.ObservedAt);

        async Task Wait()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (refresh.Attempt?.Status == "pending") await Task.Delay(10, timeout.Token);
        }
    }

    [Fact]
    public async Task AutomaticQueriesPauseAcrossRestartsAndRecoverOnlyAfterSuccess()
    {
        Directory.CreateDirectory(_dir);
        var marker = Path.Combine(_dir, "paused");
        var clock = new FakeTimeProvider();
        var denied = new FakeQuery(clock, new GeminiVerificationRequiredException());
        var first = new AntigravityQuotaRefresh(denied, clock, _ => Task.FromResult(true), pauseFile: marker);
        first.TryAutomatic();
        await Wait(first);
        Assert.True(File.Exists(marker));
        clock.Advance(TimeSpan.FromHours(1));
        first.TryAutomatic();
        Assert.Equal(1, denied.Calls);
        var query = new FakeQuery(clock);
        var online = false;
        var next = new AntigravityQuotaRefresh(query, clock, _ => Task.FromResult(online), pauseFile: marker);
        next.TryAutomatic();
        Assert.Equal("paused", next.Attempt?.Status);
        next.BeginRefresh();
        await Wait(next);
        Assert.False(next.AutomaticAllowed);
        Assert.True(File.Exists(marker));
        online = true;
        clock.Advance(TimeSpan.FromMinutes(1));
        next.BeginRefresh();
        await Wait(next);
        Assert.True(next.AutomaticAllowed);
        Assert.False(File.Exists(marker));
        next.TryAutomatic();
        Assert.Equal(1, query.Calls);
        clock.Advance(TimeSpan.FromMinutes(3));
        next.TryAutomatic();
        await Wait(next);
        Assert.Equal(2, query.Calls);

        static async Task Wait(AntigravityQuotaRefresh refresh)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (refresh.Attempt?.Status == "pending") await Task.Delay(10, timeout.Token);
        }
    }

    private static SourceSnapshot Snapshot(DateTimeOffset at, string source, double weekly, double five) =>
        new(new(MonitoringDomain.Subscription, "antigravity", source),
            new SubscriptionObservation(at, null,
                ImmutableArray.Create(
                    new QuotaWindow("Gemini weekly", weekly, at.AddHours(3)) { LimitId = "gemini", Duration = TimeSpan.FromDays(7) },
                    new QuotaWindow("Gemini 5h", five, at.AddHours(1)) { LimitId = "gemini", Duration = TimeSpan.FromHours(5) }),
                null, null), at, null, 1);

    private sealed class FakeQuery(TimeProvider clock, Exception? error = null) : IMonitoringSource
    {
        public int Calls { get; private set; }
        public SourceKey Key => new(MonitoringDomain.Subscription, "antigravity", "headless");
        public TimeSpan Interval => TimeSpan.FromMinutes(3);
        public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            Calls++;
            if (error is not null) return ValueTask.FromException<Observation>(error);
            return ValueTask.FromResult(Snapshot(clock.GetUtcNow(), "headless", 25, 50).LastSuccess!);
        }
    }
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
}
