using AIMonitoring.Agents.Claude;
using AIMonitoring.Agents.Antigravity;
using AIMonitoring.Agents.Codex;
using AIMonitoring.Agents.Qoder;
using AIMonitoring.Core;
using AIMonitoring.Host;
using AIMonitoring.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AIMonitoring.Sdk;

/// <summary>Opt-in local homes. Null disables that provider. No implicit discovery or network activity.</summary>
public sealed record LocalAgentOptions(string DatabasePath, string? CodexHome = null, string? ClaudeHome = null,
    string? Subject = null, string[]? AntigravityRoots = null, string? QoderHome = null, string QoderEdition = "global")
{
    public bool IsEnabled(string provider) => provider switch
    {
        "codex" => CodexHome is not null,
        "claude" => ClaudeHome is not null,
        "antigravity" => AntigravityRoots is { Length: > 0 },
        "qoder" => QoderHome is not null,
        _ => false
    };
}

public static class LocalAgents
{
    /// <summary>Registers one runtime and one ledger for the enabled local providers.
    /// Call once on a new service collection; quota sources can be registered separately.</summary>
    public static IServiceCollection AddAIMonitoringLocalAgents(this IServiceCollection services, LocalAgentOptions options, TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        if (options.CodexHome is null && options.ClaudeHome is null && options.AntigravityRoots is not { Length: > 0 } && options.QoderHome is null)
            throw new ArgumentException("Enable at least one agent.", nameof(options));
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DatabasePath);
        var db = Path.GetFullPath(options.DatabasePath);
        var subject = options.Subject ?? Environment.MachineName;
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        var codex = NormalizeHome(options.CodexHome);
        var claude = NormalizeHome(options.ClaudeHome);
        if (services.Any(d => d.ServiceType == typeof(SqliteConsumptionStore) ||
            d.ServiceType == typeof(IConsumptionStore) || d.ServiceType == typeof(IConsumptionQueryReader)))
            throw new InvalidOperationException("A consumption store is already registered.");
        services.AddAIMonitoring();
        services.AddSingleton(_ => new SqliteConsumptionStore(db));
        services.AddSingleton<IConsumptionStore>(sp => sp.GetRequiredService<SqliteConsumptionStore>());
        services.AddSingleton<IConsumptionQueryReader>(sp => sp.GetRequiredService<SqliteConsumptionStore>());
        if (codex is not null)
        {
            services.AddSingleton<IMonitoringSource>(sp => new CodexSessionSource(codex, subject, sp.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IMonitoringSource>(sp => new CodexConsumptionSource(codex,
                new(MonitoringDomain.Agent, "codex", subject), sp.GetRequiredService<IConsumptionStore>(), sp.GetRequiredService<TimeProvider>()));
        }
        if (claude is not null)
        {
            services.AddSingleton<IMonitoringSource>(sp => new ClaudeSessionSource(claude, subject, sp.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IMonitoringSource>(sp => new ClaudeConsumptionSource(claude,
                new(MonitoringDomain.Agent, "claude", subject), sp.GetRequiredService<IConsumptionStore>(), sp.GetRequiredService<TimeProvider>()));
        }
        if (options.AntigravityRoots is { Length: > 0 } agyRoots)
        {
            services.AddSingleton<IMonitoringSource>(sp => new AntigravitySessionSource(agyRoots, subject,
                sp.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IMonitoringSource>(sp => new AntigravityConsumptionSource(agyRoots,
                new(MonitoringDomain.Agent, "antigravity", subject), sp.GetRequiredService<SqliteConsumptionStore>(),
                sp.GetRequiredService<TimeProvider>()));
        }
        if (options.QoderHome is { } qoder)
        {
            var qoderHome = NormalizeHome(qoder)!;
            var edition = options.QoderEdition switch
            {
                "global" => AIMonitoring.Agents.Qoder.QoderEdition.Global,
                "cn" => AIMonitoring.Agents.Qoder.QoderEdition.China,
                _ => throw new ArgumentException("Invalid Qoder edition.")
            };
            // Preserve the existing global ledger; CN never opens it.
            var creditDb = db + (edition == AIMonitoring.Agents.Qoder.QoderEdition.China ? ".qoder-cn-credits" : ".qoder-credits");
            services.AddSingleton(_ => new QoderCreditLedger(creditDb));
            services.AddSingleton(sp => new QoderCreditStatistics(sp.GetRequiredService<QoderCreditLedger>(), timeZone ?? TimeZoneInfo.Local));
            services.AddSingleton<IMonitoringSource>(sp => new QoderSessionSource(qoderHome, subject, sp.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IMonitoringSource>(sp => new QoderCreditSource(qoderHome, sp.GetRequiredService<QoderCreditLedger>(),
                new(MonitoringDomain.Agent, "qoder", subject), timeZone ?? TimeZoneInfo.Local,
                edition: edition, clock: sp.GetRequiredService<TimeProvider>()));
        }
        return services;
    }

    private static string? NormalizeHome(string? path)
    {
        if (path is null) return null;
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.GetFullPath(path);
    }
}
