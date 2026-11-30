using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AIMonitoring.Core;

namespace AIMonitoring.Storage;

public sealed record LogScanResult(int Files, int FailedFiles, int DeferredFiles, long CompleteLines,
    long Inserted, long Duplicates, ConsumptionTotals Totals)
{
    public int AttemptedBatches { get; init; }
    /// <summary>Opaque stream hash for the next bounded pass; not a file path or a durable checkpoint.</summary>
    public string? Continuation { get; init; }
}

/// <summary>Limits batch attempts (including unchanged and failed files) and soft ingestion time.
/// Directory enumeration and one in-flight batch are not interruptible by this soft time budget.</summary>
public sealed record LogScanBudget(int MaxBatches = 64, int MaxBatchesPerFile = 4,
    TimeSpan? MaxIngestionTime = null);

/// <summary>Explicit local rollout import. No network, credentials, or raw content output.
/// A failed file does not prevent other files from being processed.</summary>
public sealed class IncrementalLogScanner(IConsumptionStore store, string provider,
    IReadOnlyList<string> roots, Func<string?, IConsumptionLineParser> createParser)
{
    private sealed record Candidate(string Path, string Relative, string StreamId);

    public LogScanResult Scan(string logHome, SourceKey source, int maxBatchesPerFile = 64,
        CancellationToken cancellationToken = default) =>
        ScanCore(logHome, source, maxBatchesPerFile, null, null, cancellationToken);

    /// <summary>Round-robin pass ordered by stable stream hash. Resume after the last attempted file,
    /// even if it still has unread data. A deleted continuation file is handled by hash ordering.</summary>
    public LogScanResult ScanBudgeted(string logHome, SourceKey source, LogScanBudget budget,
        string? continuation = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(budget);
        var duration = budget.MaxIngestionTime ?? TimeSpan.FromSeconds(5);
        if (budget.MaxBatches is < 1 or > 10000 || duration <= TimeSpan.Zero || duration > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(budget));
        if (continuation is not null && (continuation.Length != 64 || !continuation.All(Uri.IsHexDigit)))
            throw new ArgumentException("Invalid continuation.", nameof(continuation));
        return ScanCore(logHome, source, budget.MaxBatchesPerFile, budget with { MaxIngestionTime = duration },
            continuation, cancellationToken);
    }

    private LogScanResult ScanCore(string logHome, SourceKey source, int maxBatchesPerFile,
        LogScanBudget? budget, string? continuation, CancellationToken cancellationToken)
    {
        if (source.Domain != MonitoringDomain.Agent || source.Provider != provider)
            throw new ArgumentException("Matching agent source required.", nameof(source));
        if (maxBatchesPerFile is < 1 or > 1024)
            throw new ArgumentOutOfRangeException(nameof(maxBatchesPerFile));
        var home = Path.GetFullPath(logHome);
        if (!Directory.Exists(home)) throw new DirectoryNotFoundException("Log home does not exist.");
        var candidates = new List<Candidate>();
        foreach (var directory in roots)
        {
            var root = Path.Combine(home, directory);
            if (!Directory.Exists(root)) continue;
            // Do not traverse a linked root or linked descendants.
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked log root is not supported.");
            foreach (var path in Directory.EnumerateFiles(root, "*.jsonl", new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
            }))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(home, path).Replace('\\', '/');
                if (OperatingSystem.IsWindows()) relative = relative.ToUpperInvariant();
                candidates.Add(new(path, relative, Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(relative)))));
            }
        }

        var start = 0;
        if (budget is not null)
        {
            candidates.Sort((a, b) => StringComparer.Ordinal.Compare(a.StreamId, b.StreamId));
            if (continuation is not null)
            {
                start = candidates.FindIndex(x => StringComparer.Ordinal.Compare(x.StreamId, continuation) > 0);
                if (start < 0) start = 0;
            }
        }
        var ingestor = new IncrementalLineIngestor(store);
        int failed = 0, deferred = 0, visited = 0, attempts = 0;
        long lines = 0, inserted = 0, duplicates = 0;
        var timer = Stopwatch.StartNew();
        var next = continuation;
        bool Exhausted() => budget is not null &&
            (attempts >= budget.MaxBatches ||
             (attempts > 0 && timer.Elapsed >= budget.MaxIngestionTime!.Value));
        for (var i = 0; i < candidates.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Exhausted()) break;
            var candidate = candidates[(start + i) % candidates.Count];
            visited++;
            next = candidate.StreamId;
            var beforeAttempts = attempts;
            try
            {
                // On Linux GetCreationTimeUtc may fall back to a mutable inode timestamp
                // when birth time is unavailable. An append must not invalidate the cursor.
                // Use the logical path plus the ingestor's truncation/anchor checks there.
                // On Windows/macOS creation time remains a best-effort replacement hint.
                var identity = OperatingSystem.IsLinux()
                    ? candidate.Relative + ":linux-path-anchor-v1"
                    : candidate.Relative + ":" + File.GetCreationTimeUtc(candidate.Path).Ticks;
                var stream = new ConsumptionStream(source, candidate.StreamId);
                var drained = false;
                for (var batch = 0; batch < maxBatchesPerFile && !Exhausted(); batch++)
                {
                    attempts++;
                    var result = ingestor.IngestStateful(stream, candidate.Path, identity,
                        createParser, maxLines: 1024,
                        maxLineBytes: 16 * 1024 * 1024, cancellationToken: cancellationToken,
                        maxBatchBytes: 16 * 1024 * 1024);
                    lines += result.CompleteLines;
                    inserted += result.Inserted;
                    duplicates += result.Duplicates;
                    if (result.CompleteLines == 0) { drained = true; break; }
                }
                if (!drained) deferred++;
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or
                System.Text.Json.JsonException or EventConflictException or CursorConflictException)
            {
                // Even failure before ingestion consumes a slot.
                if (attempts == beforeAttempts) attempts++;
                failed++;
            }
        }
        deferred += candidates.Count - visited;
        var totals = store.ReadTotals(source, DateTimeOffset.MinValue, DateTimeOffset.MaxValue, cancellationToken);
        return new(candidates.Count, failed, deferred, lines, inserted, duplicates, totals)
        {
            AttemptedBatches = attempts,
            Continuation = budget is null || candidates.Count == 0 ? null : next
        };
    }
}
