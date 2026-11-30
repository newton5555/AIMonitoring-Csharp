using System.Text.Json;
using AIMonitoring.Agents;
using AIMonitoring.Agents.Codex;
using AIMonitoring.Storage;
using AIMonitoring.Core;
using AIMonitoring.Host;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
if (args is ["codex-scan", var codexHome, var databasePath])
{
    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    Console.CancelKeyPress += handler;
    try
    {
        var scanner = new CodexConsumptionScanner(new SqliteConsumptionStore(databasePath));
        var result = scanner.Scan(codexHome, new(MonitoringDomain.Agent, "codex", Environment.MachineName),
            cancellationToken: cancellation.Token);
        Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
        if (result.FailedFiles > 0 || result.DeferredFiles > 0) Environment.ExitCode = 2;
    }
    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { Environment.ExitCode = 130; }
    finally { Console.CancelKeyPress -= handler; }
    return;
}
var codexWatch = args.Length == 3 && args[0] == "watch-codex";
if (!codexWatch && (args.Length != 1 || args[0] != "watch"))
{
    Console.WriteLine("Usage: AIMonitoring.Cli watch | codex-scan <codex-home> <database-path> | watch-codex <codex-home> <database-path>");
    return;
}
var builder = Host.CreateApplicationBuilder();
builder.Services.AddAIMonitoring();
if (codexWatch)
{
    var subject = Environment.MachineName;
    builder.Services.AddSingleton<IMonitoringSource>(new CodexSessionSource(args[1], subject));
    builder.Services.AddSingleton<IMonitoringSource>(new CodexConsumptionSource(args[1],
        new(MonitoringDomain.Agent, "codex", subject), new SqliteConsumptionStore(args[2])));
}
else builder.Services.AddSingleton<IMonitoringSource>(new LocalProcessSource("codex", "codex"));
using var host = builder.Build();
await host.StartAsync();
var stop = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
var reader = host.Services.GetRequiredService<IMonitoringReader>();
try
{
    while (!stop.IsCancellationRequested)
    {
        Console.WriteLine(JsonSerializer.Serialize(reader.Read(), jsonOptions));
        await Task.Delay(TimeSpan.FromSeconds(5), stop);
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
finally { await host.StopAsync(); }
