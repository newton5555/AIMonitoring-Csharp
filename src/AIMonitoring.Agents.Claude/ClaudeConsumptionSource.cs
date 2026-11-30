using AIMonitoring.Core;
using AIMonitoring.Storage;

namespace AIMonitoring.Agents.Claude;

public sealed class ClaudeConsumptionScanner(IConsumptionStore store)
{
    private readonly IncrementalLogScanner _scanner = new(store, "claude", ["projects"],
        state => new ClaudeTranscriptParser(state));
    public LogScanResult Scan(string claudeHome, SourceKey source, int maxBatchesPerFile = 64,
        CancellationToken cancellationToken = default) =>
        _scanner.Scan(claudeHome, source, maxBatchesPerFile, cancellationToken);

    public LogScanResult ScanBudgeted(string claudeHome, SourceKey source, LogScanBudget budget,
        string? continuation = null, CancellationToken cancellationToken = default) =>
        _scanner.ScanBudgeted(claudeHome, source, budget, continuation, cancellationToken);
}

public sealed class ClaudeConsumptionSource : IAgentSource
{
    private readonly string _home;
    private readonly TimeProvider _clock;
    private readonly ClaudeConsumptionScanner _scanner;
    private readonly LogScanBudget _budget;
    private string? _continuation;

    public ClaudeConsumptionSource(string claudeHome, SourceKey key, IConsumptionStore store,
        TimeProvider? clock = null, TimeSpan? interval = null, LogScanBudget? budget = null)
    {
        if (key.Domain != MonitoringDomain.Agent || key.Provider != "claude" ||
            string.IsNullOrWhiteSpace(key.Subject)) throw new ArgumentException("Claude agent source required.", nameof(key));
        _home = Path.GetFullPath(claudeHome);
        _clock = clock ?? TimeProvider.System;
        _scanner = new(store);
        _budget = budget ?? new();
        Key = key;
        Interval = interval ?? TimeSpan.FromSeconds(60);
    }

    public SourceKey Key { get; }
    public TimeSpan Interval { get; }
    public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        var scan = _scanner.ScanBudgeted(_home, Key, _budget, _continuation, cancellationToken);
        _continuation = scan.Continuation;
        return ValueTask.FromResult<Observation>(new AgentObservation(_clock.GetUtcNow(), [],
            scan.Totals.InputTokens, scan.Totals.OutputTokens)
        {
            RecordedConsumption = scan.Totals,
            Coverage = new(scan.Files, scan.FailedFiles, scan.DeferredFiles)
        });
    }
}
