using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Agents.Qoder;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QoderSessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aim-qoder-session-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = new(2026,12,3,12,0,0,TimeSpan.Zero);
    private string PathFor(string relative = "main.jsonl")
    {
        var path = Path.Combine(_root, "projects", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private static string Row(string type, int minutesAgo, string? stop = null, string? tool = null,
        bool sidechain = false, bool error = false, string? subtype = null) =>
        JsonSerializer.Serialize(new
        {
            type, timestamp = Now.AddMinutes(-minutesAgo), isSidechain = sidechain, isApiErrorMessage = error, subtype,
            message = new { stop_reason = stop, content = tool is null ? Array.Empty<object>() : [new { type = "tool_use", name = tool }] }
        });

    [Theory]
    [InlineData("user",1,null,null,SessionActivity.Working)]
    [InlineData("assistant",1,"tool_use","Bash",SessionActivity.Working)]
    [InlineData("assistant",1,"tool_use","AskUserQuestion",SessionActivity.NeedsUser)]
    [InlineData("assistant",15,"tool_use","ExitPlanMode",SessionActivity.NeedsUser)]
    [InlineData("assistant",1,"end_turn",null,SessionActivity.Idle)]
    [InlineData("assistant",1,"stop_sequence",null,SessionActivity.Idle)]
    [InlineData("user",10,null,null,SessionActivity.Unknown)]
    [InlineData("user",25,null,null,SessionActivity.Idle)]
    [InlineData("user",-2,null,null,SessionActivity.Unknown)]
    public void MapsRecentMeaningfulMessage(string type, int ago, string? stop, string? tool, SessionActivity expected)
    {
        var path = PathFor();
        File.WriteAllLines(path, [Row(type, ago, stop, tool), Row("active-leaf",0), Row("runtime-config",0)]);
        Assert.Equal(expected,QoderSessionScanner.ReadActivity(path,Now).Activity);
    }

    [Fact]
    public void SkipsMetadataSidechainsAndPartialTail()
    {
        var path=PathFor();
        File.WriteAllLines(path,[Row("assistant",1,"end_turn"),Row("user",0,sidechain:true),Row("attachment",0)]);
        File.AppendAllText(path, "{\"type\":\"user\"");
        Assert.Equal(SessionActivity.Idle,QoderSessionScanner.ReadActivity(path,Now).Activity);
        File.WriteAllLines(path,[Row("assistant",1,"tool_use","Bash"),Row("assistant",0,error:true)]);
        Assert.Equal(SessionActivity.Unknown,QoderSessionScanner.ReadActivity(path,Now).Activity);
        File.WriteAllLines(path,[Row("user",10),Row("system",1,subtype:"api_retry")]);
        Assert.Equal(SessionActivity.Working,QoderSessionScanner.ReadActivity(path,Now).Activity);
    }

    [Fact]
    public void BoundedTailAndSubagentExclusion()
    {
        var path=PathFor();
        // Sparse prefix stands in for a large historical transcript; only the complete tail is inspected.
        using (var stream=File.Create(path))
        {
            stream.SetLength(128L*1024*1024);
            stream.Position=stream.Length;
            using var writer=new StreamWriter(stream);
            writer.WriteLine();
            writer.WriteLine(Row("assistant",1,"end_turn"));
        }
        File.WriteAllLines(PathFor("subagents/helper.jsonl"),[Row("user",0)]);
        var result=new QoderSessionScanner(_root).Scan(Now,default);
        Assert.Single(result.Sessions);
        Assert.Equal(SessionActivity.Idle,result.Sessions[0].Activity);
        Assert.Equal(1,result.Coverage?.DiscoveredFiles);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root,true);
    }
}
