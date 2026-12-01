using Microsoft.Data.Sqlite;

namespace AIMonitoring.Agents.Antigravity;

// Port of Island AGY SQLite metadata reader; no provider credentials or transcript payloads.
internal static class AntigravityDatabaseReader
{
    public static List<TokenEvent> ParseDatabase(string path, CancellationToken ct)
    {
        var result = new List<ParsedEvent>();
        try
        {
            var sessionId = Path.GetFileNameWithoutExtension(path);
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Private, Pooling = false, DefaultTimeout = 2,
            };
            using var connection = new SqliteConnection(builder.ToString());
            connection.Open();

            using var tx = connection.BeginTransaction(deferred: true);
            if (!TableExists(connection, tx, "gen_metadata") && !TableExists(connection, tx, "steps"))
                throw new InvalidDataException("Unrecognized AGY database.");
            var trajectoryTimestamp = ReadTrajectoryTimestamp(connection, tx, ct);
            var generatorRows = ReadGeneratorRows(connection, tx, ct);
            var stepRows = ReadStepRows(connection, tx, ct);
            var identityTimestamps = new Dictionary<string, (DateTimeOffset Timestamp, int Rank)>(StringComparer.Ordinal);

            // Step metadata is the more detailed source in current databases;
            // generation metadata is retained as a fallback and for older
            // schemas. The per-file identity merge below prevents the two
            // representations from being counted twice.
            foreach (var metadata in stepRows)
            {
                ct.ThrowIfCancellationRequested();
                var model = ContextModel(metadata.Model, metadata.ModelId);
                AddUsage(result, identityTimestamps, metadata.Usage, model, metadata.Provider,
                    metadata.TimestampUnixMilliseconds, trajectoryTimestamp, sessionId);
                foreach (var retry in metadata.RetryUsages)
                {
                    AddUsage(result, identityTimestamps, retry, model, metadata.Provider,
                        metadata.TimestampUnixMilliseconds, trajectoryTimestamp, sessionId);
                }
            }

            var generationModel = generatorRows
                .AsEnumerable()
                .Reverse()
                .Select(row => ContextModel(row.Model, row.ModelId))
                .FirstOrDefault(model => model is not null);
            var currentModel = generationModel;
            foreach (var metadata in generatorRows)
            {
                ct.ThrowIfCancellationRequested();
                var rowModel = ContextModel(metadata.Model, metadata.ModelId);
                if (rowModel is not null) currentModel = rowModel;

                AddUsage(result, identityTimestamps, metadata.Usage, currentModel, null,
                    metadata.TimestampUnixMilliseconds, trajectoryTimestamp, sessionId);
                foreach (var retry in metadata.RetryUsages)
                {
                    AddUsage(result, identityTimestamps, retry, currentModel, null,
                        metadata.TimestampUnixMilliseconds, trajectoryTimestamp, sessionId);
                }
            }

            ct.ThrowIfCancellationRequested();
            tx.Commit();
            return MergeByIdentity(result).Select(item => item.Event with { SessionId = item.SessionId }).ToList();
        }
        catch (SqliteException error)
        {
            throw new IOException("AGY conversation read failed.", error);
        }
    }

    private static List<AntigravityLogParser.GeneratorMetadata> ReadGeneratorRows(
        SqliteConnection connection, SqliteTransaction tx, CancellationToken ct)
    {
        if (!TableExists(connection, tx, "gen_metadata")) return [];
        var output = new List<AntigravityLogParser.GeneratorMetadata>();
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT idx, data FROM gen_metadata WHERE length(data) <= 16777216 ORDER BY idx ASC";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.IsDBNull(1)) continue;
            try
            {
                output.Add(AntigravityLogParser.ParseGeneratorMetadata(reader.GetFieldValue<byte[]>(1)));
            }
            catch (FormatException)
            {
                // A newer row shape should not hide older valid rows in the
                // same conversation. The next AGY format can be added to the
                // provider parser without changing the database walk.
            }
        }
        return output;
    }

    private static List<AntigravityLogParser.StepMetadata> ReadStepRows(
        SqliteConnection connection, SqliteTransaction tx, CancellationToken ct)
    {
        if (!TableExists(connection, tx, "steps")) return new List<AntigravityLogParser.StepMetadata>();

        var output = new List<AntigravityLogParser.StepMetadata>();
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT idx, metadata FROM steps WHERE metadata IS NOT NULL AND length(metadata) <= 16777216 ORDER BY idx ASC";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.IsDBNull(1)) continue;
            try
            {
                output.Add(AntigravityLogParser.ParseStepMetadata(reader.GetFieldValue<byte[]>(1)));
            }
            catch (FormatException)
            {
            }
        }
        return output;
    }

    private static DateTimeOffset? ReadTrajectoryTimestamp(SqliteConnection connection, SqliteTransaction tx, CancellationToken ct)
    {
        if (!TableExists(connection, tx, "trajectory_metadata_blob")) return null;

        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT data FROM trajectory_metadata_blob WHERE length(data) <= 16777216 ORDER BY rowid ASC";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.IsDBNull(0)) continue;
            try
            {
                if (ToTimestamp(AntigravityLogParser.ParseTrajectoryTimestamp(
                        reader.GetFieldValue<byte[]>(0))) is { } timestamp)
                {
                    return timestamp;
                }
            }
            catch (FormatException)
            {
            }
        }
        return null;
    }

    private static bool TableExists(SqliteConnection connection, SqliteTransaction tx, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1";
        command.Parameters.AddWithValue("$name", table);
        return command.ExecuteScalar() is not null;
    }

    private static void AddUsage(
        List<ParsedEvent> output,
        Dictionary<string, (DateTimeOffset Timestamp, int Rank)> identityTimestamps,
        AntigravityLogParser.Usage? usage,
        string? contextModel,
        long? contextProvider,
        long? ownTimestampMilliseconds,
        DateTimeOffset? trajectoryTimestamp,
        string sessionId)
    {
        if (usage is null || !usage.HasTokens) return;

        var identities = usage.IdentityKeys().ToList();
        var timestamp = ToTimestamp(ownTimestampMilliseconds);
        var timestampRank = timestamp is not null ? 3 : 0;
        if (timestamp is null)
        {
            foreach (var identity in identities)
            {
                if (identityTimestamps.TryGetValue(identity, out var previous))
                {
                    timestamp = previous.Timestamp;
                    timestampRank = previous.Rank;
                    break;
                }
            }
        }
        timestamp ??= trajectoryTimestamp;
        if (timestamp is not null && timestampRank == 0) timestampRank = 1;
        // Do not attribute usage to the day a file happened to be copied or modified.
        // Preserve Island's provider-reported trajectory timestamp fallback.
        if (timestamp is null) return;
        var resolvedTimestamp = timestamp.Value;

        var model = usage.ModelId is > 0
            ? AntigravityLogParser.NormalizeModel(null, usage.ModelId)
            : AntigravityLogParser.NormalizeModel(contextModel, null);
        // TokenEvent has one output bucket; fold AGY's reasoning tokens into
        // it so wire totals and the existing report cards do not undercount
        // generations whose visible answer is only part of the output.
        var totalOutput = AntigravityLogParser.TotalOutputTokens(usage);
        var tokenEvent = new TokenEvent(
            resolvedTimestamp,
            model,
            usage.InputTokens,
            totalOutput,
            usage.CacheCreationTokens,
            usage.CacheReadTokens);
        output.Add(new ParsedEvent(tokenEvent, identities, timestampRank, sessionId, usage.PreferredMessageId));

        foreach (var identity in identities)
        {
            if (!identityTimestamps.TryGetValue(identity, out var previous)
                || timestampRank > previous.Rank
                || resolvedTimestamp < previous.Timestamp)
            {
                identityTimestamps[identity] = (resolvedTimestamp, timestampRank);
            }
        }
    }

    private static List<ParsedEvent> MergeByIdentity(List<ParsedEvent> events)
    {
        var slots = new List<ParsedEvent?>();
        var identityIndexes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in events)
        {
            var matches = item.Identities
                .Where(identityIndexes.ContainsKey)
                .Select(identity => identityIndexes[identity])
                .Distinct()
                .OrderBy(index => index)
                .ToArray();
            if (matches.Length == 0)
            {
                var index = slots.Count;
                slots.Add(item);
                foreach (var identity in item.Identities) identityIndexes[identity] = index;
                continue;
            }

            var targetIndex = matches[0];
            var target = slots[targetIndex]!;
            foreach (var duplicateIndex in matches.Skip(1))
            {
                if (slots[duplicateIndex] is { } duplicate)
                {
                    MergeInto(target, duplicate);
                    slots[duplicateIndex] = null;
                }
            }
            MergeInto(target, item);
            foreach (var identity in target.Identities) identityIndexes[identity] = targetIndex;
        }
        return slots.OfType<ParsedEvent>().ToList();
    }

    private static void MergeInto(ParsedEvent target, ParsedEvent duplicate)
    {
        var current = target.Event;
        var incoming = duplicate.Event;
        var model = current.Model == "gemini-internal-model" && incoming.Model != current.Model
            ? incoming.Model
            : current.Model;
        var useIncomingTimestamp = duplicate.TimestampRank > target.TimestampRank
            || duplicate.TimestampRank == target.TimestampRank && incoming.Timestamp < current.Timestamp;
        var timestamp = useIncomingTimestamp ? incoming.Timestamp : current.Timestamp;
        target.Event = new TokenEvent(
            timestamp,
            model,
            Math.Max(current.InputTokens, incoming.InputTokens),
            Math.Max(current.OutputTokens, incoming.OutputTokens),
            Math.Max(current.CacheCreationTokens, incoming.CacheCreationTokens),
            Math.Max(current.CacheReadTokens, incoming.CacheReadTokens));
        if (useIncomingTimestamp) target.TimestampRank = duplicate.TimestampRank;
        if (string.IsNullOrWhiteSpace(target.MessageId) && !string.IsNullOrWhiteSpace(duplicate.MessageId))
            target.MessageId = duplicate.MessageId;
        foreach (var identity in duplicate.Identities)
        {
            if (!target.Identities.Contains(identity, StringComparer.Ordinal)) target.Identities.Add(identity);
        }
    }

    public static List<TokenEvent> DeduplicateCrossRoot(IReadOnlyList<TokenEvent> events)
    {
        var seen = new HashSet<DedupKey>();
        var output = new List<TokenEvent>(events.Count);
        foreach (var tokenEvent in events)
        {
            var key = new DedupKey(
                tokenEvent.Timestamp.ToUnixTimeMilliseconds(),
                tokenEvent.Model,
                tokenEvent.InputTokens,
                tokenEvent.OutputTokens,
                tokenEvent.CacheCreationTokens,
                tokenEvent.CacheReadTokens);
            if (seen.Add(key)) output.Add(tokenEvent);
        }
        return output;
    }

    private static string? ContextModel(string? raw, long? modelId) => raw is not null
        ? AntigravityLogParser.NormalizeModel(raw)
        : modelId is > 0
            ? AntigravityLogParser.NormalizeModel(null, modelId)
            : null;

    private static DateTimeOffset? ToTimestamp(long? milliseconds)
    {
        if (milliseconds is not { } value
            || value < -62_135_596_800_000L
            || value > 253_402_300_799_999L)
        {
            return null;
        }
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(value);
        }
        catch
        {
            return null;
        }
    }

    private sealed class ParsedEvent(
        TokenEvent tokenEvent,
        IEnumerable<string> identities,
        int timestampRank,
        string sessionId,
        string? messageId)
    {
        public TokenEvent Event { get; set; } = tokenEvent;
        public List<string> Identities { get; } = identities.ToList();
        public int TimestampRank { get; set; } = timestampRank;
        public string SessionId { get; } = sessionId;
        public string? MessageId { get; set; } = messageId;
    }

    private readonly record struct DedupKey(
        long Timestamp,
        string Model,
        long Input,
        long Output,
        long CacheCreation,
        long CacheRead);
}

internal sealed record TokenEvent(DateTimeOffset Timestamp, string Model, long InputTokens,
    long OutputTokens, long CacheCreationTokens, long CacheReadTokens, string SessionId = "agy");
