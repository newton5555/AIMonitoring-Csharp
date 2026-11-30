using System.Security.Cryptography;
using System.Text;
using AIMonitoring.Core;
using AIMonitoring.Storage;

namespace AIMonitoring.Agents.Codex;

public sealed record CodexScanResult(int Files, int FailedFiles, int DeferredFiles, long CompleteLines,
    long Inserted, long Duplicates, ConsumptionTotals Totals);

/// <summary>Explicit local rollout import. No network, credentials, or raw content output.
/// A failed file does not prevent other files from being processed.</summary>
public sealed class CodexConsumptionScanner(IConsumptionStore store)
{
    public CodexScanResult Scan(string codexHome, SourceKey source, int maxBatchesPerFile = 64,
        CancellationToken cancellationToken = default)
    {
        if (source.Domain != MonitoringDomain.Agent || source.Provider != "codex")
            throw new ArgumentException("Codex agent source required.", nameof(source));
        if (maxBatchesPerFile is < 1 or > 1024)
            throw new ArgumentOutOfRangeException(nameof(maxBatchesPerFile));
        var home = Path.GetFullPath(codexHome);
        if (!Directory.Exists(home)) throw new DirectoryNotFoundException("Codex home does not exist.");
        var ingestor = new IncrementalLineIngestor(store);
        int files = 0, failed = 0, deferred = 0;
        long lines = 0, inserted = 0, duplicates = 0;
        foreach (var directory in new[] { "sessions", "archived_sessions" })
        {
            var root = Path.Combine(home, directory);
            if (!Directory.Exists(root)) continue;
            foreach (var path in Directory.EnumerateFiles(root, "*.jsonl", new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
            }))
            {
                cancellationToken.ThrowIfCancellationRequested();
                files++;
                try
                {
                    // Path identity is private: persist only its hash. Creation time is
                    // a best-effort replacement hint, not an OS-level inode/file ID.
                    var relative = Path.GetRelativePath(home, path).Replace('\\', '/');
                    if (OperatingSystem.IsWindows()) relative = relative.ToUpperInvariant();
                    var stream = new ConsumptionStream(source, Convert.ToHexString(
                        SHA256.HashData(Encoding.UTF8.GetBytes(relative))));
                    var identity = relative + ":" + File.GetCreationTimeUtc(path).Ticks;
                    var drained = false;
                    for (var batch = 0; batch < maxBatchesPerFile; batch++)
                    {
                        var result = ingestor.IngestStateful(stream, path, identity,
                            state => new CodexRolloutParser(state), maxLines: 1024,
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
                    // Never log transcript lines or filesystem paths.
                    failed++;
                }
            }
        }
        var totals = store.ReadTotals(source, DateTimeOffset.MinValue, DateTimeOffset.MaxValue, cancellationToken);
        return new(files, failed, deferred, lines, inserted, duplicates, totals);
    }
}
