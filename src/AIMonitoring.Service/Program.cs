using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using AIMonitoring.Sdk;
using AIMonitoring.Service;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: AIMonitoring.Service <absolute local config path>");
    return 2;
}
try
{
    var options = LocalMonitoringOptions.Load(args[0]);
    var token = Environment.GetEnvironmentVariable("AIMONITORING_API_TOKEN");
    // Caller creates a random local secret. Never log or return it.
    if (token is not { Length: >= 32 and <= 256 } || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
        throw new ArgumentException("Set AIMONITORING_API_TOKEN to a random base64url or hex secret (32–256 characters).");
    var secret = SHA256.HashData(Encoding.UTF8.GetBytes(token));
    // Do not inherit the local API secret in provider subprocesses or ASP.NET configuration.
    Environment.SetEnvironmentVariable("AIMONITORING_API_TOKEN", null);
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
    // Explicit loopback listener; never honor arbitrary URL configuration.
    builder.WebHost.ConfigureKestrel(server =>
    {
        // Replace default endpoint configuration (including environment-supplied Kestrel endpoints).
        server.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
        server.Listen(IPAddress.Loopback, 18765);
        server.AddServerHeader = false;
    });
    builder.Logging.ClearProviders();
    builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    builder.Services.AddAIMonitoringLocalMonitoring(options);
    builder.Services.AddSingleton<SnapshotPublisher>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<SnapshotPublisher>());
    await using var app = builder.Build();
    app.Use(async (context, next) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        // Prevent cross-origin websites and DNS rebinding from reading local data.
        // No CORS headers. A future explicit trusted-client setup may opt in to CORS.
        if (context.Request.Host.Host != "127.0.0.1" || context.Request.Host.Port != 18765 ||
            context.Request.Headers.ContainsKey("Origin"))
        {
            context.Response.StatusCode = 403;
            return;
        }
        var auth = context.Request.Headers.Authorization.ToString();
        if (!auth.StartsWith("Bearer ", StringComparison.Ordinal) || auth.Length > 263 ||
            !CryptographicOperations.FixedTimeEquals(secret, SHA256.HashData(Encoding.UTF8.GetBytes(auth[7..]))))
        {
            context.Response.StatusCode = 401;
            return;
        }
        await next(context);
    });
    app.MapGet("/api/v1/snapshot", (SnapshotPublisher publisher) =>
        publisher.Latest is { } snapshot ? Results.Ok(snapshot) : Results.StatusCode(503));
    Console.WriteLine("AIMonitoring local API: http://127.0.0.1:18765/api/v1/snapshot (Bearer authentication required)");
    await app.RunAsync();
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine("Service failed: " + error.GetType().Name);
    return 2;
}
