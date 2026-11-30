using AIMonitoring.Core;
using AIMonitoring.Runtime;
using AIMonitoring.Storage;
using AIMonitoring.Subscriptions;
using AIMonitoring.Subscriptions.Codex;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class SubscriptionAcceptanceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-sub-accept-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch.AddDays(1);

    [Fact]
    public async Task MultiAccountPollingHistoryAndRecoveryRemainIsolatedAcrossWaves()
    {
        var clock = new FakeTimeProvider(Start);
        var db = Path.Combine(_dir, "quota.db");
        var history = new SqliteSubscriptionHistoryStore(db);
        var clients = Enumerable.Range(0, 8).Select(i => new FixtureClient(i, clock)).ToArray();
        var sources = clients.Select(c => new RecordedSubscriptionSource(
            new CodexQuotaSource(c.Account, c, TimeSpan.FromHours(1)), history)).ToArray();
        using var runtime = new MonitoringRuntime(sources, NullLogger<MonitoringRuntime>.Instance, clock,
            new() { MaxConcurrentCollections = 3 });
        // 158 FULL-synchronous commits can be slow on a contended hosted Windows runner.
        // Preserve every wave and assertion; do not treat the wall-clock deadline as a benchmark.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        await runtime.StartAsync(deadline.Token);
        try
        {
            var first = await Task.WhenAll(sources.Select(s => runtime.RefreshAsync(s.Key, deadline.Token)));
            Assert.All(first, s => Assert.Null(s.Error));
            for (var wave = 1; wave <= 20; wave++)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                clients[0].WrongAccount = wave % 2 == 1;
                var snapshots = await Task.WhenAll(sources.Select(s => runtime.RefreshAsync(s.Key, deadline.Token)));
                if (clients[0].WrongAccount)
                {
                    Assert.Equal(nameof(CodexAccountIdentityException), snapshots[0].Error);
                    Assert.NotNull(snapshots[0].LastSuccess);
                }
                else Assert.Null(snapshots[0].Error);
                Assert.All(snapshots.Skip(1), s => Assert.Null(s.Error));
            }
            var reopened = new SqliteSubscriptionHistoryStore(db);
            for (var i = 0; i < sources.Length; i++)
            {
                var rows = reopened.Read(new(sources[i].Key, Start, Start.AddDays(1))).Observations;
                Assert.Equal(i == 0 ? 11 : 21, rows.Length);
                Assert.All(rows, row => Assert.Equal((double)i, row.Quotas.Single().UsedPercent));
                Assert.Equal(rows.Length, rows.Select(r => r.ObservedAt).Distinct().Count());
            }
        }
        finally
        {
            // A timed-out test must still give its own runtime a chance to finish
            // cancellable SQLite work before deleting the temporary database.
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await runtime.StopAsync(shutdown.Token);
        }
    }

    private sealed class FixtureClient(int index, TimeProvider clock) : ICodexQuotaClient
    {
        public string Account { get; } = index.ToString("X64");
        public bool WrongAccount { get; set; }
        public ValueTask<CodexQuotaReading> ReadAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observation = new SubscriptionObservation(clock.GetUtcNow(), "fixture",
                [new("5h", index, null)], null, null);
            return ValueTask.FromResult(new CodexQuotaReading(WrongAccount ? new string('F',64) : Account, observation));
        }
    }
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
