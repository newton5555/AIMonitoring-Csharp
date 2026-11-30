using AIMonitoring.Core;
using AIMonitoring.Storage;

namespace AIMonitoring.Agents.Codex;

public sealed record CodexScanResult(int Files, int FailedFiles, int DeferredFiles, long CompleteLines,
    long Inserted, long Duplicates, ConsumptionTotals Totals)
{
    public int AttemptedBatches { get; init; }
    public string? Continuation { get; init; }
}

public sealed record CodexScanBudget(int MaxBatches = 64, int MaxBatchesPerFile = 4,
    TimeSpan? MaxIngestionTime = null);

/// <summary>Codex compatibility facade over the shared incremental log scanner.</summary>
public sealed class CodexConsumptionScanner(IConsumptionStore store)
{
    private readonly IncrementalLogScanner _scanner = new(store, "codex", ["sessions", "archived_sessions"],
        state => new CodexRolloutParser(state));

    public CodexScanResult Scan(string codexHome, SourceKey source, int maxBatchesPerFile = 64,
        CancellationToken cancellationToken = default) =>
        Convert(_scanner.Scan(codexHome, source, maxBatchesPerFile, cancellationToken));

    public CodexScanResult ScanBudgeted(string codexHome, SourceKey source, CodexScanBudget budget,
        string? continuation = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(budget);
        return Convert(_scanner.ScanBudgeted(codexHome, source,
            new(budget.MaxBatches, budget.MaxBatchesPerFile, budget.MaxIngestionTime),
            continuation, cancellationToken));
    }

    private static CodexScanResult Convert(LogScanResult result) =>
        new(result.Files, result.FailedFiles, result.DeferredFiles, result.CompleteLines,
            result.Inserted, result.Duplicates, result.Totals)
        { AttemptedBatches = result.AttemptedBatches, Continuation = result.Continuation };
}
