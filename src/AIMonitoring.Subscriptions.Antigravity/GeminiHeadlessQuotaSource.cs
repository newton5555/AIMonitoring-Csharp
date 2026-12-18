using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Processes;

namespace AIMonitoring.Subscriptions.Antigravity;

public sealed class GeminiHeadlessNotInstalledException() : InvalidOperationException("AGY CLI is not installed.");
public sealed class GeminiHeadlessUnsupportedVersionException() : InvalidOperationException("AGY CLI must support read-only print-mode slash commands (1.1.11+).");
public sealed class GeminiHeadlessQueryException() : InvalidOperationException("AGY read-only usage command failed or returned an invalid response.");

public sealed class GeminiLegacyPreflightException() : InvalidOperationException("Legacy CLI preflight unavailable.");
public sealed class GeminiVerificationRequiredException() : InvalidOperationException("Google account verification required.");
public sealed class GeminiHeadlessTimeoutException() : IOException("AGY quota command timed out.");
public sealed class GeminiHeadlessFormatException() : IOException("AGY quota output format unsupported.");

/// <summary>Official read-only AGY /usage command. Reuses the CLI login without reading credentials,
/// changing settings, starting an agent turn or installing a statusline.
/// An explicit executable wins; automatic discovery prefers the standard per-user installation.</summary>
public sealed class GeminiHeadlessQuotaSource(string? executable, TimeProvider? clock = null, bool dedicatedOnly = false,
    Func<CancellationToken,Task<bool>>? legacyPreflight = null) : IMonitoringSource
{
    private const int OutputLimit = 1024 * 1024;
    private static readonly Version MinimumVersion = new(1, 1, 11);
    private const string SessionSettings = """{"disableSlashCommands":false,"statusLine":{"enabled":false}}""";
    public SourceKey Key { get; } = new(MonitoringDomain.Subscription, "antigravity", "headless");
    public TimeSpan Interval => TimeSpan.FromMinutes(3);

    public async ValueTask<Observation> CollectAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("AGY discovery is Windows-only.");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var path = executable ?? GeminiCliQuotaSource.FindInstalledExecutables(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), home,
            dedicatedOnly ? null : Environment.GetEnvironmentVariable("PATH")).FirstOrDefault();
        if (path is null || !File.Exists(path)) throw new GeminiHeadlessNotInstalledException();
        if (!Path.IsPathFullyQualified(path) || !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new GeminiHeadlessNotInstalledException();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(25));
        string? workingDirectory = null;
        try
        {
            workingDirectory = Directory.CreateTempSubdirectory("aimonitoring-agy-").FullName;
            // The official changelog introduced non-interactive read-only slash commands in 1.1.11.
            // Never send /usage as a prompt to an older or unrecognized executable version.
            var version = await RunAsync(path, workingDirectory, ["--version"], budget.Token).ConfigureAwait(false);
            if (!SupportsReadOnlyUsage(version) || (dedicatedOnly && !SupportsUsageCommand(version))) throw new GeminiHeadlessUnsupportedVersionException();
            // A public website HEAD request says nothing about the dedicated quota endpoint.
            var dedicated = SupportsUsageCommand(version);
            if (!dedicated && legacyPreflight != null && !await legacyPreflight(budget.Token).ConfigureAwait(false))
                throw new GeminiLegacyPreflightException();
            var json = await RunAsync(path, workingDirectory, dedicated
                ? ["usage", "--json"]
                : ["--print", "/usage", "--output-format", "json",
                "--print-timeout", "15s", "--settings", SessionSettings], budget.Token).ConfigureAwait(false);
            if (HasStructuredAuthorizationError(json)) throw new GeminiQuotaAuthorizationRequiredException();
            using var doc = JsonDocument.Parse(json);
            return Parse(doc.RootElement, (clock ?? TimeProvider.System).GetUtcNow())
                ?? throw new GeminiHeadlessFormatException();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new GeminiHeadlessTimeoutException(); }
        catch (JsonException) { throw new GeminiHeadlessFormatException(); }
        catch (IOException ex) when (ex is not (GeminiHeadlessTimeoutException or GeminiHeadlessFormatException))
        { throw new GeminiHeadlessQueryException(); }
        catch (System.ComponentModel.Win32Exception) { throw new GeminiHeadlessQueryException(); }
        finally
        {
            if (workingDirectory is not null)
            {
                try { Directory.Delete(workingDirectory, recursive: false); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public static bool SupportsUsageCommand(string version) =>
        Version.TryParse(version.Trim(), out var parsed) && parsed >= new Version(1, 5, 22);

    // Match the CLI's explicit first-line diagnostic only. Never forward stderr or its verification URL.
    public static bool RequiresVerification(string error) =>
        error.AsSpan().TrimStart().StartsWith("Error: Eligibility check failed: Your current account is not eligible for Antigravity. Verify your account to continue.", StringComparison.Ordinal);

    public static bool SupportsReadOnlyUsage(string version) =>
        Version.TryParse(version.Trim(), out var parsed) && parsed >= MinimumVersion;

    public static SubscriptionObservation? Parse(JsonElement root, DateTimeOffset now)
    {
        // Require the structured command envelope and explicit evidence that no model turn occurred.
        if (!IsString(root, "status", "SUCCESS") || !IsZero(root, "num_turns") ||
            !TryObject(root, "usage", out var usage) ||
            !new[] { "input_tokens", "output_tokens", "thinking_tokens", "cache_read_tokens", "total_tokens" }.All(k => IsZero(usage, k)) ||
            !TryObject(root, "command", out var command) || !IsString(command, "name", "usage") ||
            !TryObject(command, "data", out var data) ||
            !data.TryGetProperty("groups", out var groups) || groups.ValueKind != JsonValueKind.Array)
            return null;
        if (root.TryGetProperty("conversation_id", out var conversation) &&
            (conversation.ValueKind != JsonValueKind.String || conversation.GetString() != "")) return null;

        var windows = ImmutableArray.CreateBuilder<QuotaWindow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in groups.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Object || !group.TryGetProperty("buckets", out var buckets) ||
                buckets.ValueKind != JsonValueKind.Array) return null;
            foreach (var row in buckets.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("id", out var key) ||
                    key.ValueKind != JsonValueKind.String) continue;
                var id = key.GetString()!;
                var hours = id switch { "gemini-weekly" => 168, "gemini-5h" => 5, _ => 0 };
                if (hours == 0) continue;
                if (!seen.Add(id)) return null;
                if (!IsString(row, "window", hours == 5 ? "5h" : "weekly") ||
                    (row.TryGetProperty("disabled", out var disabled) && disabled.ValueKind == JsonValueKind.True) ||
                    !row.TryGetProperty("remaining_fraction", out var fraction) || fraction.ValueKind != JsonValueKind.Number ||
                    !fraction.TryGetDouble(out var remaining) || !double.IsFinite(remaining) || remaining is < 0 or > 1)
                    continue;
                DateTimeOffset? reset = null;
                if (row.TryGetProperty("reset_time", out var time) && time.ValueKind != JsonValueKind.Null)
                {
                    if (time.ValueKind != JsonValueKind.String || !time.TryGetDateTimeOffset(out var parsed) || parsed <= now) continue;
                    reset = parsed;
                }
                windows.Add(new(hours == 5 ? "Gemini 5h" : "Gemini weekly", (1 - remaining) * 100, reset)
                { Duration = TimeSpan.FromHours(hours), LimitId = "gemini", Slot = hours == 5 ? "five_hour" : "weekly" });
            }
        }
        // The actual 1.5.20 /usage envelope has no subscription tier. Do not infer or merge it.
        return new(now, null, windows.ToImmutable(), null, null);
    }

    private static bool IsString(JsonElement root, string name, string value) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var p) &&
        p.ValueKind == JsonValueKind.String && p.GetString() == value;
    private static bool IsZero(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var p) &&
        p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var n) && n == 0;
    private static bool TryObject(JsonElement root, string name, out JsonElement value)
    {
        value = default;
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out value) &&
            value.ValueKind == JsonValueKind.Object;
    }

    private static async Task<string> RunAsync(string executable, string workingDirectory, string[] args, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        // Scheduled quota reads should not trigger a CLI update.
        start.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new GeminiHeadlessQueryException();
        using var job = QuotaProcessJob.TryAttach(process);
        try
        {
            process.StandardInput.Close();
            var output = DrainAsync(process.StandardOutput, ct);
            var error = DrainAsync(process.StandardError, ct);
            await Task.WhenAll(output, error, process.WaitForExitAsync(ct)).ConfigureAwait(false);
            if (output.Result is null || error.Result is null) throw new GeminiHeadlessFormatException();
            if (process.ExitCode != 0)
            {
                if (args is ["usage", "--json"] && RequiresVerification(error.Result))
                    throw new GeminiVerificationRequiredException();
                if ((args.Contains("/usage", StringComparer.Ordinal) || args is ["usage", "--json"]) && HasStructuredAuthorizationError(output.Result))
                    throw new GeminiQuotaAuthorizationRequiredException();
                throw new GeminiHeadlessQueryException();
            }
            return output.Result;
        }
        finally
        {
            // Only terminate the subprocess tree that this query started.
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
    }

    internal static bool HasStructuredAuthorizationError(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            var root = document.RootElement;
            // Only recognize an explicit machine-readable authentication/eligibility error.
            // Do not infer this from generic failures or scan arbitrary logs for keywords.
            return IsString(root, "status", "ERROR") && TryObject(root, "error", out var error) &&
                (IsString(error, "code", "UNAUTHENTICATED") || IsString(error, "code", "AUTHENTICATION_REQUIRED")
                 || IsString(error, "code", "ELIGIBILITY_VERIFICATION_REQUIRED"));
        }
        catch (JsonException) { return false; }
    }

    private static async Task<string?> DrainAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[4096];
        var content = new StringBuilder();
        var overflow = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (read == 0) break;
            if (overflow || content.Length + read > OutputLimit) { overflow = true; continue; }
            content.Append(buffer, 0, read);
        }
        return overflow ? null : content.ToString();
    }
}
