using System.Text.Json;
using AIMonitoring.Agents.Codex;
using AIMonitoring.Core;
using AIMonitoring.Storage;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class CodexBudgetTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-budget-" + Guid.NewGuid().ToString("N"));
    private static readonly SourceKey Source = new(MonitoringDomain.Agent, "codex", "fixture");
    private string Home => Path.Combine(_dir, "home");
    private SqliteConsumptionStore Store() => new(Path.Combine(_dir, "ledger.db"));

    [Fact]
    public void OneBatchPerPassReachesEveryFileAndResumesWithoutRecounting()
    {
        for (var i = 0; i < 7; i++) Write(i);
        var scanner = new CodexConsumptionScanner(Store());
        var budget = new CodexScanBudget(1, 4, TimeSpan.FromSeconds(5));
        string? next = null;
        for (var i = 0; i < 7; i++)
        {
            var scan = scanner.ScanBudgeted(Home, Source, budget, next);
            Assert.Equal(7, scan.Files);
            Assert.Equal(1, scan.AttemptedBatches);
            Assert.Equal(1L, scan.Inserted);
            Assert.Equal(i + 1L, scan.Totals.EventCount);
            Assert.Equal(7, scan.DeferredFiles); // no extra EOF probe allowed in this pass
            next = scan.Continuation;
            Assert.NotNull(next);
        }
        for (var i = 0; i < 7; i++)
        {
            var scan = scanner.ScanBudgeted(Home, Source, budget, next);
            Assert.Equal(1, scan.AttemptedBatches);
            Assert.Equal(0L, scan.Inserted);
            Assert.Equal(7L, scan.Totals.EventCount);
            Assert.Equal(6, scan.DeferredFiles);
            next = scan.Continuation;
        }
    }

    [Fact]
    public void LargeAndBrokenFilesCannotMonopolizeBudget()
    {
        Write(0, 2200);
        Write(1);
        Write(2, invalid: true);
        var scanner = new CodexConsumptionScanner(Store());
        var budget = new CodexScanBudget(1, 4);
        string? next = null;
        var failureCount = 0;
        for (var i = 0; i < 3; i++)
        {
            var result = scanner.ScanBudgeted(Home, Source, budget, next);
            Assert.Equal(1, result.AttemptedBatches);
            failureCount += result.FailedFiles;
            next = result.Continuation;
        }
        Assert.Equal(1, failureCount);
        Assert.Equal(1024L, Store().ReadTotals(Source, DateTimeOffset.MinValue, DateTimeOffset.MaxValue).EventCount);
    }

    [Fact]
    public void MissingContinuationFileStillVisitsRemainingFiles()
    {
        for (var i = 0; i < 3; i++) Write(i);
        var scanner = new CodexConsumptionScanner(Store());
        var first = scanner.ScanBudgeted(Home, Source, new(1, 1));
        Assert.NotNull(first.Continuation);
        // Remove every old candidate and create a new file. The continuation is
        // still meaningful as a sort boundary, even if the file is gone.
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Home, "sessions"))) File.Delete(file);
        Write(4);
        var second = scanner.ScanBudgeted(Home, Source, new(1, 1), first.Continuation);
        Assert.Equal(1, second.Files);
        Assert.Equal(1L, second.Inserted);
        Assert.Equal(2L, second.Totals.EventCount);
    }

    private void Write(int id, int events = 1, bool invalid = false)
    {
        var root = Path.Combine(Home, "sessions");
        Directory.CreateDirectory(root);
        using var writer = File.CreateText(Path.Combine(root, id + ".jsonl"));
        if (invalid) { writer.WriteLine("broken json"); return; }
        writer.WriteLine(JsonSerializer.Serialize(new { type = "session_meta", payload = new { id = "s" + id } }));
        for (var i = 1; i <= events; i++)
            writer.WriteLine(JsonSerializer.Serialize(new
            {
                type = "event_msg", timestamp = DateTimeOffset.UnixEpoch.AddSeconds(i),
                payload = new { type = "token_count", info = new
                {
                    last_token_usage = new { input_tokens = 1, output_tokens = 1 },
                    total_token_usage = new { input_tokens = i, output_tokens = i }
                }}
            }));
    }
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
