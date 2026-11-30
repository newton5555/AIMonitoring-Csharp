using System.Security.Cryptography;
using AIMonitoring.Core;

namespace AIMonitoring.Storage;

public sealed record IngestionResult(ConsumptionCursor? Cursor, int CompleteLines, int Inserted,
    int Duplicates, bool Restarted);

/// <summary>Bounded UTF-8 newline-delimited ingestion. Only complete lines advance the checkpoint.
/// Parser must supply stable event IDs and additive token deltas, or null for intentionally ignored lines.
/// Malformed/oversized records fail the whole batch; no silent data loss.</summary>
public sealed class IncrementalLineIngestor(IConsumptionStore store)
{
    private const int AnchorSize = 4096;

    public IngestionResult Ingest(ConsumptionStream stream, string path, string fileIdentity,
        Func<ReadOnlyMemory<byte>, ConsumptionEvent?> parse, int maxLines = 256,
        int maxLineBytes = 4 * 1024 * 1024, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileIdentity);
        ArgumentNullException.ThrowIfNull(parse);
        if (maxLines is < 1 or > 10000 || maxLineBytes is < 1 or > 16 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maxLines));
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

        var start = offset;
        var startAnchor = HashAnchor(file, start);
        file.Position = start;
        var length = file.Length; // Do not chase a concurrently growing file forever.
        var events = new List<ConsumptionEvent>();
        using var line = new MemoryStream();
        var completeLines = 0;
        while (file.Position < length && completeLines < maxLines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var value = file.ReadByte();
            if (value == -1) break;
            if (value == '\n')
            {
                var count = checked((int)line.Length);
                var bytes = line.GetBuffer();
                if (count > 0 && bytes[count - 1] == '\r') count--;
                var entry = parse(bytes.AsMemory(0, count));
                if (entry is not null) events.Add(entry);
                offset = file.Position;
                completeLines++;
                line.SetLength(0);
            }
            else
            {
                if (line.Length >= maxLineBytes) throw new InvalidDataException("Log line exceeds configured limit.");
                line.WriteByte((byte)value);
            }
        }
        if (completeLines == 0 && !restarted)
            return new(cursor, 0, 0, 0, false);
        if (file.Length < offset || HashAnchor(file, start) != startAnchor)
            throw new IOException("Input file changed during ingestion; retry.");
        var anchor = HashAnchor(file, offset);
        cancellationToken.ThrowIfCancellationRequested();
        var result = store.Commit(stream, cursor?.Revision ?? 0, incarnation, offset, anchor, events, cancellationToken);
        return new(result.Cursor, completeLines, result.Inserted, result.Duplicates, restarted);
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
