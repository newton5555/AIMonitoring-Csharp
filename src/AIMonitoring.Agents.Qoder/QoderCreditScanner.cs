using System.Diagnostics;
using System.Security.Cryptography;
using System.Globalization;
using System.Text.Json;

namespace AIMonitoring.Agents.Qoder;

public sealed record QoderCreditScan(int DiscoveredFiles, int FailedFiles, int DeferredFiles, long CompleteLines)
{
    public bool Complete => FailedFiles == 0 && DeferredFiles == 0;
}

/// <summary>Read-only, bounded incremental scanner; never starts CLI or opens auth files.</summary>
public sealed class QoderCreditScanner(string home, QoderEdition edition, QoderCreditLedger ledger)
{
    private const int MaxLineBytes = 16 * 1024 * 1024;
    private const int MaxBatchBytes = 16 * 1024 * 1024;
    private string? _continuation;

    public QoderCreditScan Scan(TimeSpan? budget = null, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(edition)) throw new ArgumentException("Invalid Qoder edition.");
        var duration = budget ?? TimeSpan.FromSeconds(5);
        if (duration <= TimeSpan.Zero || duration > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(budget));
        var root = Path.GetFullPath(Path.Combine(home, "projects"));
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Qoder projects unavailable.");
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked Qoder root unsupported.");
        var candidates = Directory.EnumerateFiles(root, "*.jsonl", new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
        }).Select(path =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar,'/');
            if (OperatingSystem.IsWindows()) relative = relative.ToUpperInvariant();
            return (Path: path, Key: QoderCreditParser.Hash(relative));
        }).OrderBy(x => x.Key, StringComparer.Ordinal).ToArray();
        var start = _continuation is null ? 0 : Array.FindIndex(candidates, c =>
            StringComparer.Ordinal.Compare(c.Key, _continuation) > 0);
        if (start < 0) start = 0;
        var timer = Stopwatch.StartNew();
        int visited = 0, failed = 0, deferred = 0;
        long lines = 0;
        for (int i = 0; i < candidates.Length && (i == 0 || timer.Elapsed < duration); i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = candidates[(start + i) % candidates.Length];
            visited++;
            _continuation = candidate.Key;
            try
            {
                // Bound work per file as well as globally; large historical logs must make
                // progress on each pass instead of waiting one minute for every 2,048 lines.
                bool pending = true;
                for (int batch = 0; batch < 32 && (batch == 0 || timer.Elapsed < duration); batch++)
                {
                    var result = Ingest(candidate.Path, candidate.Key, cancellationToken);
                    lines += result.Lines;
                    pending = result.Pending;
                    if (!pending || result.Lines == 0) break;
                }
                if (pending) deferred++;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or Microsoft.Data.Sqlite.SqliteException)
            { failed++; }
        }
        return new(candidates.Length, failed, deferred + candidates.Length - visited, lines);
    }

    private (int Lines, bool Pending) Ingest(string path, string stream, CancellationToken cancellationToken)
    {
        var cursor = ledger.ReadCursor(edition, stream);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            64 * 1024, FileOptions.SequentialScan);
        var identity = OperatingSystem.IsLinux() ? stream : stream + ":" + File.GetCreationTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture);
        var start = cursor?.Offset ?? 0;
        var restarted = cursor is not null && (identity != cursor.Identity || start > file.Length || Anchor(file, start) != cursor.Anchor);
        if (restarted) start = 0;
        var initialAnchor = Anchor(file, start);
        file.Position = start;
        var length = file.Length;
        long position = start, offset = start;
        int count = 0;
        var events = new List<QoderCreditEvent>();
        var buffer = new byte[64 * 1024];
        using var line = new MemoryStream();
        while (position < length && count < 2048 && offset - start < MaxBatchBytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = file.Read(buffer, 0, (int)Math.Min(buffer.Length, length - position));
            if (read == 0) break;
            for (int i = 0; i < read && count < 2048 && offset - start < MaxBatchBytes;)
            {
                var lf = Array.IndexOf(buffer, (byte)10, i, read - i);
                int take = (lf < 0 ? read : lf) - i;
                if (line.Length + take > MaxLineBytes) throw new InvalidDataException("Qoder log line too large.");
                line.Write(buffer, i, take);
                position += take;
                i += take;
                if (lf < 0) continue;
                i++; position++;
                int size = checked((int)line.Length);
                var bytes = line.GetBuffer();
                if (size > 0 && bytes[size - 1] == 13) size--;
                if (QoderCreditParser.Parse(bytes.AsMemory(0,size)) is { } entry) events.Add(entry);
                line.SetLength(0);
                offset = position;
                count++;
            }
        }
        if (file.Length < offset || Anchor(file,start) != initialAnchor)
            throw new IOException("Qoder log changed during collection.");
        if (count > 0 || restarted)
            ledger.Commit(edition,stream,cursor,identity,offset,Anchor(file,offset),events,cancellationToken);
        return (count, offset < file.Length);
    }

    private static string Anchor(FileStream file, long offset)
    {
        var bytes = new byte[(int)Math.Min(offset, 4096)];
        file.Position = offset - bytes.Length;
        file.ReadExactly(bytes);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}
