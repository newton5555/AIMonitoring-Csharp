using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Sdk;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var root = Path.Combine(Path.GetTempPath(), "aimonitoring-package-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var codex = Path.Combine(root,"codex");
    var claude = Path.Combine(root,"claude");
    Directory.CreateDirectory(Path.Combine(codex,"sessions"));
    Directory.CreateDirectory(Path.Combine(claude,"projects","fixture"));
    var at = DateTimeOffset.UtcNow;
    File.WriteAllLines(Path.Combine(codex,"sessions","fixture.jsonl"), [
        """{"type":"session_meta","payload":{"id":"c","cwd":"fixture"}}""",
        """{"type":"turn_context","payload":{"model":"fixture"}}""",
        JsonSerializer.Serialize(new { type = "event_msg", timestamp = at,
            payload = new { type = "token_count", info = new { last_token_usage = new { input_tokens = 10, output_tokens = 2 } } } })
    ]);
    File.WriteAllLines(Path.Combine(claude,"projects","fixture","a.jsonl"), [
        JsonSerializer.Serialize(new { type = "assistant", sessionId = "a", timestamp = at, cwd = "fixture",
            message = new { id = "m", model = "fixture", stop_reason = "end_turn", usage = new
            { input_tokens = 1, output_tokens = 2, cache_creation_input_tokens = 3, cache_read_input_tokens = 4 } } })
    ]);
    var builder = Host.CreateApplicationBuilder();
    builder.Services.AddAIMonitoringLocalAgents(new(Path.Combine(root,"usage.db"), codex, claude, "fixture"));
    using var host = builder.Build();
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    await host.StartAsync(deadline.Token);
    try
    {
        var controller = host.Services.GetRequiredService<IMonitoringController>();
        var keys = new[] { "codex", "claude" }.SelectMany(provider => new[]
        {
            new SourceKey(MonitoringDomain.Agent, provider, "fixture"),
            new SourceKey(MonitoringDomain.Agent, provider, "fixture/sessions")
        });
        var states = await Task.WhenAll(keys.Select(key => controller.RefreshAsync(key, deadline.Token)));
        if (states.Length != 4 || states.Any(s => s.Error is not null || s.LastSuccess is not AgentObservation))
            throw new InvalidOperationException("Package consumer failed to collect all four sources.");
        var reader = host.Services.GetRequiredService<IConsumptionQueryReader>();
        foreach (var provider in new[] { "codex", "claude" })
        {
            var report = reader.Query(new(new(MonitoringDomain.Agent,provider,"fixture"), at.AddDays(-1), at.AddDays(1)));
            var total = report.Buckets.Single().Totals;
            if (total.EventCount != 1 || total.InputTokens != (provider == "codex" ? 10 : 8) || total.OutputTokens != 2)
                throw new InvalidOperationException("Package consumer report mismatch.");
        }
        Console.WriteLine("PACKAGE_CONSUMER_OK");
    }
    finally { await host.StopAsync(deadline.Token); }
}
finally { Directory.Delete(root, true); }
