using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Agents.Claude;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ClaudeSessionTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "aimonitoring-claude-session-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(2);
    private static string Row(string id, string type, string? stop = null, int minutes = 1,
        bool side = false, bool error = false) => JsonSerializer.Serialize(new
        {
            sessionId = id, type, timestamp = Now.AddMinutes(-minutes), cwd = "fixture",
            isSidechain = side, isApiErrorMessage = error, message = new { stop_reason = stop }
        });

    [Fact]
    public void BoundariesAndSidechainFiltering()
    {
        Write("done", [Row("done","user"), Row("done","assistant","end_turn"), Row("done","user",side:true)]);
        Write("work", [Row("work","assistant","tool_use")]);
        Write("old", [Row("old","assistant","end_turn",30)]);
        Write("error", [Row("error","assistant","stop_sequence",error:true)]);
        Write("stale", [Row("stale","user",minutes:10)]);
        Write("agent-x", [Row("agent-x","assistant","end_turn")]);
        var result = new ClaudeSessionScanner().Scan(_home, Now);
        Assert.Equal(5, result.Sessions.Length);
        var byId = result.Sessions.ToDictionary(x => x.SessionId);
        Assert.Equal(SessionActivity.NeedsUser, byId["done"].Activity);
        Assert.Equal(SessionActivity.Working, byId["work"].Activity);
        Assert.Equal(SessionActivity.Idle, byId["old"].Activity);
        Assert.Equal(SessionActivity.Unknown, byId["error"].Activity);
        Assert.Equal(SessionActivity.Unknown, byId["stale"].Activity);
        Assert.All(result.Sessions, s => Assert.Equal("fixture", s.Project));
    }

    [Fact]
    public void PartialTailUsesPreviousBoundaryButMalformedCompleteLineDoesNot()
    {
        var path = Write("partial", [Row("partial","assistant","end_turn")]);
        File.AppendAllText(path, "{");
        Write("bad", [Row("bad","assistant","end_turn"), "broken"]);
        var result = new ClaudeSessionScanner().Scan(_home, Now);
        Assert.Equal(2, result.Sessions.Length);
        Assert.Equal(SessionActivity.NeedsUser, result.Sessions.Single(s => s.SessionId == "partial").Activity);
        Assert.Equal(SessionActivity.Unknown, result.Sessions.Single(s => s.SessionId == "bad").Activity);
    }

    [Fact]
    public async Task SourceReportsBoundedCoverageAndIndependentKey()
    {
        Write("a", [Row("a","user")]);
        Write("b", [Row("b","user")]);
        var scan = new ClaudeSessionScanner().Scan(_home, Now, 1);
        Assert.Single(scan.Sessions);
        Assert.Equal(1, scan.Coverage.DeferredFiles);
        var source = new ClaudeSessionSource(_home, "fixture");
        Assert.Equal("fixture/sessions", source.Key.Subject);
        var observation = Assert.IsType<AgentObservation>(await source.CollectAsync(default));
        Assert.Equal(2, observation.Sessions.Length);
        Assert.Null(observation.RecordedConsumption);
    }

    private string Write(string id, string[] lines)
    {
        var root = Path.Combine(_home,"projects","fixture");
        Directory.CreateDirectory(root);
        var path = Path.Combine(root,id+".jsonl");
        File.WriteAllLines(path,lines);
        return path;
    }
    public void Dispose() { if (Directory.Exists(_home)) Directory.Delete(_home,true); }
}
