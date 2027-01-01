using System.Net;
using System.Diagnostics;
using System.Text.Json.Serialization;
using AIMonitoring.Sdk;
using AIMonitoring.Service;
using AIMonitoring.Subscriptions.Antigravity;

using var startupFactory = LoggerFactory.Create(ServiceLogging.Configure);
var startupLog = startupFactory.CreateLogger("AIMonitoring.Service.Startup");
try
{
    if (args is ["--allow-local-wallpaper"] or ["--require-wallpaper-pairing"])
    {
        if (args[0] == "--allow-local-wallpaper")
        {
            Directory.CreateDirectory(LocalStartup.StateDirectory);
            using var marker = File.Open(LocalStartup.LocalWallpaperOptIn, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
            Console.WriteLine("Local applications may now read wallpaper telemetry without pairing.");
        }
        else
        {
            File.Delete(LocalStartup.LocalWallpaperOptIn);
            Console.WriteLine("Wallpaper telemetry requires pairing.");
        }
        return 0;
    }
    if (args is ["--init", var initPath])
    {
        LocalConfigInitializer.WriteDefaults(initPath);
        startupLog.LogInformation("Created local configuration. Review it before starting monitoring; quota sources are opt-in.");
        return 0;
    }
    var background = args is ["--background"] or ["--background", "--stop-on-stdin-close"];
    var automatic = args.Length == 0 || background || args is ["--auto", _];
    var supervised = args is [_, "--stop-on-stdin-close"];
    if (!automatic && args.Length != 1 && !supervised)
    {
        Console.Error.WriteLine("Usage: AIMonitoring.Service [--background | --auto <local config path>] | <absolute local config path> [--stop-on-stdin-close] | --init <absolute local config path>");
        return 2;
    }
    if (supervised && !Console.IsInputRedirected)
        throw new ArgumentException("Supervised mode requires redirected stdin.");
    startupLog.LogInformation("Starting AIMonitoring. Mode={Mode}, supervised={Supervised}", automatic ? "automatic" : "explicit", supervised);
    var suppliedKey = Environment.GetEnvironmentVariable("AIMONITORING_API_TOKEN");
    // Do not inherit the local API secret in provider subprocesses or ASP.NET configuration.
    Environment.SetEnvironmentVariable("AIMONITORING_API_TOKEN", null);
    var key = suppliedKey ?? LocalStartup.GetOrCreateKey(LocalStartup.StateDirectory);
    startupLog.LogDebug("API authorization: {Mode}", suppliedKey is null ? "local persisted key" : "environment key");
    var access = new LocalApiAccess(key, Environment.GetEnvironmentVariable("AIMONITORING_BROWSER_ORIGINS"));
    var configPath = args.Length == 0 || background ? LocalStartup.DefaultConfig : automatic ? Path.GetFullPath(args[1]) : args[0];
    startupLog.LogDebug("Loading configuration: {Kind}, exists={Exists}", args.Length == 0 ? "user profile" : "explicit path", File.Exists(configPath));
    var options = await LocalStartup.PrepareAsync(configPath, automatic, startupLog);
    startupLog.LogInformation("Configuration loaded. Codex logs={Codex}, Claude logs={Claude}, AGY logs={Agy}, Qoder logs={Qoder}, Qoder desktop quota={QoderQuota}, Codex quota sources={QuotaCount}, Claude statusline={Statusline}",
        options.Agents.CodexHome is not null, options.Agents.ClaudeHome is not null, options.Agents.IsEnabled("antigravity"),
        options.Agents.IsEnabled("qoder"), options.QoderDesktopLogsRoot is not null,
        (options.CodexAccounts?.Accounts.Count(a => a.Enabled) ?? 0) + (options.CodexCurrentExecutable is null ? 0 : 1), options.ClaudeStatuslinePath is not null);
    if (options.Agents.ClaudeHome is not null && options.ClaudeStatuslinePath is null)
        startupLog.LogInformation("Claude quota unavailable: no statusline capture configured. Run tools/Install-ClaudeStatusline.ps1 on a subscription-enabled CLI; usage collection remains enabled.");
    var pairing = new WallpaperPairing();
    var sessions = new WallpaperSessionStore(key, suppliedKey is null ? LocalStartup.StateDirectory : null);
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
    builder.WebHost.ConfigureKestrel(server =>
    {
        // Replace default endpoint configuration (including environment-supplied Kestrel endpoints).
        server.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
        server.Listen(IPAddress.Loopback, 18765);
        server.AddServerHeader = false;
        server.Limits.MaxConcurrentConnections = 64;
    });
    ServiceLogging.Configure(builder.Logging);
    builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    builder.Services.AddAIMonitoringLocalMonitoring(options);
    builder.Services.AddSingleton(sp => new AntigravityQuotaArchive(
        options.Agents.IsEnabled("antigravity") ? options.Agents.DatabasePath + ".agy-quota-snapshot.json" : null,
        sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<AntigravityQuotaArchive>>()));
    var autoAgy = automatic && options.Agents.IsEnabled("antigravity") &&
        File.Exists(Path.Combine(LocalStartup.StateDirectory, "agy-auto-refresh"));
    builder.Services.AddSingleton(sp =>
    {
        var clock = sp.GetRequiredService<TimeProvider>();
        return new AntigravityQuotaRefresh(new GeminiHeadlessQuotaSource(null, clock, dedicatedOnly: autoAgy,
            legacyPreflight: AntigravityQuotaRefresh.CanReachProviderAsync), clock,
            null, options.Agents.IsEnabled("antigravity"),
            sp.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping,
            sp.GetRequiredService<ILogger<AntigravityQuotaRefresh>>(), sp.GetRequiredService<AntigravityQuotaArchive>(),
            autoAgy ? Path.Combine(LocalStartup.StateDirectory, "agy-auto-paused") : null);
    });
    if (autoAgy)
        builder.Services.AddHostedService<AutomaticQuotaRefresh>();
    builder.Services.AddSingleton<LocalQuotaRefresh>();
    builder.Services.AddSingleton<SnapshotPublisher>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<SnapshotPublisher>());
    if (OperatingSystem.IsWindows())
    {
        builder.Services.AddSingleton<WallpaperEngineTargets>();
        builder.Services.AddSingleton<WallpaperPushReplies>();
        builder.Services.AddHostedService<WallpaperEnginePush>();
    }
    builder.Services.AddSingleton<SnapshotStream>();
    builder.Services.AddSingleton<HistoryEndpoint>();
    builder.Services.AddSingleton<QuotaHistoryEndpoint>();
    builder.Services.AddSingleton(access);
    builder.Services.AddSingleton(pairing);
    builder.Services.AddSingleton(sessions);
    builder.Services.AddSingleton<WallpaperRuntimeUiState>();
    builder.Services.AddSingleton<WallpaperEndpoint>();
    await using var app = builder.Build();
    app.Use(async (context, next) =>
    {
        if (OperatingSystem.IsWindows() && context.Request.Path == "/wallpaper/we-reply")
            await context.RequestServices.GetRequiredService<WallpaperPushReplies>().RespondAsync(context);
        else if (context.Request.Path.StartsWithSegments("/wallpaper"))
            await context.RequestServices.GetRequiredService<WallpaperEndpoint>().InvokeAsync(context);
        else
            await access.InvokeAsync(context, next);
    });
    app.MapGet("/api/v1/snapshot", (SnapshotPublisher publisher) =>
        publisher.Latest is { } snapshot ? Results.Ok(snapshot) : Results.StatusCode(503));
    app.MapPost("/api/v1/quotas/{provider}/refresh", (HttpContext context, string provider, LocalQuotaRefresh local) =>
        local.Begin(context, provider));
    app.MapPost("/api/v1/quotas/antigravity/refresh", (HttpContext context, AntigravityQuotaRefresh refresh) =>
        context.Request.Headers.ContainsKey("Origin") || context.Request.QueryString.HasValue
            ? (IResult)Results.StatusCode(403) : Results.Json(refresh.BeginRefresh()));
    app.MapGet("/api/v1/consumption/{provider}/days", (HttpContext context, HistoryEndpoint history,
        string provider, string? from, string? to) => history.ReadAsync(context, provider, from, to));
    app.MapGet("/api/v1/quotas/history", (HttpContext context, QuotaHistoryEndpoint history) =>
        history.ReadAsync(context));
    app.MapGet("/api/v1/stream", (HttpContext context, SnapshotPublisher publisher,
        SnapshotStream stream, IHostApplicationLifetime lifetime) =>
        stream.SendAsync(context, publisher, lifetime.ApplicationStopping));
    // The tray can change ephemeral presentation state, not persisted visual preferences.
    app.MapGet("/api/v1/wallpaper/settings-panel", (HttpContext context, WallpaperRuntimeUiState ui) =>
        context.Request.Headers.ContainsKey("Origin") || context.Request.QueryString.HasValue
            ? (IResult)Results.StatusCode(403) : Results.Json(ui.SettingsPanelVisible));
    app.MapPost("/api/v1/wallpaper/settings-panel/toggle", (HttpContext context, WallpaperRuntimeUiState ui) =>
        context.Request.Headers.ContainsKey("Origin") || context.Request.QueryString.HasValue
            ? (IResult)Results.StatusCode(403) : Results.Json(ui.ToggleSettingsPanel()));
    // Native tray only: bearer middleware authenticates; browser origins cannot request codes.
    app.MapPost("/api/v1/wallpaper/pairing-code", (HttpContext context, WallpaperPairing codes) =>
    {
        if (context.Request.Headers.ContainsKey("Origin") || context.Request.QueryString.HasValue ||
            File.Exists(LocalStartup.LocalWallpaperOptIn))
            return Results.StatusCode(403);
        return Results.Text(codes.IssueManualCode(), "text/plain");
    });
    var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("AIMonitoring.Service.Lifetime");
    log.LogInformation("Starting local HTTP listener on 127.0.0.1:18765.");
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        log.LogInformation("Local API ready: http://127.0.0.1:18765/api/v1/snapshot (Bearer authentication required)");
        log.LogInformation("STELLAR ready: http://127.0.0.1:18765/wallpaper/");
        if (OperatingSystem.IsWindows() && !supervised && !Console.IsErrorRedirected && !File.Exists(LocalStartup.LocalWallpaperOptIn))
            Console.Error.WriteLine($"Wallpaper Engine pairing code (valid for 2 minutes): {pairing.IssueManualCode()}");
    });
    app.Lifetime.ApplicationStopping.Register(() => log.LogInformation("Local service stopping."));
    app.Lifetime.ApplicationStopped.Register(() => log.LogInformation("Local service stopped."));
    if (automatic && !background && OperatingSystem.IsWindows())
    {
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            try
            {
                var url = File.Exists(LocalStartup.LocalWallpaperOptIn) ? "http://127.0.0.1:18765/wallpaper/" :
                    "http://127.0.0.1:18765/wallpaper/setup#pair=" + pairing.Issue();
                using var browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                log.LogInformation("Opened STELLAR with one-time local authorization.");
            }
            catch (Exception error) { log.LogWarning("Browser launch unavailable ({ErrorType}). Use the setup page with your local key.", error.GetType().Name); }
        });
    }
    if (supervised)
    {
        // Explicit parent-owned pipe. A blocked console read never occupies a hosted-service shutdown task.
        // EOF is the only control signal; no HTTP shutdown or command execution.
        _ = Task.Run(() =>
        {
            try
            {
                using var input = Console.OpenStandardInput();
                Span<byte> buffer = stackalloc byte[256];
                while (input.Read(buffer) != 0) { }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            app.Lifetime.StopApplication();
        });
    }
    await app.RunAsync();
    return 0;
}
catch (Exception error)
{
    if (StartupFailure.IsAddressInUse(error))
        startupLog.LogError("Local HTTP port 18765 is already in use. If AIMonitoring is already running, open http://127.0.0.1:18765/wallpaper/ or stop the previous instance before restarting.");
    else
        startupLog.LogError("Service failed: {ErrorType}", error.GetType().Name);
    return 2;
}
