using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using AIMonitoring.Core;

namespace AIMonitoring.Subscriptions.Antigravity;

public sealed class GeminiQuotaAuthorizationRequiredException() : InvalidOperationException("AGY local quota endpoint requires authorization.");
public sealed class GeminiQuotaNoListenerException() : InvalidOperationException("No listener owned by the configured AGY CLI installations.");
public sealed class GeminiQuotaEndpointUnavailableException() : InvalidOperationException("No readable native AGY Gemini quota endpoint.");
public sealed class GeminiQuotaCacheUnavailableException() : InvalidOperationException("Gemini quota cache unavailable or stale.");
public sealed class GeminiQuotaAmbiguousException() : InvalidOperationException("Multiple distinct AGY quota responses; select an explicit installation.");

/// <summary>Passive read-only quota cache. Timestamp is the original capture, never the poll time.
/// No identity or credentials are read from the cache entry.</summary>
public sealed class GeminiIslandQuotaSource(string path, TimeProvider? clock = null) : IMonitoringSource
{
    public SourceKey Key { get; } = new(MonitoringDomain.Subscription, "antigravity", "island-cache");
    public TimeSpan Interval => TimeSpan.FromSeconds(60);
    public async ValueTask<Observation> CollectAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked quota cache is unsupported.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length is < 1 or > 4 * 1024 * 1024) throw new InvalidDataException("Invalid Island settings size.");
        var data = new byte[(int)file.Length];
        await file.ReadExactlyAsync(data, ct);
        using var doc = JsonDocument.Parse(data.AsMemory(data.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? 3 : 0));
        return GeminiQuotaParser.ParseIslandCache(doc.RootElement, (clock ?? TimeProvider.System).GetUtcNow(), TimeSpan.FromMinutes(10))
            ?? throw new GeminiQuotaCacheUnavailableException();
    }
}

/// <summary>Read the native CLI's local quota RPC only while its already-running process owns
/// a loopback listener. No launching, account switching, credential extraction, or auth retry.
/// Adapted from AgentIsland's local language-server quota protocol.</summary>
public sealed class GeminiCliQuotaSource(string? executable, TimeProvider? clock = null) : IMonitoringSource
{
    private const string Prefix = "/exa.language_server_pb.LanguageServerService/";
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
        // Native AGY uses a self-signed local TLS certificate. Requests below are
        // fixed to a verified CLI-owned loopback listener; never send auth headers.
        ServerCertificateCustomValidationCallback = (request, _, _, _) =>
            request.RequestUri is { Scheme: "https", Host: "127.0.0.1" }
    }) { Timeout = TimeSpan.FromSeconds(3) };

    public SourceKey Key { get; } = new(MonitoringDomain.Subscription, "antigravity", "current-cli");
    public TimeSpan Interval => TimeSpan.FromSeconds(120);
    public async ValueTask<Observation> CollectAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("AGY listener discovery is Windows-only.");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(12));
        var ports = ListeningPorts(executable);
        if (ports.Count == 0) throw new GeminiQuotaNoListenerException();
        var denied = false;
        var results = new List<SubscriptionObservation>();
        try
        {
            foreach (var port in ports.Take(8))
            {
                budget.Token.ThrowIfCancellationRequested();
                if (!ListeningPorts(executable).Contains(port)) continue;
                try
                {
                    using var summary = await Read(port, "RetrieveUserQuotaSummary", budget.Token);
                    if (summary is null) continue;
                    var result = GeminiQuotaParser.ParseLive(summary.RootElement, (clock ?? TimeProvider.System).GetUtcNow());
                    if (result is null) continue;
                    string? plan = null;
                    try
                    {
                        if (ListeningPorts(executable).Contains(port))
                        {
                            using var status = await Read(port, "GetUserStatus", budget.Token);
                            if (status is not null) plan = GeminiQuotaParser.ParsePlan(status.RootElement);
                        }
                    }
                    catch (Exception ex) when (ex is GeminiQuotaAuthorizationRequiredException or HttpRequestException or IOException or JsonException or OperationCanceledException && !ct.IsCancellationRequested) { }
                    ct.ThrowIfCancellationRequested();
                    results.Add(result with { Plan = plan });
                }
                catch (GeminiQuotaAuthorizationRequiredException) { denied = true; }
                catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException && !budget.IsCancellationRequested) { }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        ct.ThrowIfCancellationRequested();
        if (results.Count == 1) return results[0];
        if (results.Count > 1) throw new GeminiQuotaAmbiguousException();
        if (denied) throw new GeminiQuotaAuthorizationRequiredException();
        throw new GeminiQuotaEndpointUnavailableException();
    }

    // Only known per-user installation directories or explicitly configured native CLI paths.
    public static IReadOnlyList<string> FindInstalledExecutables(string localAppData, string userProfile, string? path)
    {
        var candidates = new[] { Path.Combine(localAppData, "agy", "bin", "agy.exe"),
            Path.Combine(userProfile, ".gemini", "bin", "agy.exe") }
            .Concat((path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(Path.IsPathFullyQualified).Select(dir => Path.Combine(dir, "agy.exe")));
        return candidates.Where(Path.IsPathFullyQualified).Select(Path.GetFullPath)
            .Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static async Task<JsonDocument?> Read(int port, string method, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://127.0.0.1:{port}{Prefix}{method}")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
        using var response = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new GeminiQuotaAuthorizationRequiredException();
        if (response.StatusCode != HttpStatusCode.OK) return null;
        if (response.Content.Headers.ContentLength > 1024 * 1024) return null;
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var n = await stream.ReadAsync(chunk, ct);
            if (n == 0) break;
            if (buffer.Length + n > 1024 * 1024) return null;
            buffer.Write(chunk, 0, n);
        }
        return JsonDocument.Parse(buffer.ToArray());
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);
    private static IReadOnlyList<int> ListeningPorts(string? executable)
    {
        var paths = executable is null
            ? FindInstalledExecutables(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("PATH"))
            : new[] { Path.GetFullPath(executable) };
        var trusted = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pids = new HashSet<int>();
        foreach (var name in paths.Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase))
        foreach (var p in Process.GetProcessesByName(name!))
        {
            using (p)
            {
                try
                {
                    if (p.MainModule?.FileName is { } actual && trusted.Contains(actual))
                        pids.Add(p.Id);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        if (pids.Count == 0) return [];
        int size = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 3, 0);
        if (size < 4 || size > 16 * 1024 * 1024) return [];
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, 2, 3, 0) != 0) return [];
            int count = Math.Min(Marshal.ReadInt32(buffer), (size - 4) / 24);
            var ports = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                var row = IntPtr.Add(buffer, 4 + i * 24);
                if (!pids.Contains(Marshal.ReadInt32(row, 20))) continue;
                if (Marshal.ReadByte(row, 4) != 127 || Marshal.ReadByte(row, 5) != 0 ||
                    Marshal.ReadByte(row, 6) != 0 || Marshal.ReadByte(row, 7) != 1) continue;
                int port = Marshal.ReadByte(row, 8) * 256 + Marshal.ReadByte(row, 9);
                if (port > 0) ports.Add(port);
            }
            return ports.Order().ToArray();
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
