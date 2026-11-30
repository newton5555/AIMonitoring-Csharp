using System.Collections.Immutable;
using System.Text.Json;
using AIMonitoring.Core;
using Microsoft.Data.Sqlite;

namespace AIMonitoring.Storage;

/// <summary>Dedicated local quota database, deliberately separate from the agent consumption ledger.
/// Retention is caller-managed; no automatic deletion or credential storage.</summary>
public sealed class SqliteSubscriptionHistoryStore : ISubscriptionHistoryStore
{
    private const int ApplicationId = 0x41495148; // AIQH
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public SqliteSubscriptionHistoryStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var path = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false, DefaultTimeout = 5
        }.ToString();
        using var connection = Open();
        using (var tx = connection.BeginTransaction(deferred: false))
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "PRAGMA application_id;";
            var id = Convert.ToInt64(cmd.ExecuteScalar());
            cmd.CommandText = "PRAGMA user_version;";
            var version = Convert.ToInt64(cmd.ExecuteScalar());
            if (id == 0 && version == 0)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%';";
                if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
                    throw new InvalidOperationException("Not a subscription history database.");
                cmd.CommandText = """
                    CREATE TABLE subscription_history (
                        provider TEXT NOT NULL, account_key TEXT NOT NULL, observed_ticks INTEGER NOT NULL,
                        observation_json TEXT NOT NULL,
                        PRIMARY KEY(provider,account_key,observed_ticks)
                    ) WITHOUT ROWID;
                    PRAGMA application_id=1095323976;
                    PRAGMA user_version=1;
                    """;
                cmd.ExecuteNonQuery();
            }
            else if (id != ApplicationId || version != 1)
                throw new NotSupportedException("Not a supported subscription history database.");
            tx.Commit();
        }
        using var wal = connection.CreateCommand();
        wal.CommandText = "PRAGMA journal_mode=WAL;";
        if (!string.Equals(wal.ExecuteScalar() as string, "wal", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Subscription history WAL mode unavailable.");
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA synchronous=FULL;";
            cmd.ExecuteNonQuery();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    public void Append(SourceKey account, SubscriptionObservation observation, CancellationToken cancellationToken = default)
    {
        ValidateAccount(account);
        ArgumentNullException.ThrowIfNull(observation);
        if (observation.Quotas.IsDefault || observation.Quotas.Length > 256 ||
            observation.AvailableResetCredits < 0 || observation.Credits?.Balance < 0 ||
            observation.Quotas.Any(q => q is null || string.IsNullOrWhiteSpace(q.Name) ||
                q.UsedPercent is { } percent && (!double.IsFinite(percent) || percent is < 0 or > 100) ||
                q.Duration is { } duration && duration <= TimeSpan.Zero))
            throw new ArgumentException("Invalid subscription observation.", nameof(observation));
        var normalized = observation with
        {
            ObservedAt = observation.ObservedAt.ToUniversalTime(),
            Quotas = observation.Quotas.Select(q => q with { ResetsAt = q.ResetsAt?.ToUniversalTime() }).ToImmutableArray()
        };
        var json = JsonSerializer.Serialize(normalized);
        if (json.Length > 1024 * 1024) throw new ArgumentException("Subscription observation too large.");
        // SQLite admits one writer. Serialize this shared store's writers instead of
        // making concurrent collectors contend in native busy waits. Other store instances
        // and processes still rely on SQLite's own locking and timeout.
        _writeGate.Wait(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var connection = Open();
            using var tx = connection.BeginTransaction(deferred: false);
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO subscription_history(provider,account_key,observed_ticks,observation_json)
                VALUES($provider,$account,$ticks,$json)
                ON CONFLICT(provider,account_key,observed_ticks) DO NOTHING;
                """;
            Bind(cmd, account);
            cmd.Parameters.AddWithValue("$ticks", normalized.ObservedAt.UtcTicks);
            cmd.Parameters.AddWithValue("$json", json);
            if (cmd.ExecuteNonQuery() == 0)
            {
                cmd.CommandText = """
                    SELECT observation_json FROM subscription_history
                    WHERE provider=$provider AND account_key=$account AND observed_ticks=$ticks;
                    """;
                if (!string.Equals(cmd.ExecuteScalar() as string, json, StringComparison.Ordinal))
                    throw new InvalidOperationException("Conflicting subscription observation at the same timestamp.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            tx.Commit();
        }
        finally { _writeGate.Release(); }
    }

    public SubscriptionHistoryPage Read(SubscriptionHistoryQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateAccount(query.Account);
        if (query.FromInclusive >= query.ToExclusive || query.PageSize is < 1 or > 10000 ||
            query.After is { } after && (after < query.FromInclusive || after >= query.ToExclusive))
            throw new ArgumentException("Invalid history query.", nameof(query));
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT observed_ticks, observation_json FROM subscription_history
            WHERE provider=$provider AND account_key=$account AND observed_ticks >= $from
                AND observed_ticks < $to AND ($after IS NULL OR observed_ticks > $after)
            ORDER BY observed_ticks LIMIT $limit;
            """;
        Bind(cmd, query.Account);
        cmd.Parameters.AddWithValue("$from", query.FromInclusive.UtcTicks);
        cmd.Parameters.AddWithValue("$to", query.ToExclusive.UtcTicks);
        cmd.Parameters.AddWithValue("$after", (object?)query.After?.UtcTicks ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$limit", query.PageSize + 1);
        using var reader = cmd.ExecuteReader();
        var result = ImmutableArray.CreateBuilder<SubscriptionObservation>();
        DateTimeOffset? next = null;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Count == query.PageSize) { next = result[^1].ObservedAt; break; }
            var value = JsonSerializer.Deserialize<SubscriptionObservation>(reader.GetString(1))
                ?? throw new InvalidDataException("Invalid stored subscription observation.");
            if (value.ObservedAt.UtcTicks != reader.GetInt64(0))
                throw new InvalidDataException("Stored observation timestamp mismatch.");
            result.Add(value);
        }
        return new(result.ToImmutable(), next);
    }

    private static void ValidateAccount(SourceKey account)
    {
        if (account.Domain != MonitoringDomain.Subscription || string.IsNullOrWhiteSpace(account.Provider) ||
            string.IsNullOrWhiteSpace(account.Subject))
            throw new ArgumentException("Subscription account key required.");
    }
    private static void Bind(SqliteCommand cmd, SourceKey account)
    {
        cmd.Parameters.AddWithValue("$provider", account.Provider);
        cmd.Parameters.AddWithValue("$account", account.Subject);
    }
}
