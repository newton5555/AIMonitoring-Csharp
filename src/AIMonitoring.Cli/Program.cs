using System.Text.Json;
using AIMonitoring.Agents;
using AIMonitoring.Core;
using AIMonitoring.Host;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
if (args.Length != 1 || args[0] != "watch")
{
    Console.WriteLine("Usage: AIMonitoring.Cli watch (local Codex process discovery only)");
    return;
}
var builder = Host.CreateApplicationBuilder();
builder.Services.AddAIMonitoring();
builder.Services.AddSingleton<IMonitoringSource>(new LocalProcessSource("codex", "codex"));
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
