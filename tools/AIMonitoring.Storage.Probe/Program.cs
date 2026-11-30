using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Storage;

namespace AIMonitoring.Storage.Probe;

internal static class Program
{
    private static readonly SourceKey Source = new(MonitoringDomain.Agent, "probe", "synthetic");
    private static readonly ConsumptionStream Stream = new(Source, "fixture");
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch.AddDays(1);
    private static readonly string Anchor = new('A', 64);

    private static async Task<int> Main(string[] args)
    {
        if (args is ["child", var db, var mode])
        {
            var store = new SqliteConsumptionStore(db);
            if (mode == "uncommitted")
                store.Commit(Stream, 1, "file", 20, Anchor, new BlockingBatch());
            else if (mode == "committed")
            {
                store.Commit(Stream, 1, "file", 20, Anchor, [Event("b")]);
                Console.WriteLine("READY");
                Console.Out.Flush();
                Thread.Sleep(Timeout.Infinite);
            }
            return 2;
        }

        var count = args.Length == 1 && int.TryParse(args[0], NumberStyles.None,
            CultureInfo.InvariantCulture, out var requested) ? requested : 10000;
        if (count is < 1 or > 1000000) throw new ArgumentOutOfRangeException(nameof(args));
        var dir = Path.Combine(Path.GetTempPath(), "aimonitoring-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            await VerifyCrashAsync(Path.Combine(dir, "rollback.db"), "uncommitted", 1);
            await VerifyCrashAsync(Path.Combine(dir, "durable.db"), "committed", 2);
            RunImport(dir, count);
            Console.WriteLine("P2_PROBE_OK");
            return 0;
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static async Task VerifyCrashAsync(string db, string mode, long expected)
    {
        var store = new SqliteConsumptionStore(db);
        store.Commit(Stream, 0, "file", 10, Anchor, [Event("a")]);
        var start = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("child");
        start.ArgumentList.Add(db);
        start.ArgumentList.Add(mode);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Child could not start.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var stderr = child.StandardError.ReadToEndAsync();
        try
        {
            var signal = await child.StandardOutput.ReadLineAsync(timeout.Token);
            if (signal != "READY")
                throw new InvalidOperationException("Crash test child did not reach its checkpoint: " + signal);
        }
        finally
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
        }
        var errors = await stderr;
        if (!string.IsNullOrWhiteSpace(errors)) throw new InvalidOperationException("Child stderr: " + errors);

        var reopened = new SqliteConsumptionStore(db);
        var cursor = reopened.ReadCursor(Stream) ?? throw new InvalidOperationException("Cursor missing.");
        var totals = reopened.ReadTotals(Source, At, At.AddDays(1));
        Require(cursor.Revision == expected && cursor.Offset == expected * 10 &&
            totals.EventCount == expected && totals.InputTokens == expected * 10 &&
            totals.OutputTokens == expected * 3, "Crash consistency failed.");
        // Retry from the recovered cursor, including the possibly committed event.
        var retry = reopened.Commit(Stream, cursor.Revision, "file", 30, Anchor, [Event("b")]);
        Require(retry.Inserted == (expected == 1 ? 1 : 0) &&
            retry.Duplicates == (expected == 1 ? 0 : 1), "Replay after crash failed.");
        Console.WriteLine(JsonSerializer.Serialize(new { scenario = mode, recoveredRevision = cursor.Revision,
            recoveredEvents = totals.EventCount, retry.Inserted, retry.Duplicates }));
    }

    private static void RunImport(string dir, int count)
    {
        var path = Path.Combine(dir, "fixture.jsonl");
        using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
            for (var i = 0; i < count; i++)
                writer.WriteLine(JsonSerializer.Serialize(Event("id-" + i.ToString(CultureInfo.InvariantCulture))));
        var db = Path.Combine(dir, "import.db");
        var store = new SqliteConsumptionStore(db);
        var ingestor = new IncrementalLineIngestor(store);
        var timer = Stopwatch.StartNew();
        var inserted = 0;
        var batches = 0;
        while (true)
        {
            var result = ingestor.Ingest(Stream, path, "identity", Parse, maxLines: 1024);
            if (result.CompleteLines == 0) break;
            inserted += result.Inserted;
            batches++;
        }
        timer.Stop();
        var importMs = timer.Elapsed.TotalMilliseconds;
        var totals = store.ReadTotals(Source, At, At.AddDays(1));
        Require(inserted == count && totals.EventCount == count && totals.InputTokens == count * 10L &&
            totals.OutputTokens == count * 3L, "Import totals mismatch.");
        timer.Restart();
        var noChange = ingestor.Ingest(Stream, path, "identity", Parse, maxLines: 1024);
        timer.Stop();
        Require(noChange.CompleteLines == 0 && noChange.Inserted == 0, "Unchanged file was reimported.");
        var unchangedMs = timer.Elapsed.TotalMilliseconds;
        File.AppendAllText(path, JsonSerializer.Serialize(Event("append")) + "\n", new UTF8Encoding(false));
        timer.Restart();
        var appended = ingestor.Ingest(Stream, path, "identity", Parse, maxLines: 1024);
        timer.Stop();
        Require(appended.Inserted == 1 && appended.CompleteLines == 1, "Append failed.");
        var appendMs = timer.Elapsed.TotalMilliseconds;
        // Force a new file identity and verify every repeated event deduplicates.
        timer.Restart();
        var duplicates = 0;
        while (true)
        {
            var result = ingestor.Ingest(Stream, path, "rotated-identity", Parse, maxLines: 1024);
            if (result.CompleteLines == 0) break;
            Require(result.Inserted == 0, "Replay inserted new events.");
            duplicates += result.Duplicates;
        }
        timer.Stop();
        Require(duplicates == count + 1 && store.ReadTotals(Source, At, At.AddDays(1)).EventCount == count + 1,
            "Replay totals mismatch.");
        Console.WriteLine(JsonSerializer.Serialize(new { scenario = "import", events = count, batches,
            fileBytes = new FileInfo(path).Length, databaseBytes = new FileInfo(db).Length,
            importMs, eventsPerSecond = count * 1000 / Math.Max(importMs, 0.001),
            unchangedMs, appendMs, replayMs = timer.Elapsed.TotalMilliseconds, duplicates }));
    }

    private static ConsumptionEvent? Parse(ReadOnlyMemory<byte> bytes) =>
        JsonSerializer.Deserialize<ConsumptionEvent>(bytes.Span);
    private static ConsumptionEvent Event(string id) => new(id, At, "synthetic", "model", 10, 3, 2, 1);
    private static void Require(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }

    // The second MoveNext occurs after the first row is inserted, inside the real
    // store transaction and before cursor update/commit.
    private sealed class BlockingBatch : IReadOnlyList<ConsumptionEvent>
    {
        public int Count => 2;
        public ConsumptionEvent this[int index] => index switch
        {
            0 => Event("b"), 1 => Event("c"), _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        public IEnumerator<ConsumptionEvent> GetEnumerator()
        {
            yield return this[0];
            Console.WriteLine("READY");
            Console.Out.Flush();
            Thread.Sleep(Timeout.Infinite);
            yield return this[1];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
