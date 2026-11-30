using AIMonitoring.Core;

namespace AIMonitoring.Agents.Codex;

/// <summary>Separate fast session polling from slow consumption ingestion.</summary>
public sealed class CodexSessionSource : IAgentSource
{
    private readonly string _home;
    private readonly TimeProvider _clock;
    private readonly CodexSessionScanner _scanner = new();
    private readonly LocalProcessSource _processes = new("codex", "codex");

    public CodexSessionSource(string codexHome, string subject, TimeProvider? clock = null,
        TimeSpan? interval = null)
    {
        _home = Path.GetFullPath(codexHome);
        _clock = clock ?? TimeProvider.System;
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        Key = new(MonitoringDomain.Agent, "codex", subject + "/sessions");
        Interval = interval ?? TimeSpan.FromSeconds(10);
    }
    public SourceKey Key { get; }
    public TimeSpan Interval { get; }

    public async ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
    {
        var processes = (AgentObservation)await _processes.CollectAsync(cancellationToken);
        var scan = _scanner.Scan(_home, _clock.GetUtcNow(), cancellationToken: cancellationToken);
        return new AgentObservation(_clock.GetUtcNow(), scan.Sessions, null, null)
        {
            Processes = processes.Processes,
            Coverage = scan.Coverage
        };
    }
}

public sealed class CodexConsumptionSource : IAgentSource
{
    private readonly string _home;
    private readonly TimeProvider _clock;
    private readonly CodexConsumptionScanner _scanner;
    private readonly CodexScanBudget _budget;
    private string? _continuation;
    public CodexConsumptionSource(string codexHome, SourceKey key, IConsumptionStore store,
        TimeProvider? clock = null, TimeSpan? interval = null, CodexScanBudget? budget = null)
    {
        if (key.Domain != MonitoringDomain.Agent || key.Provider != "codex" ||
            string.IsNullOrWhiteSpace(key.Subject)) throw new ArgumentException("Codex source key required.", nameof(key));
        _home = Path.GetFullPath(codexHome);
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
