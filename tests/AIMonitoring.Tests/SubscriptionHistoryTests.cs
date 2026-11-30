using AIMonitoring.Core;
using AIMonitoring.Storage;
using AIMonitoring.Subscriptions;
using AIMonitoring.Subscriptions.Codex;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class SubscriptionHistoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-history-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey A = new(MonitoringDomain.Subscription, "codex", new string('A',64));
    private static readonly SourceKey B = new(MonitoringDomain.Subscription, "codex", new string('B',64));
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch.AddDays(1);
    private string Db => Path.Combine(_dir, "quota.db");
    private static SubscriptionObservation Sample(int offset, double? used = 20) =>
        new(At.AddMinutes(offset), "fixture", [new("5h", used, At.AddHours(5)) { Duration = TimeSpan.FromHours(5) }], null, null)
        { Credits = new(12.5m, true, false), AvailableResetCredits = 1 };
    private static SubscriptionHistoryQuery Query(SourceKey key, int size = 500) => new(key, At, At.AddDays(1), size);

    [Fact]
    public void DurableHistoryIsolatedPagedAndIdempotent()
    {
        var store = new SqliteSubscriptionHistoryStore(Db);
        store.Append(A, Sample(0));
        store.Append(A, Sample(0));
        store.Append(A, Sample(1, null));
        store.Append(A, Sample(2, 100));
        store.Append(B, Sample(0, 90));
        var reopened = new SqliteSubscriptionHistoryStore(Db);
        var first = reopened.Read(Query(A, 2));
        Assert.Equal(2, first.Observations.Length);
        Assert.Equal(At.AddMinutes(1), first.NextAfter);
        Assert.Null(first.Observations[1].Quotas[0].UsedPercent);
        Assert.Equal(12.5m, first.Observations[0].Credits!.Balance);
        var next = reopened.Read(Query(A, 2) with { After = first.NextAfter });
        Assert.Equal(100d, Assert.Single(next.Observations).Quotas[0].UsedPercent);
        Assert.Null(next.NextAfter);
        Assert.Equal(90d, Assert.Single(reopened.Read(Query(B)).Observations).Quotas[0].UsedPercent);
        Assert.Throws<InvalidOperationException>(() => reopened.Append(A, Sample(0, 99)));
        Assert.Throws<ArgumentException>(() => reopened.Append(A with { Domain = MonitoringDomain.Agent }, Sample(0)));
        Assert.Single(reopened.Read(Query(A) with { ToExclusive = At.AddMinutes(1) }).Observations);
    }

    [Fact]
    public void RefusesConsumptionDatabaseAndCancelledAppend()
    {
        var ledger = Path.Combine(_dir, "ledger.db");
        _ = new SqliteConsumptionStore(ledger);
        Assert.Throws<NotSupportedException>(() => new SqliteSubscriptionHistoryStore(ledger));
        var store = new SqliteSubscriptionHistoryStore(Db);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => store.Append(A, Sample(0), cancellation.Token));
        Assert.Empty(store.Read(Query(A)).Observations);
    }

    [Fact]
    public void ConsumptionStoreRejectsQuotaDatabaseWithoutChangingHistory()
    {
        var history = new SqliteSubscriptionHistoryStore(Db);
        history.Append(A, Sample(0));
        Assert.Throws<NotSupportedException>(() => new SqliteConsumptionStore(Db));
        Assert.Equal(20d, Assert.Single(new SqliteSubscriptionHistoryStore(Db).Read(Query(A)).Observations).Quotas[0].UsedPercent);
    }

    [Fact]
    public void UnmarkedVersionTwoLedgerIsAdoptedWithoutLosingEvents()
    {
        var ledger = Path.Combine(_dir, "legacy.db");
        var source = new SourceKey(MonitoringDomain.Agent, "codex", "fixture");
        var store = new SqliteConsumptionStore(ledger);
        store.Commit(new(source,"log"), 0, "file", 1, new string('A',64), [new("event",At,"s","m",10,2)]);
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = ledger, Pooling = false }.ToString()))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "ALTER TABLE consumption_events DROP COLUMN cache_creation_one_hour_tokens; ALTER TABLE consumption_events DROP COLUMN cache_creation_tokens; PRAGMA user_version=2; PRAGMA application_id=0;";
            cmd.ExecuteNonQuery();
        }
        var reopened = new SqliteConsumptionStore(ledger);
        Assert.Equal(10L, reopened.ReadTotals(source, At, At.AddDays(1)).InputTokens);
        Assert.Null(reopened.ReadTotals(source, At, At.AddDays(1)).CacheCreationTokens);
    }

    [Fact]
    public async Task WrongAccountNeverEntersHistory()
    {
        var store = new SqliteSubscriptionHistoryStore(Db);
        var client = new FakeClient(new(A.Subject, Sample(0)));
        var source = new RecordedSubscriptionSource(new CodexQuotaSource(A.Subject, client), store);
        await source.CollectAsync(default);
        client.Reading = new(B.Subject, Sample(1));
        await Assert.ThrowsAsync<CodexAccountIdentityException>(async () => { await source.CollectAsync(default); });
        Assert.Single(store.Read(Query(A)).Observations);
        Assert.Empty(store.Read(Query(B)).Observations);
    }

    [Fact]
    public void ConfigurationNormalizesKeysAndRejectsSharedHomesAndUnknownFields()
    {
        Directory.CreateDirectory(_dir);
        var one = new CodexAccountConfiguration(A.Subject.ToLowerInvariant(), Path.Combine(_dir,"codex.exe"), Path.Combine(_dir,"a"));
        var two = new CodexAccountConfiguration(B.Subject, one.Executable, Path.Combine(_dir,"b"), false);
        var config = new CodexAccountsConfiguration([one, two]).Validate();
        Assert.Equal(A.Subject, config.Accounts[0].AccountKey);
        Assert.False(config.Accounts[1].Enabled);
        Assert.Throws<ArgumentException>(() => new CodexAccountsConfiguration([one, two with { CodexHome = one.CodexHome }]).Validate());
        Assert.Throws<ArgumentException>(() => new CodexAccountsConfiguration([one, two with { AccountKey = A.Subject }]).Validate());
        var file = Path.Combine(_dir, "accounts.json");
        File.WriteAllText(file, """{"accounts":[],"accessToken":"synthetic"}""");
        Assert.Throws<System.Text.Json.JsonException>(() => CodexAccountsConfiguration.Load(file));
    }

    private sealed class FakeClient(CodexQuotaReading reading) : ICodexQuotaClient
    {
        public CodexQuotaReading Reading { get; set; } = reading;
        public ValueTask<CodexQuotaReading> ReadAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(Reading);
    }
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
