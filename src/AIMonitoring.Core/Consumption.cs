namespace AIMonitoring.Core;

public enum ConsumptionReplayTimestampPolicy { Exact, KeepFirstAccepted }

/// <summary>One additive usage delta, never a cumulative counter. EventId must be stable across replay and file rotation.
/// Cached input and reasoning tokens are optional subsets, not extra billable tokens.</summary>
public sealed record ConsumptionEvent(string EventId, DateTimeOffset OccurredAt, string SessionId,
    string? Model, long InputTokens, long OutputTokens, long? CachedInputTokens = null,
    long? ReasoningTokens = null)
{
    /// <summary>Opt in only for stable provider response identities whose repeated transcript
    /// records may have different write timestamps. The first accepted timestamp is retained;
    /// all other stored fields must match. Not a general update or correction policy.</summary>
    public ConsumptionReplayTimestampPolicy ReplayTimestampPolicy { get; init; }
    /// <summary>Cache creation input tokens, disjoint from cache read tokens; included in InputTokens. Null means unknown.</summary>
    public long? CacheCreationTokens { get; init; }
    /// <summary>Known one-hour subset of cache creation. Null means lifetime split is unknown.</summary>
    public long? CacheCreationOneHourTokens { get; init; }
    public long? CacheCreationFiveMinuteTokens => CacheCreationTokens - CacheCreationOneHourTokens;
}

/// <summary>StreamId identifies a logical input within a source, independent of its physical file incarnation.</summary>
public readonly record struct ConsumptionStream(SourceKey Source, string StreamId);

/// <summary>Revision zero means no persisted checkpoint. Offset is a UTF-8 byte offset at a line boundary.
/// Anchor is a SHA-256 hash of up to the preceding 4096 bytes, not raw log contents.</summary>
public sealed record ConsumptionCursor(string Incarnation, long Offset, string Anchor, long Revision, string? ParserState = null);

public sealed record ConsumptionTotals(long EventCount, long InputTokens, long OutputTokens,
    long? CachedInputTokens, long? ReasoningTokens)
{
    public long? CacheCreationTokens { get; init; }
    /// <summary>Known one-hour subset of cache creation. Null means lifetime split is unknown.</summary>
    public long? CacheCreationOneHourTokens { get; init; }
    public long? CacheCreationFiveMinuteTokens => CacheCreationTokens - CacheCreationOneHourTokens;
}

public sealed record ConsumptionCommitResult(ConsumptionCursor Cursor, int Inserted, int Duplicates);

public interface IConsumptionStore
{
    ConsumptionCursor? ReadCursor(ConsumptionStream stream, CancellationToken cancellationToken = default);
    ConsumptionCommitResult Commit(ConsumptionStream stream, long expectedRevision, string incarnation,
        long nextOffset, string anchor, IReadOnlyList<ConsumptionEvent> events,
        CancellationToken cancellationToken = default, string? parserState = null);
    ConsumptionTotals ReadTotals(SourceKey source, DateTimeOffset fromInclusive, DateTimeOffset toExclusive,
        CancellationToken cancellationToken = default);
}

/// <summary>Half-open UTC instant interval. Equal endpoints denote an empty interval for batched reads.</summary>
public readonly record struct ConsumptionRange(DateTimeOffset FromInclusive, DateTimeOffset ToExclusive);

/// <summary>Optional capability: all ranges for one source use a single read snapshot, in input order.
/// Implementations reject more than 128 ranges; empty ranges return zero events.</summary>
public interface IConsumptionBatchReader
{
    System.Collections.Immutable.ImmutableArray<ConsumptionTotals> ReadTotalsBatch(SourceKey source,
        IReadOnlyList<ConsumptionRange> ranges, CancellationToken cancellationToken = default);
}
