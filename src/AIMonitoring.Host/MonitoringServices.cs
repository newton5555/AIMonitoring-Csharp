using AIMonitoring.Core;
using AIMonitoring.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace AIMonitoring.Host;

public static class MonitoringServices
{
    public static IServiceCollection AddAIMonitoring(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<MonitoringRuntimeOptions>();
        services.TryAddSingleton<MonitoringRuntime>();
        services.TryAddSingleton<IMonitoringReader>(sp => sp.GetRequiredService<MonitoringRuntime>());
        services.TryAddSingleton<IMonitoringController>(sp => sp.GetRequiredService<MonitoringRuntime>());
        services.TryAddSingleton<IMonitoringChanges>(sp => sp.GetRequiredService<MonitoringRuntime>());
        services.AddHostedService(sp => sp.GetRequiredService<MonitoringRuntime>());
        return services;
    }
}
