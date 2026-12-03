using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AIMonitoring.Agents.Qoder;

// China is reserved for an independently verified adapter.
public enum QoderEdition { Global, China }
public sealed record QoderCreditTotals(decimal Credits, decimal BillableCredits, decimal NonBillableCredits,
    decimal? OriginalCredits, long Requests, long BillableRequests);
internal sealed record CreditCursor(string Identity, long Offset, string Anchor, long Revision);

/// <summary>Independent decimal ledger, isolated by edition. No raw transcript or request ID.</summary>
public sealed class QoderCreditLedger
{
    private const int ApplicationId = 0x514f4443;
    private readonly string _connection;
    public QoderCreditLedger(string path)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connection = new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false, DefaultTimeout = 5
        }.ToString();
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "PRAGMA application_id";
        var id = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        cmd.CommandText = "PRAGMA user_version";
        var version = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (id == 0 && version == 0)
        {
            cmd.CommandText = "SELECT count(*) FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%'";
            if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) != 0)
                throw new InvalidDataException("Not an empty Qoder credit database.");
            cmd.CommandText = """
                CREATE TABLE credit_events (edition INTEGER NOT NULL, request_key TEXT NOT NULL,
                  utc_ticks INTEGER NOT NULL, credits TEXT NOT NULL, original_credits TEXT NOT NULL,
                  billable INTEGER NOT NULL CHECK(billable IN (0,1)), PRIMARY KEY(edition,request_key)) WITHOUT ROWID;
                CREATE INDEX credit_time ON credit_events(edition,utc_ticks);
                CREATE TABLE credit_cursors (edition INTEGER NOT NULL, stream TEXT NOT NULL, identity TEXT NOT NULL,
                  byte_offset INTEGER NOT NULL CHECK(byte_offset>=0), anchor TEXT NOT NULL, revision INTEGER NOT NULL,
                  PRIMARY KEY(edition,stream)) WITHOUT ROWID;
                PRAGMA user_version=1;
                """;
            cmd.ExecuteNonQuery();
            cmd.CommandText = "PRAGMA application_id=" + ApplicationId.ToString(CultureInfo.InvariantCulture);
            cmd.ExecuteNonQuery();
        }
        else if (id != ApplicationId || version != 1)
            throw new InvalidDataException("Not a supported Qoder credit database.");
        tx.Commit();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql,
        params (string Name, object Value)[] parameters)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    internal CreditCursor? ReadCursor(QoderEdition edition, string stream)
    {
        using var db = Open();
        return ReadCursor(db, null, edition, stream);
    }

    private static CreditCursor? ReadCursor(SqliteConnection db, SqliteTransaction? tx, QoderEdition edition, string stream)
    {
        using var cmd = Command(db, tx, "SELECT identity,byte_offset,anchor,revision FROM credit_cursors WHERE edition=$e AND stream=$s",
            ("$e", (int)edition), ("$s", stream));
        using var r = cmd.ExecuteReader();
        return r.Read() ? new(r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3)) : null;
    }

    internal void Commit(QoderEdition edition, string stream, CreditCursor? expected, string identity,
        long offset, string anchor, IReadOnlyList<QoderCreditEvent> events, CancellationToken cancellationToken)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        if (ReadCursor(db, tx, edition, stream) != expected)
            throw new IOException("Qoder credit cursor changed.");
        foreach (var e in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var insert = Command(db, tx, """
                INSERT INTO credit_events(edition,request_key,utc_ticks,credits,original_credits,billable)
                VALUES($e,$k,$t,$c,$o,$b) ON CONFLICT(edition,request_key) DO NOTHING
                """, ("$e",(int)edition), ("$k",e.RequestKey), ("$t",e.OccurredAt.UtcTicks),
                ("$c",e.Credits.ToString("G29",CultureInfo.InvariantCulture)),
                ("$o",e.OriginalCredits?.ToString("G29",CultureInfo.InvariantCulture) ?? ""), ("$b",e.Billable ? 1 : 0));
            if (insert.ExecuteNonQuery() != 0) continue;
            using var existing = Command(db, tx, """
                SELECT utc_ticks,credits,original_credits,billable FROM credit_events WHERE edition=$e AND request_key=$k
                """, ("$e",(int)edition), ("$k",e.RequestKey));
            using var r = existing.ExecuteReader();
            if (!r.Read() || r.GetInt64(0) != e.OccurredAt.UtcTicks || Parse(r.GetString(1)) != e.Credits ||
                ParseOptional(r.GetString(2)) != e.OriginalCredits || r.GetBoolean(3) != e.Billable)
                throw new InvalidDataException("Conflicting Qoder request usage.");
        }
        using var cursor = Command(db, tx, """
            INSERT INTO credit_cursors(edition,stream,identity,byte_offset,anchor,revision)
            VALUES($e,$s,$i,$p,$a,$r) ON CONFLICT(edition,stream) DO UPDATE SET
            identity=excluded.identity,byte_offset=excluded.byte_offset,anchor=excluded.anchor,revision=excluded.revision
            """, ("$e",(int)edition), ("$s",stream), ("$i",identity), ("$p",offset), ("$a",anchor),
            ("$r",checked((expected?.Revision ?? 0) + 1)));
        cursor.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        tx.Commit();
    }

    public QoderCreditTotals Read(QoderEdition edition, DateTimeOffset from, DateTimeOffset until,
        CancellationToken cancellationToken = default) =>
        ReadBatch(edition, [new(from, until)], cancellationToken)[0];

    /// <summary>One consistent SQLite read snapshot for all requested periods; exact decimal aggregation.</summary>
    public QoderCreditTotals[] ReadBatch(QoderEdition edition, IReadOnlyList<AIMonitoring.Core.ConsumptionRange> ranges,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(edition) || ranges.Count > 128 ||
            ranges.Any(r => r.FromInclusive > r.ToExclusive))
            throw new ArgumentException("Invalid Qoder periods.");
        if (ranges.Count == 0) return [];
        cancellationToken.ThrowIfCancellationRequested();
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var starts = ranges.Select(r => r.FromInclusive.UtcTicks).ToArray();
        var ends = ranges.Select(r => r.ToExclusive.UtcTicks).ToArray();
        var billed = new decimal[ranges.Count];
        var free = new decimal[ranges.Count];
        var original = new decimal?[ranges.Count];
        Array.Fill(original, 0m);
        var requests = new long[ranges.Count];
        var billable = new long[ranges.Count];
        using var cmd = Command(db, tx, """
            SELECT utc_ticks,credits,original_credits,billable FROM credit_events
            WHERE edition=$e AND utc_ticks >= $f AND utc_ticks < $u
            """, ("$e",(int)edition), ("$f",starts.Min()), ("$u",ends.Max()));
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var at = r.GetInt64(0);
                var amount = Parse(r.GetString(1));
                var originalAmount = ParseOptional(r.GetString(2));
                var isBillable = r.GetBoolean(3);
                for (int i = 0; i < ranges.Count; i++)
                {
                    if (at < starts[i] || at >= ends[i]) continue;
                    if (isBillable) { billed[i] += amount; billable[i]++; }
                    else free[i] += amount;
                    original[i] += originalAmount;
                    requests[i]++;
                }
            }
        }
        tx.Commit();
        return Enumerable.Range(0, ranges.Count).Select(i => new QoderCreditTotals(
            billed[i] + free[i], billed[i], free[i], original[i], requests[i], billable[i])).ToArray();
    }

    private static decimal? ParseOptional(string value) => value.Length == 0 ? null : Parse(value);
    private static decimal Parse(string value) => decimal.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
}
