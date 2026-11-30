using System.Text;
using AIMonitoring.Core;
using AIMonitoring.Storage;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ConsumptionBatchTests
{
    [Fact]
    public void BatchByteLimitAndBufferBoundaryPreserveCompleteRecords()
    {
        var directory = Path.Combine(Path.GetTempPath(), "aimonitoring-batch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "log");
            // The first newline is at the exact read-buffer boundary;
            // the second line spans two buffers, ending with CRLF.
            var first = new string('a', 65535) + "\n";
            var second = new string('b', 80000) + "\r\n";
            File.WriteAllText(path, first + second + "c\n" + "partial", new UTF8Encoding(false));
            var store = new SqliteConsumptionStore(Path.Combine(directory, "ledger.db"));
            var key = new SourceKey(MonitoringDomain.Agent, "test", "local");
            var stream = new ConsumptionStream(key, "stream");
            var ingestor = new IncrementalLineIngestor(store);
            var now = DateTimeOffset.UnixEpoch;
            ConsumptionEvent Parse(ReadOnlyMemory<byte> bytes) =>
                new(((char)bytes.Span[0]).ToString(), now, "session", null, bytes.Length, 0);
            var result = ingestor.Ingest(stream, path, "file", Parse, maxLineBytes: 90000, maxBatchBytes: 90000);
            Assert.Equal(2, result.CompleteLines);
            Assert.Equal((long)Encoding.UTF8.GetByteCount(first + second), result.Cursor!.Offset);
            var next = ingestor.Ingest(stream, path, "file", Parse, maxLineBytes: 90000, maxBatchBytes: 90000);
            Assert.Equal(1, next.CompleteLines);
            Assert.Equal((long)Encoding.UTF8.GetByteCount(first + second + "c\n"), next.Cursor!.Offset);
            Assert.Equal(145536L, store.ReadTotals(key, now, now.AddDays(1)).InputTokens);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
