using AIMonitoring.Core;
using AIMonitoring.Storage;
using AIMonitoring.Subscriptions;
using AIMonitoring.Subscriptions.Claude;
using AIMonitoring.Subscriptions.Antigravity;
using AIMonitoring.Subscriptions.Codex;
using AIMonitoring.Subscriptions.Qoder;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIMonitoring.Sdk;

/// <summary>Explicit, startup-only configuration. Local usage is machine-scoped; quota accounts are separate.
/// No account switching, credential access, implicit discovery or automatic status-line modification.</summary>
public sealed record LocalMonitoringOptions(LocalAgentOptions Agents,
    CodexAccountsConfiguration? CodexAccounts = null, string? QuotaHistoryPath = null,
    string? ClaudeStatuslinePath = null, string? TimeZoneId = null,
    string? CodexCurrentExecutable = null, string? AntigravityCurrentExecutable = null,
    string? AntigravityIslandCachePath = null, bool AntigravityAutoDiscover = false,
    string? AntigravityStatuslinePath = null, string? QoderDesktopLogsRoot = null,
    string? QoderCurrentExecutable = null, bool QoderAutoDiscover = false)
{
    public static LocalMonitoringOptions Load(string path) => Load(path, out _);

    public static LocalMonitoringOptions Load(string path, out bool qoderHomeSpecified)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 1024 * 1024) throw new InvalidDataException("Monitoring configuration too large.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var agents = root.ValueKind == JsonValueKind.Object
            ? root.EnumerateObject().LastOrDefault(p => p.Name.Equals("agents", StringComparison.OrdinalIgnoreCase)).Value
            : default;
        qoderHomeSpecified = agents.ValueKind == JsonValueKind.Object &&
            agents.EnumerateObject().Any(p => p.Name.Equals("qoderHome", StringComparison.OrdinalIgnoreCase));
        return (root.Deserialize<LocalMonitoringOptions>(new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("Invalid monitoring configuration.")).Validate();
    }

    public LocalMonitoringOptions Validate()
    {
        ArgumentNullException.ThrowIfNull(Agents);
        if (Agents.QoderEdition is not ("global" or "cn")) throw new ArgumentException("Invalid Qoder edition.");
        if (Agents.CodexHome is null && Agents.ClaudeHome is null && Agents.AntigravityRoots is not { Length: > 0 } && Agents.QoderHome is null)
            throw new ArgumentException("Enable at least one local agent.");
        var agents = Agents with
        {
            DatabasePath = Absolute(Agents.DatabasePath),
            CodexHome = OptionalAbsolute(Agents.CodexHome),
            ClaudeHome = OptionalAbsolute(Agents.ClaudeHome),
            QoderHome = OptionalAbsolute(Agents.QoderHome),
            AntigravityRoots = Agents.AntigravityRoots?.Select(Absolute).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray()
        };
        if (agents.Subject is not null) ArgumentException.ThrowIfNullOrWhiteSpace(agents.Subject);
        var accounts = CodexAccounts?.Validate();
        var history = OptionalAbsolute(QuotaHistoryPath);
        var claude = OptionalAbsolute(ClaudeStatuslinePath);
        var current = OptionalAbsolute(CodexCurrentExecutable);
        var agy = OptionalAbsolute(AntigravityCurrentExecutable);
        var agyCache = OptionalAbsolute(AntigravityIslandCachePath);
        var agyStatusline = OptionalAbsolute(AntigravityStatuslinePath);
        var qoderDesktopLogs = OptionalAbsolute(QoderDesktopLogsRoot);
        if (QoderCurrentExecutable is not null && !QoderCliDiscovery.IsNativePath(QoderCurrentExecutable, agents.QoderEdition))
            throw new ArgumentException("Qoder quota requires an absolute native qodercli executable.");
        var qoderCli = OptionalAbsolute(QoderCurrentExecutable);
        if (qoderCli is not null && !agents.IsEnabled("qoder"))
            throw new ArgumentException("Enable Qoder local monitoring before CLI quota.");
        if (qoderDesktopLogs is not null && !agents.IsEnabled("qoder"))
            throw new ArgumentException("Enable Qoder local monitoring before its desktop quota source.");
        if (agy is not null && (!File.Exists(agy) ||
            (OperatingSystem.IsWindows() && !Path.GetExtension(agy).Equals(".exe", StringComparison.OrdinalIgnoreCase)) ||
            Path.GetFileNameWithoutExtension(agy).ToLowerInvariant() is not ("agy" or "antigravity" or "antigravity-cli")))
            throw new ArgumentException("Use the installed native AGY CLI executable.");
        if ((agy is not null || agyCache is not null || agyStatusline is not null || AntigravityAutoDiscover) && !agents.IsEnabled("antigravity"))
            throw new ArgumentException("Enable local AGY monitoring before its quota sources.");
        if (current is not null && (agents.CodexHome is null || accounts is not null))
            throw new ArgumentException("Current CLI quota requires a Codex home and no explicit account list.");
        if (accounts is not null && accounts.Accounts.Any(a => a.Enabled) && history is null)
            throw new ArgumentException("Enabled Codex accounts require a separate quota history path.");
        var paths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var path in new[] { agents.DatabasePath, agents.QoderHome is null ? null : agents.DatabasePath + (agents.QoderEdition == "cn" ? ".qoder-cn-credits" : ".qoder-credits"), history, claude, agyCache, agyStatusline })
            if (path is not null && !paths.Add(path)) throw new ArgumentException("Usage, quota history and capture files must be distinct.");
        _ = ResolveTimeZone();
        return this with { Agents = agents, CodexAccounts = accounts, QuotaHistoryPath = history, ClaudeStatuslinePath = claude, CodexCurrentExecutable = current, AntigravityCurrentExecutable = agy, AntigravityIslandCachePath = agyCache, AntigravityStatuslinePath = agyStatusline, QoderDesktopLogsRoot = qoderDesktopLogs, QoderCurrentExecutable = qoderCli };
    }

    public TimeZoneInfo ResolveTimeZone() => TimeZoneId is null ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
    private static string Absolute(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Use absolute local paths.");
        return Path.GetFullPath(path);
    }
    private static string? OptionalAbsolute(string? path) => path is null ? null : Absolute(path);
}

