using System.Text.Json;
using AIMonitoring.Agents.Codex;
using AIMonitoring.Core;
using AIMonitoring.Host;
using AIMonitoring.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class CodexSessionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-session-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1);
    private string Home => Path.Combine(_dir, "home");
    private static string Meta(string id, string source = "cli") =>
        JsonSerializer.Serialize(new { type = "session_meta", payload = new { id, cwd = "project", source } });
    private static string Event(string type, DateTimeOffset time) =>
        JsonSerializer.Serialize(new { type = "event_msg", timestamp = time, payload = new { type } });

    [Fact]
    public void LatestBoundaryWinsAndOldOpenTurnsBecomeIdle()
    {
        Write("a", [Meta("a"), Event("task_complete", Now.AddMinutes(-1)), Event("task_started", Now.AddSeconds(-5))]);
        Write("b", [Meta("b"), Event("task_complete", Now.AddMinutes(-1))]);
        Write("c", [Meta("c"), Event("task_started", Now.AddHours(-1))]);
        Write("d", [Meta("d"), Event("task_complete", Now.AddHours(-1))]);
        Write("e", [Meta("e"), Event("turn_aborted", Now.AddSeconds(-1))]);
        Write("f", [Meta("f", "exec"), Event("task_started", Now.AddSeconds(-1))]);
        var scan = new CodexSessionScanner().Scan(Home, Now);
        var sessions = scan.Sessions.ToDictionary(x => x.SessionId);
        Assert.Equal(SessionActivity.Working, sessions["a"].Activity);
        Assert.Equal(SessionActivity.NeedsUser, sessions["b"].Activity);
        Assert.Equal(SessionActivity.Idle, sessions["c"].Activity);
        Assert.Equal(SessionActivity.Idle, sessions["d"].Activity);
        Assert.Equal(SessionActivity.Idle, sessions["e"].Activity);
        Assert.False(sessions.ContainsKey("f"));
        Assert.Equal(6, scan.Coverage.DiscoveredFiles);
    }

    [Fact]
    public void ProgressKeepsOpenTurnsAliveButDoesNotOverrideCompletion()
    {
        var large = JsonSerializer.Serialize(new { type = "ignored", data = new string('x', 1100000) });
        Write("active", [Meta("active"), Event("task_started", Now.AddMinutes(-30)), large,
            Event("token_count", Now.AddMinutes(-1))]);
        Write("done", [Meta("done"), Event("task_started", Now.AddMinutes(-30)),
            Event("task_complete", Now.AddMinutes(-21)), Event("token_count", Now.AddMinutes(-1))]);
        var sessions = new CodexSessionScanner().Scan(Home, Now).Sessions.ToDictionary(x => x.SessionId);
        Assert.Equal(SessionActivity.Working, sessions["active"].Activity);
        Assert.Equal(SessionActivity.Idle, sessions["done"].Activity);
    }

    [Theory]
    [InlineData("event_msg", "item_completed", "active", SessionActivity.Working)]
    [InlineData("token_usage_record", null, "active", SessionActivity.Working)]
    [InlineData("token_usage_record", null, "another", SessionActivity.Idle)]
    public void TaggedProgressCrossesUntaggedUserMessages(string type, string? subtype, string progressTurn,
        SessionActivity expected)
    {
        var start = JsonSerializer.Serialize(new { type = "event_msg", timestamp = Now.AddMinutes(-25),
            payload = new { type = "task_started", turn_id = "active" } });
        var user = JsonSerializer.Serialize(new { type = "response_item", timestamp = Now.AddMinutes(-24),
            payload = new { type = "message", role = "user" } });
        var progress = JsonSerializer.Serialize(new { type, timestamp = Now.AddMinutes(-1),
            turn_id = progressTurn, payload = new { type = subtype } });
        Write("active", [Meta("active"), start, user, user, progress]);
        Assert.Equal(expected, Assert.Single(new CodexSessionScanner().Scan(Home, Now).Sessions).Activity);
    }

    [Fact]
    public void PartialTrailingRecordDoesNotOverrideCompleteBoundary()
    {
        var path = Write("a", [Meta("a"), Event("task_complete", Now.AddSeconds(-2))]);
        File.AppendAllText(path, "{\"type\":\"event_msg\",");
        var scan = new CodexSessionScanner().Scan(Home, Now);
        Assert.Equal(SessionActivity.NeedsUser, Assert.Single(scan.Sessions).Activity);
        File.AppendAllText(path, "bad}\n");
        scan = new CodexSessionScanner().Scan(Home, Now);
        Assert.Equal(SessionActivity.Unknown, Assert.Single(scan.Sessions).Activity);
    }

    [Fact]
    public void SessionDiscoveryLimitReportsDeferredFiles()
    {
        Write("a", [Meta("a")]);
        Write("b", [Meta("b")]);
        var scan = new CodexSessionScanner().Scan(Home, Now, limit: 1);
        Assert.Single(scan.Sessions);
        Assert.Equal(1, scan.Coverage.DeferredFiles);
    }

    [Fact]
    public async Task HostSchedulesSessionsAndConsumptionIndependently()
    {
        var token = JsonSerializer.Serialize(new { type = "event_msg", timestamp = Now, payload = new
        {
            type = "token_count", info = new {
                last_token_usage = new { input_tokens = 100, output_tokens = 10 },
                total_token_usage = new { input_tokens = 100, output_tokens = 10 } }
        } });
        Write("a", [Meta("a"), Event("task_complete", Now), token]);
        var store = new SqliteConsumptionStore(Path.Combine(_dir, "ledger.db"));
        var key = new SourceKey(MonitoringDomain.Agent, "codex", "test");
        var sessions = new CodexSessionSource(Home, key.Subject);
        var usage = new CodexConsumptionSource(Home, key, store);
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Services.AddAIMonitoring();
        builder.Services.AddSingleton<IMonitoringSource>(sessions);
        builder.Services.AddSingleton<IMonitoringSource>(usage);
        using var host = builder.Build();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await host.StartAsync(timeout.Token);
        try
        {
            var controller = host.Services.GetRequiredService<IMonitoringController>();
            var results = await Task.WhenAll(controller.RefreshAsync(sessions.Key, timeout.Token),
                controller.RefreshAsync(usage.Key, timeout.Token));
            var sessionObservation = Assert.IsType<AgentObservation>(results[0].LastSuccess);
            var usageObservation = Assert.IsType<AgentObservation>(results[1].LastSuccess);
            Assert.Single(sessionObservation.Sessions);
            Assert.Null(sessionObservation.InputTokens);
            Assert.Empty(usageObservation.Sessions);
            Assert.Equal(100L, usageObservation.RecordedConsumption!.InputTokens);
            Assert.Equal(0, usageObservation.Coverage!.FailedFiles);
        }
        finally { await host.StopAsync(timeout.Token); }
    }

    private string Write(string name, string[] lines)
    {
        var root = Path.Combine(Home, "sessions");
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name + ".jsonl");
        File.WriteAllLines(path, lines);
        return path;
    }

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
}
