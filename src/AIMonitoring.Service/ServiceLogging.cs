using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AIMonitoring.Service;

/// <summary>Application-owned, deliberately sanitized events only. Framework request and hosting
/// logs can contain user-controlled URLs, filesystem paths or exception details.</summary>
public static class ServiceLogging
{
    public static void Configure(ILoggingBuilder logging)
    {
        logging.ClearProviders();
        logging.AddSimpleConsole(options =>
        {
            options.SingleLine = true;
            options.TimestampFormat = "HH:mm:ss.fff ";
            options.IncludeScopes = false;
        });
#if DEBUG
        logging.AddDebug();
#endif
        logging.Services.PostConfigure<LoggerFilterOptions>(options =>
        {
            options.Rules.Clear();
            options.MinLevel = LogLevel.None;
#if DEBUG
            options.Rules.Add(new LoggerFilterRule(null, "AIMonitoring.", LogLevel.Debug, null));
#else
            options.Rules.Add(new LoggerFilterRule(null, "AIMonitoring.", LogLevel.Information, null));
#endif
        });
    }
}
