using System.Security.Cryptography;
using AIMonitoring.Core;

namespace AIMonitoring.Storage;

public sealed record IngestionResult(ConsumptionCursor? Cursor, int CompleteLines, int Inserted,
    int Duplicates, bool Restarted);

/// <summary>Bounded UTF-8 newline-delimited ingestion. Only complete lines advance the checkpoint.
/// Parser must supply stable event IDs and additive token deltas, or null for intentionally ignored lines.
/// Malformed/oversized records fail the whole batch; no silent data loss.</summary>
public interface IConsumptionLineParser
{
    ConsumptionEvent? Parse(ReadOnlyMemory<byte> line);
    // Persist only minimal parser metadata, never raw log content or credentials.
    string? CaptureState();
}

public sealed class IncrementalLineIngestor(IConsumptionStore store)
{
    private const int AnchorSize = 4096;

    public IngestionResult Ingest(ConsumptionStream stream, string path, string fileIdentity,
        Func<ReadOnlyMemory<byte>, ConsumptionEvent?> parse, int maxLines = 256,
        int maxLineBytes = 4 * 1024 * 1024, CancellationToken cancellationToken = default,
        int maxBatchBytes = 8 * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(parse);
        return IngestStateful(stream, path, fileIdentity, state =>
        {
            if (state is not null) throw new InvalidOperationException("Stateful cursor requires a stateful parser.");
            return new StatelessParser(parse);
        }, maxLines, maxLineBytes, cancellationToken, maxBatchBytes);
    }

    public IngestionResult IngestStateful(ConsumptionStream stream, string path, string fileIdentity,
        Func<string?, IConsumptionLineParser> createParser, int maxLines = 256,
        int maxLineBytes = 4 * 1024 * 1024, CancellationToken cancellationToken = default,
        int maxBatchBytes = 8 * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileIdentity);
        ArgumentNullException.ThrowIfNull(createParser);
        if (maxLines is < 1 or > 10000 || maxLineBytes is < 1 or > 16 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maxLines));
        if (maxBatchBytes < maxLineBytes || maxBatchBytes > 64 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maxBatchBytes));
        cancellationToken.ThrowIfCancellationRequested();
        var cursor = store.ReadCursor(stream, cancellationToken);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);

        // Persist caller identity and a local generation; identity must remain stable
        // across reopen and change when the actual file is replaced.
        var prefix = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fileIdentity))) + ":";
        var offset = cursor?.Offset ?? 0;
        var incarnation = cursor?.Incarnation ?? prefix + Guid.NewGuid().ToString("N");
        var restarted = cursor is not null && (!incarnation.StartsWith(prefix, StringComparison.Ordinal) ||
            file.Length < offset || !string.Equals(HashAnchor(file, offset), cursor.Anchor, StringComparison.Ordinal));
        if (restarted)
        {
            offset = 0;
            incarnation = prefix + Guid.NewGuid().ToString("N");
        }

        var parser = createParser(restarted ? null : cursor?.ParserState);
        var start = offset;
        var startAnchor = HashAnchor(file, start);
        file.Position = start;
        var length = file.Length; // Do not chase a concurrently growing file forever.
        var events = new List<ConsumptionEvent>();
        using var line = new MemoryStream();
        var buffer = new byte[64 * 1024];
        var completeLines = 0;
        var position = start;
        while (position < length && completeLines < maxLines &&
               (completeLines == 0 || offset - start < maxBatchBytes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = file.Read(buffer, 0, (int)Math.Min(buffer.Length, length - position));
            if (read == 0) break;
            var index = 0;
            while (index < read && completeLines < maxLines &&
                   (completeLines == 0 || offset - start < maxBatchBytes))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var lf = Array.IndexOf(buffer, (byte)'\n', index, read - index);
                var count = (lf < 0 ? read : lf) - index;
                if (line.Length + count > maxLineBytes)
                    throw new InvalidDataException("Log line exceeds configured limit.");
                line.Write(buffer, index, count);
                position += count;
                index += count;
                if (lf < 0) continue;
                index++;
                position++;
                var bytes = line.GetBuffer();
                var lineCount = checked((int)line.Length);
                if (lineCount > 0 && bytes[lineCount - 1] == '\r') lineCount--;
                var entry = parser.Parse(bytes.AsMemory(0, lineCount));
                if (entry is not null) events.Add(entry);
                offset = position;
                completeLines++;
                line.SetLength(0);
            }
        }
        if (completeLines == 0 && !restarted)
            return new(cursor, 0, 0, 0, false);
        if (file.Length < offset || HashAnchor(file, start) != startAnchor)
            throw new IOException("Input file changed during ingestion; retry.");
        var anchor = HashAnchor(file, offset);
        cancellationToken.ThrowIfCancellationRequested();
        var result = store.Commit(stream, cursor?.Revision ?? 0, incarnation, offset, anchor, events, cancellationToken, parser.CaptureState());
        return new(result.Cursor, completeLines, result.Inserted, result.Duplicates, restarted);
    }

    private sealed class StatelessParser(Func<ReadOnlyMemory<byte>, ConsumptionEvent?> parse) : IConsumptionLineParser
    {
        public ConsumptionEvent? Parse(ReadOnlyMemory<byte> line) => parse(line);
        public string? CaptureState() => null;
    }

    private static string HashAnchor(FileStream file, long offset)
    {
        var count = (int)Math.Min(offset, AnchorSize);
        var bytes = new byte[count];
        file.Position = offset - count;
        file.ReadExactly(bytes);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}
