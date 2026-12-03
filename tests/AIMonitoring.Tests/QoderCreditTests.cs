using System.Text;
using AIMonitoring.Agents.Qoder;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QoderCreditTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aim-qoder-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
    private static string Row(string id, string credits = "0.125", bool billable = true) =>
        $$$$"""{"type":"assistant","timestamp":"2026-12-01T01:00:00Z","message":{"usage":{"request_id":"{{{{id}}}}","credits":{{{{credits}}}},"original_credits":0.25,"billable":{{{{(billable ? "true" : "false")}}}},"input_tokens":0,"output_tokens":0}}}""";

    [Fact]
    public void ParserPreservesDecimalAndBillableWithoutInventingTokens()
    {
        var entry = Assert.IsType<QoderCreditEvent>(QoderCreditParser.Parse(Encoding.UTF8.GetBytes(Row("test-id", "0.123456789", false))));
        Assert.Equal(0.123456789m, entry.Credits);
        Assert.Equal(0.25m, entry.OriginalCredits);
        Assert.False(entry.Billable);
        Assert.NotEqual("test-id", entry.RequestKey);
        Assert.Equal(64, entry.RequestKey.Length);
        Assert.Null(QoderCreditParser.Parse(Encoding.UTF8.GetBytes("""{"type":"user","message":{"usage":{}}}""")));
        Assert.Throws<InvalidDataException>(() => QoderCreditParser.Parse(Encoding.UTF8.GetBytes(Row("x", "-1"))));
    }

    [Fact]
    public void AppendReplayAndEditionIsolation()
    {
        var projects = Directory.CreateDirectory(Path.Combine(_root, "projects")).FullName;
        var file = Path.Combine(projects, "log.jsonl");
        File.WriteAllText(file, Row("a") + Environment.NewLine + Row("b", "0.375", false));
        var db = Path.Combine(_root, "credits.db");
        var ledger = new QoderCreditLedger(db);
        var scanner = new QoderCreditScanner(_root, QoderEdition.Global, ledger);
        Assert.False(scanner.Scan().Complete);
        Assert.Equal(1, ledger.Read(QoderEdition.Global, Start, Start.AddDays(1)).Requests);
        File.AppendAllText(file, Environment.NewLine + Row("a") + Environment.NewLine);
        Assert.True(scanner.Scan().Complete);
        var reopened = new QoderCreditLedger(db);
        var total = reopened.Read(QoderEdition.Global, Start, Start.AddDays(1));
        Assert.Equal(0.5m, total.Credits);
        Assert.Equal(0.125m, total.BillableCredits);
        Assert.Equal(0.375m, total.NonBillableCredits);
        Assert.Equal(2, total.Requests);
        Assert.Equal(1, total.BillableRequests);
        Assert.Equal(0, new QoderCreditScanner(_root, QoderEdition.Global, reopened).Scan().CompleteLines);
        Assert.Equal(0, reopened.Read(QoderEdition.China, Start, Start.AddDays(1)).Requests);
        Assert.True(new QoderCreditScanner(_root, QoderEdition.China, reopened).Scan().Complete);
        Assert.Equal(2, reopened.Read(QoderEdition.China, Start, Start.AddDays(1)).Requests);
        File.WriteAllText(file, Row("a") + Environment.NewLine);
        Assert.True(scanner.Scan().Complete);
        Assert.Equal(2, reopened.Read(QoderEdition.Global, Start, Start.AddDays(1)).Requests);
    }

    [Fact]
    public void ConflictRollsBackBatch()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "projects")).FullName;
        var file = Path.Combine(dir, "log.jsonl");
        var ledger = new QoderCreditLedger(Path.Combine(_root, "credits.db"));
        var scanner = new QoderCreditScanner(_root, QoderEdition.Global, ledger);
        File.WriteAllText(file, Row("a") + Environment.NewLine);
        Assert.True(scanner.Scan().Complete);
        File.AppendAllText(file, Row("b") + Environment.NewLine + Row("a", "0.75") + Environment.NewLine);
        Assert.Equal(1, scanner.Scan().FailedFiles);
        Assert.Equal(1, ledger.Read(QoderEdition.Global, Start, Start.AddDays(1)).Requests);
    }

    [Fact]
    public void LargeFileDrainsSeveralBatchesInOnePass()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "projects")).FullName;
        var file = Path.Combine(dir, "log.jsonl");
        File.WriteAllLines(file, Enumerable.Range(0, 5000).Select(i => Row("request-" + i)));
        var ledger = new QoderCreditLedger(Path.Combine(_root, "credits.db"));
        var scanner = new QoderCreditScanner(_root, QoderEdition.Global, ledger);
        var scan = scanner.Scan(TimeSpan.FromSeconds(30));
        Assert.True(scan.Complete);
        Assert.Equal(5000, scan.CompleteLines);
        Assert.Equal(5000, ledger.Read(QoderEdition.Global, Start, Start.AddDays(1)).Requests);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
