using System.Collections.Immutable;
using AIMonitoring.Core;
using Microsoft.Data.Sqlite;

namespace AIMonitoring.Storage;

public sealed class CursorConflictException() : InvalidOperationException("Consumption cursor changed; reload and retry.");
public sealed class EventConflictException() : InvalidOperationException("An event ID was reused with different consumption data.");

/// <summary>Local append-only usage ledger. Each batch and its checkpoint commit atomically.
/// SQLite operations are synchronous; use a background collector, not a UI thread.</summary>
public sealed class SqliteConsumptionStore : IConsumptionStore, IConsumptionQueryReader, IConsumptionBatchReader
{
    private const int ApplicationId = 0x4149434c; // AICL
    private readonly string _connectionString;
    public SqliteConsumptionStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var path = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false, DefaultTimeout = 5
        }.ToString();
        using var connection = Open();
        using var tx = connection.BeginTransaction(deferred: false);
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "PRAGMA application_id;";
        var appId = Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        if (appId != 0 && appId != ApplicationId)
            throw new NotSupportedException("Not a consumption database.");
        cmd.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        if (version == 0)
        {
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%';";
            if (Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) != 0)
                throw new InvalidOperationException("Not an empty consumption database.");
            cmd.CommandText = """
                CREATE TABLE consumption_events (
                    provider TEXT NOT NULL, subject TEXT NOT NULL, event_id TEXT NOT NULL,
                    occurred_ticks INTEGER NOT NULL, session_id TEXT NOT NULL, model TEXT,
                    input_tokens INTEGER NOT NULL CHECK(input_tokens >= 0),
                    output_tokens INTEGER NOT NULL CHECK(output_tokens >= 0),
                    cached_input_tokens INTEGER CHECK(cached_input_tokens BETWEEN 0 AND input_tokens),
                    reasoning_tokens INTEGER CHECK(reasoning_tokens BETWEEN 0 AND output_tokens),
                    PRIMARY KEY(provider, subject, event_id)
                ) WITHOUT ROWID;
                CREATE INDEX consumption_by_time ON consumption_events(provider, subject, occurred_ticks);
                CREATE TABLE consumption_cursors (
                    provider TEXT NOT NULL, subject TEXT NOT NULL, stream_id TEXT NOT NULL,
                    incarnation TEXT NOT NULL, byte_offset INTEGER NOT NULL CHECK(byte_offset >= 0),
                    anchor TEXT NOT NULL, revision INTEGER NOT NULL CHECK(revision > 0),
                    PRIMARY KEY(provider, subject, stream_id)
                ) WITHOUT ROWID;
                PRAGMA user_version=1;
                """;
            cmd.ExecuteNonQuery();
        }
        if (version is 1 or 2 or 3 or 4)
        {
            // Adopt older unmarked ledgers only after verifying the expected table layouts.
            cmd.CommandText = """
                SELECT provider,subject,event_id,occurred_ticks,session_id,model,input_tokens,
                    output_tokens,cached_input_tokens,reasoning_tokens FROM consumption_events LIMIT 0;
                """;
            using (var check = cmd.ExecuteReader()) { }
            cmd.CommandText = version == 1
                ? "SELECT provider,subject,stream_id,incarnation,byte_offset,anchor,revision FROM consumption_cursors LIMIT 0;"
                : "SELECT provider,subject,stream_id,incarnation,byte_offset,anchor,revision,parser_state FROM consumption_cursors LIMIT 0;";
            using (var check = cmd.ExecuteReader()) { }
            if (version is 3 or 4)
            {
                cmd.CommandText = version == 3 ? "SELECT cache_creation_tokens FROM consumption_events LIMIT 0;" :
                    "SELECT cache_creation_tokens,cache_creation_one_hour_tokens FROM consumption_events LIMIT 0;";
                using var check = cmd.ExecuteReader();
            }
        }
        if (version is 0 or 1)
        {
            cmd.CommandText = "ALTER TABLE consumption_cursors ADD COLUMN parser_state TEXT; PRAGMA user_version=2;";
            cmd.ExecuteNonQuery();
        }
        else if (version is not (2 or 3 or 4))
            throw new NotSupportedException("Unsupported consumption database schema version.");
        if (version is 0 or 1 or 2)
        {
            cmd.CommandText = """
                ALTER TABLE consumption_events ADD COLUMN cache_creation_tokens INTEGER
                    CHECK(cache_creation_tokens BETWEEN 0 AND input_tokens - COALESCE(cached_input_tokens,0));
                PRAGMA user_version=3;
                """;
            cmd.ExecuteNonQuery();
        }
        if (version is 0 or 1 or 2 or 3)
        {
            cmd.CommandText = """
                ALTER TABLE consumption_events ADD COLUMN cache_creation_one_hour_tokens INTEGER
                    CHECK(cache_creation_one_hour_tokens IS NULL OR
                        (cache_creation_tokens IS NOT NULL AND cache_creation_one_hour_tokens BETWEEN 0 AND cache_creation_tokens));
                PRAGMA user_version=4;
                """;
            cmd.ExecuteNonQuery();
        }
        cmd.CommandText = "PRAGMA application_id=1095320396;";
        cmd.ExecuteNonQuery();
        tx.Commit();
        using (var wal = connection.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode=WAL;";
            if (!string.Equals(wal.ExecuteScalar() as string, "wal", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("SQLite WAL mode unavailable.");
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA synchronous=FULL;";
            command.ExecuteNonQuery();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    public ConsumptionCursor? ReadCursor(ConsumptionStream stream, CancellationToken cancellationToken = default)
    {
        ValidateStream(stream);
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = Open();
        return ReadCursor(connection, null, stream);
    }

    private static ConsumptionCursor? ReadCursor(SqliteConnection connection, SqliteTransaction? tx, ConsumptionStream stream)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT incarnation, byte_offset, anchor, revision, parser_state FROM consumption_cursors
            WHERE provider=$p AND subject=$s AND stream_id=$stream;
            """;
        BindStream(cmd, stream);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new(reader.GetString(0), reader.GetInt64(1), reader.GetString(2), reader.GetInt64(3), reader.IsDBNull(4) ? null : reader.GetString(4)) : null;
    }

    public ConsumptionCommitResult Commit(ConsumptionStream stream, long expectedRevision, string incarnation,
        long nextOffset, string anchor, IReadOnlyList<ConsumptionEvent> events,
        CancellationToken cancellationToken = default, string? parserState = null)
    {
        ValidateStream(stream);
        if (parserState?.Length > 16384) throw new ArgumentException("Parser state exceeds limit.");
        ArgumentException.ThrowIfNullOrWhiteSpace(incarnation);
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(events);
        if (expectedRevision < 0 || nextOffset < 0 || anchor.Length != 64 || !anchor.All(Uri.IsHexDigit))
            throw new ArgumentException("Invalid cursor checkpoint.");
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = Open();
        using var tx = connection.BeginTransaction(deferred: false);
        var current = ReadCursor(connection, tx, stream);
        if ((current?.Revision ?? 0) != expectedRevision) throw new CursorConflictException();
        if (current is not null && current.Incarnation == incarnation && nextOffset < current.Offset)
            throw new ArgumentException("Checkpoint moved backwards without a new incarnation.");

        var inserted = 0;
        var duplicates = 0;
        foreach (var entry in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateEvent(entry);
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO consumption_events(provider,subject,event_id,occurred_ticks,session_id,model,
                    input_tokens,output_tokens,cached_input_tokens,reasoning_tokens,cache_creation_tokens,cache_creation_one_hour_tokens)
                VALUES($p,$s,$id,$at,$session,$model,$input,$output,$cached,$reasoning,$creation,$onehour)
                ON CONFLICT(provider,subject,event_id) DO NOTHING;
                """;
            BindEvent(cmd, stream.Source, entry);
            if (cmd.ExecuteNonQuery() == 1) { inserted++; continue; }
            cmd.CommandText = """
                SELECT COUNT(*) FROM consumption_events
                WHERE provider=$p AND subject=$s AND event_id=$id AND ($keepFirst=1 OR occurred_ticks=$at)
                    AND session_id=$session AND model IS $model AND input_tokens=$input AND output_tokens=$output
                    AND cached_input_tokens IS $cached AND reasoning_tokens IS $reasoning
                    AND (cache_creation_tokens IS $creation OR
                        (provider='claude' AND cache_creation_tokens IS NULL AND $creation IS NOT NULL))
                    AND (cache_creation_one_hour_tokens IS $onehour OR
                        (provider='claude' AND (cache_creation_one_hour_tokens IS NULL OR $onehour IS NULL)));
                """;
            cmd.Parameters.AddWithValue("$keepFirst",
                entry.ReplayTimestampPolicy == ConsumptionReplayTimestampPolicy.KeepFirstAccepted ? 1 : 0);
            if (Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) != 1)
                throw new EventConflictException();
            // Only enrich legacy Claude rows whose other fields matched exactly under replay policy.
            // Never alter an existing known cache-write value or any additive totals.
            if (stream.Source.Provider == "claude" && entry.CacheCreationTokens.HasValue)
            {
                cmd.CommandText = """
                    UPDATE consumption_events SET cache_creation_tokens=COALESCE(cache_creation_tokens,$creation),
                        cache_creation_one_hour_tokens=COALESCE(cache_creation_one_hour_tokens,$onehour)
                    WHERE provider=$p AND subject=$s AND event_id=$id
                        AND (cache_creation_tokens IS NULL OR cache_creation_one_hour_tokens IS NULL);
                    """;
                cmd.ExecuteNonQuery();
            }
            duplicates++;
        }

        var next = new ConsumptionCursor(incarnation, nextOffset, anchor, checked(expectedRevision + 1), parserState);
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO consumption_cursors(provider,subject,stream_id,incarnation,byte_offset,anchor,revision,parser_state)
                VALUES($p,$s,$stream,$incarnation,$offset,$anchor,$revision,$state)
                ON CONFLICT(provider,subject,stream_id) DO UPDATE SET incarnation=excluded.incarnation,
                    byte_offset=excluded.byte_offset, anchor=excluded.anchor, revision=excluded.revision, parser_state=excluded.parser_state;
                """;
            BindStream(cmd, stream);
            cmd.Parameters.AddWithValue("$incarnation", next.Incarnation);
            cmd.Parameters.AddWithValue("$offset", next.Offset);
            cmd.Parameters.AddWithValue("$anchor", next.Anchor);
            cmd.Parameters.AddWithValue("$revision", next.Revision);
            cmd.Parameters.AddWithValue("$state", (object?)next.ParserState ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        cancellationToken.ThrowIfCancellationRequested();
        tx.Commit();
        return new(next, inserted, duplicates);
    }

    /// <summary>Replace the mutable AGY provider snapshot only. Never rewrite Codex or Claude's
    /// additive event streams. A complete new snapshot is installed in a single transaction.</summary>
    public void ReplaceAntigravitySnapshot(SourceKey source, IReadOnlyList<ConsumptionEvent> events,
        CancellationToken ct = default)
    {
        ValidateSource(source);
        if (source.Provider != "antigravity") throw new ArgumentException("AGY snapshot source required.");
        ArgumentNullException.ThrowIfNull(events);
        ct.ThrowIfCancellationRequested();
        using var connection = Open();
        using var tx = connection.BeginTransaction(deferred: false);
        using (var clear = connection.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM consumption_events WHERE provider=$p AND subject=$s;";
            BindSource(clear, source);
            clear.ExecuteNonQuery();
        }
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO consumption_events(provider,subject,event_id,occurred_ticks,session_id,model,
                input_tokens,output_tokens,cached_input_tokens,reasoning_tokens,cache_creation_tokens,cache_creation_one_hour_tokens)
            VALUES($p,$s,$id,$at,$session,$model,$input,$output,$cached,$reasoning,$creation,$onehour);
            """;
        foreach (var entry in events)
        {
            ct.ThrowIfCancellationRequested();
            ValidateEvent(entry);
            cmd.Parameters.Clear();
            BindEvent(cmd, source, entry);
            cmd.ExecuteNonQuery();
        }
        ct.ThrowIfCancellationRequested();
        tx.Commit();
    }

    public ConsumptionTotals ReadTotals(SourceKey source, DateTimeOffset fromInclusive, DateTimeOffset toExclusive,
        CancellationToken cancellationToken = default)
    {
        ValidateSource(source);
        if (fromInclusive >= toExclusive) throw new ArgumentException("Invalid half-open time range.");
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = Open();
        return ReadTotalsCore(connection, null, source, fromInclusive, toExclusive, cancellationToken);
    }

    public ImmutableArray<ConsumptionTotals> ReadTotalsBatch(SourceKey source, IReadOnlyList<ConsumptionRange> ranges,
        CancellationToken cancellationToken = default)
    {
        ValidateSource(source);
        ArgumentNullException.ThrowIfNull(ranges);
        if (ranges.Count is < 1 or > 128) throw new ArgumentOutOfRangeException(nameof(ranges));
        var copy = ranges.ToArray();
        if (copy.Any(r => r.FromInclusive > r.ToExclusive)) throw new ArgumentException("Invalid half-open time range.");
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = Open();
        // Deferred read transaction: WAL readers don't reserve the writer lock.
        using var tx = connection.BeginTransaction(deferred: true);
        var result = ImmutableArray.CreateBuilder<ConsumptionTotals>(copy.Length);
        foreach (var range in copy)
            result.Add(ReadTotalsCore(connection, tx, source, range.FromInclusive, range.ToExclusive, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        tx.Commit();
        return result.MoveToImmutable();
    }

    private static ConsumptionTotals ReadTotalsCore(SqliteConnection connection, SqliteTransaction? transaction,
        SourceKey source, DateTimeOffset fromInclusive, DateTimeOffset toExclusive, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT COUNT(*), COALESCE(SUM(input_tokens),0), COALESCE(SUM(output_tokens),0),
                CASE WHEN COUNT(*)=COUNT(cached_input_tokens) THEN COALESCE(SUM(cached_input_tokens),0) END,
                CASE WHEN COUNT(*)=COUNT(reasoning_tokens) THEN COALESCE(SUM(reasoning_tokens),0) END,
                CASE WHEN COUNT(*)=COUNT(cache_creation_tokens) AND COUNT(*)>0 THEN SUM(cache_creation_tokens) END,
                CASE WHEN COUNT(*)=COUNT(cache_creation_one_hour_tokens) THEN SUM(cache_creation_one_hour_tokens) END
            FROM consumption_events WHERE provider=$p AND subject=$s
                AND occurred_ticks >= $from AND occurred_ticks < $to;
            """;
        BindSource(cmd, source);
        cmd.Parameters.AddWithValue("$from", fromInclusive.UtcTicks);
        cmd.Parameters.AddWithValue("$to", toExclusive.UtcTicks);
        using var reader = cmd.ExecuteReader();
        reader.Read();
        return new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2),
            reader.IsDBNull(3) ? null : reader.GetInt64(3), reader.IsDBNull(4) ? null : reader.GetInt64(4))
        { CacheCreationTokens = reader.IsDBNull(5) ? null : reader.GetInt64(5),
            CacheCreationOneHourTokens = reader.IsDBNull(6) ? null : reader.GetInt64(6) };
    }

    public ConsumptionReport Query(ConsumptionQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateSource(query.Source);
        if (query.FromInclusive >= query.ToExclusive ||
            (query.GroupBy & ~(ConsumptionGroup.UtcDay | ConsumptionGroup.Model | ConsumptionGroup.Session)) != 0 ||
            query.MaxGroups is < 1 or > 100000)
            throw new ArgumentException("Invalid consumption query.", nameof(query));
        cancellationToken.ThrowIfCancellationRequested();
        // Integer UTC-day ordinal avoids SQLite floating-point date conversion near midnight.
        var day = query.GroupBy.HasFlag(ConsumptionGroup.UtcDay) ? "(occurred_ticks / 864000000000)" : "NULL";
        var model = query.GroupBy.HasFlag(ConsumptionGroup.Model) ? "model" : "NULL";
        var session = query.GroupBy.HasFlag(ConsumptionGroup.Session) ? "session_id" : "NULL";
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT {day} AS day_key, {model} AS model_key, {session} AS session_key,
                COUNT(*), COALESCE(SUM(input_tokens),0), COALESCE(SUM(output_tokens),0),
                CASE WHEN COUNT(*)=COUNT(cached_input_tokens) THEN COALESCE(SUM(cached_input_tokens),0) END,
                CASE WHEN COUNT(*)=COUNT(reasoning_tokens) THEN COALESCE(SUM(reasoning_tokens),0) END,
                COUNT(cached_input_tokens),
                COALESCE(SUM(CASE WHEN cached_input_tokens IS NOT NULL THEN input_tokens ELSE 0 END),0),
                COALESCE(SUM(cached_input_tokens),0),
                CASE WHEN COUNT(*)=COUNT(cache_creation_tokens) THEN SUM(cache_creation_tokens) END,
                CASE WHEN COUNT(*)=COUNT(cache_creation_one_hour_tokens) THEN SUM(cache_creation_one_hour_tokens) END,
                COUNT(cache_creation_tokens), COUNT(cache_creation_one_hour_tokens)
            FROM consumption_events
            WHERE provider=$p AND subject=$s AND occurred_ticks >= $from AND occurred_ticks < $to
                AND ($filterModel IS NULL OR model=$filterModel)
                AND ($filterSession IS NULL OR session_id=$filterSession)
            GROUP BY 1,2,3 ORDER BY 1,2,3 LIMIT $limit;
            """;
        BindSource(cmd, query.Source);
        cmd.Parameters.AddWithValue("$from", query.FromInclusive.UtcTicks);
        cmd.Parameters.AddWithValue("$to", query.ToExclusive.UtcTicks);
        cmd.Parameters.AddWithValue("$filterModel", (object?)query.Model ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$filterSession", (object?)query.SessionId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$limit", query.MaxGroups + 1);
        using var reader = cmd.ExecuteReader();
        var buckets = ImmutableArray.CreateBuilder<ConsumptionBucket>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (buckets.Count == query.MaxGroups)
                throw new InvalidOperationException("Too many consumption groups; narrow the query or increase MaxGroups.");
            buckets.Add(new(reader.IsDBNull(0) ? null : DateOnly.FromDayNumber(reader.GetInt32(0)),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                new(reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5),
                    reader.IsDBNull(6) ? null : reader.GetInt64(6), reader.IsDBNull(7) ? null : reader.GetInt64(7))
                { CacheCreationTokens = reader.IsDBNull(11) ? null : reader.GetInt64(11),
                    CacheCreationOneHourTokens = reader.IsDBNull(12) ? null : reader.GetInt64(12) },
                reader.GetInt64(8), reader.GetInt64(9), reader.GetInt64(10))
            { KnownCacheCreationEvents = reader.GetInt64(13), KnownCacheLifetimeEvents = reader.GetInt64(14) });
        }
        return new(query, buckets.ToImmutable());
    }

    private static void ValidateSource(SourceKey source)
    {
        if (source.Domain != MonitoringDomain.Agent || string.IsNullOrWhiteSpace(source.Provider) ||
            string.IsNullOrWhiteSpace(source.Subject))
            throw new ArgumentException("Consumption requires an agent source.");
    }
    private static void ValidateStream(ConsumptionStream stream)
    {
        ValidateSource(stream.Source);
        ArgumentException.ThrowIfNullOrWhiteSpace(stream.StreamId);
    }
    private static void ValidateEvent(ConsumptionEvent entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.EventId);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.SessionId);
        if (!Enum.IsDefined(entry.ReplayTimestampPolicy) || entry.InputTokens < 0 || entry.OutputTokens < 0 ||
            entry.CachedInputTokens < 0 || entry.CachedInputTokens > entry.InputTokens ||
            entry.ReasoningTokens < 0 || entry.ReasoningTokens > entry.OutputTokens ||
            entry.CacheCreationTokens < 0 || entry.CacheCreationTokens > entry.InputTokens - (entry.CachedInputTokens ?? 0) ||
            entry.CacheCreationOneHourTokens < 0 || entry.CacheCreationOneHourTokens is { } hour &&
                (entry.CacheCreationTokens is null || hour > entry.CacheCreationTokens.Value))
            throw new ArgumentException("Invalid token delta.");
    }
    private static void BindSource(SqliteCommand cmd, SourceKey source)
    {
        cmd.Parameters.AddWithValue("$p", source.Provider);
        cmd.Parameters.AddWithValue("$s", source.Subject);
    }
    private static void BindStream(SqliteCommand cmd, ConsumptionStream stream)
    {
        BindSource(cmd, stream.Source);
        cmd.Parameters.AddWithValue("$stream", stream.StreamId);
    }
    private static void BindEvent(SqliteCommand cmd, SourceKey source, ConsumptionEvent entry)
    {
        BindSource(cmd, source);
        cmd.Parameters.AddWithValue("$id", entry.EventId);
        cmd.Parameters.AddWithValue("$at", entry.OccurredAt.UtcTicks);
        cmd.Parameters.AddWithValue("$session", entry.SessionId);
        cmd.Parameters.AddWithValue("$model", (object?)entry.Model ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$input", entry.InputTokens);
        cmd.Parameters.AddWithValue("$output", entry.OutputTokens);
        cmd.Parameters.AddWithValue("$cached", (object?)entry.CachedInputTokens ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$reasoning", (object?)entry.ReasoningTokens ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$creation", (object?)entry.CacheCreationTokens ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$onehour", (object?)entry.CacheCreationOneHourTokens ?? DBNull.Value);
    }
}