public static class LocalMonitoring
{
    /// <summary>Registers a single runtime, one usage ledger and optional independently identified quota sources.
    /// Call once. Invalid configuration fails before provider registration; a missing passive Claude capture is a runtime failure.</summary>
    public static IServiceCollection AddAIMonitoringLocalMonitoring(this IServiceCollection services, LocalMonitoringOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        options = options.Validate();
        var accounts = options.CodexAccounts?.Accounts.Where(a => a.Enabled).ToArray() ?? [];
        // Validate explicitly trusted executable/home paths before modifying the container.
        foreach (var account in accounts) _ = new CodexAppServerQuotaClient(account.Executable, account.CodexHome);
        if (options.CodexCurrentExecutable is { } current)
            _ = new CodexAppServerQuotaClient(current, options.Agents.CodexHome!);
        services.AddAIMonitoringLocalAgents(options.Agents, options.ResolveTimeZone());
        services.AddSingleton(options);
        services.AddSingleton(sp => new ConsumptionStatistics(sp.GetRequiredService<IConsumptionStore>(),
            sp.GetRequiredService<TimeProvider>(), options.ResolveTimeZone()));
        if (accounts.Length != 0)
        {
            services.AddSingleton<ISubscriptionHistoryStore>(_ => new SqliteSubscriptionHistoryStore(options.QuotaHistoryPath!));
            foreach (var account in accounts)
                services.AddSingleton<IMonitoringSource>(sp => new RecordedSubscriptionSource(
                    new CodexQuotaSource(account.AccountKey,
                        new CodexAppServerQuotaClient(account.Executable, account.CodexHome, clock: sp.GetRequiredService<TimeProvider>()),
                        TimeSpan.FromSeconds(account.IntervalSeconds)), sp.GetRequiredService<ISubscriptionHistoryStore>()));
        }
        if (options.CodexCurrentExecutable is { } executable)
            services.AddSingleton<IMonitoringSource>(sp => new CodexCurrentQuotaSource(
                new CodexAppServerQuotaClient(executable, options.Agents.CodexHome!, clock: sp.GetRequiredService<TimeProvider>())));
        if (options.ClaudeStatuslinePath is { } path)
            services.AddSingleton<IMonitoringSource>(sp => new ClaudeStatuslineQuotaSource(path, clock: sp.GetRequiredService<TimeProvider>()));
        if (options.AntigravityCurrentExecutable is not null || options.AntigravityAutoDiscover)
            services.AddSingleton<IMonitoringSource>(sp => new GeminiHeadlessQuotaSource(options.AntigravityCurrentExecutable, sp.GetRequiredService<TimeProvider>()));
        if (options.AntigravityStatuslinePath is { } agyStatusline)
            services.AddSingleton<IMonitoringSource>(sp => new GeminiStatuslineQuotaSource(agyStatusline, sp.GetRequiredService<TimeProvider>()));
        if (options.AntigravityIslandCachePath is { } agyCache)
            services.AddSingleton<IMonitoringSource>(sp => new GeminiIslandQuotaSource(agyCache, sp.GetRequiredService<TimeProvider>()));
        if (options.Agents.IsEnabled("qoder") && (options.QoderCurrentExecutable is not null || options.QoderAutoDiscover))
            services.AddSingleton<IMonitoringSource>(sp => new QoderCliQuotaSource(options.QoderCurrentExecutable,
                sp.GetRequiredService<TimeProvider>(), options.Agents.QoderEdition));
        if (options.QoderDesktopLogsRoot is { } qoderLogs)
            services.AddSingleton<IMonitoringSource>(sp => new QoderDesktopQuotaSource(qoderLogs, sp.GetRequiredService<TimeProvider>(), options.Agents.QoderEdition));
        return services;
    }
}
