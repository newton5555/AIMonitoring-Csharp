using AIMonitoring.Service;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ServiceLoggingTests
{
    [Fact]
    public void ApplicationDiagnosticsAreEnabledWithoutFrameworkRequestLogs()
    {
        using var factory = LoggerFactory.Create(ServiceLogging.Configure);
        var app = factory.CreateLogger("AIMonitoring.Service.Startup");
        var runtime = factory.CreateLogger("AIMonitoring.Runtime.MonitoringRuntime");
        var framework = factory.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics");
        Assert.True(app.IsEnabled(LogLevel.Information));
        Assert.True(runtime.IsEnabled(LogLevel.Warning));
        Assert.False(framework.IsEnabled(LogLevel.Information));
        Assert.False(framework.IsEnabled(LogLevel.Error));
#if DEBUG
        Assert.True(app.IsEnabled(LogLevel.Debug));
        Assert.True(runtime.IsEnabled(LogLevel.Debug));
#else
        Assert.False(app.IsEnabled(LogLevel.Debug));
        Assert.False(runtime.IsEnabled(LogLevel.Debug));
#endif
    }
}
