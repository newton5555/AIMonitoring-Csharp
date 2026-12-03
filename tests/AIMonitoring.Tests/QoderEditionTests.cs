using AIMonitoring.Agents.Qoder;
using AIMonitoring.Core;
using AIMonitoring.Sdk;
using AIMonitoring.Service;
using AIMonitoring.Subscriptions.Qoder;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QoderEditionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aim-qoder-edition-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void ExplicitEditionSwitchResolvesOnlySelectedRootsAndNativeNames()
    {
        var home = Path.Combine(_root, "home");
        var app = Path.Combine(_root, "app");
        var globalLogs = Directory.CreateDirectory(Path.Combine(app, "com.qoder.app.stable", "logs")).FullName;
        var cnLogs = Directory.CreateDirectory(Path.Combine(app, "com.qodercn.app.stable", "logs")).FullName;
        var options = new LocalMonitoringOptions(new(Path.Combine(_root, "usage.db"), ClaudeHome: home));
        var cn = LocalStartup.ApplyQoderEdition(options, "cn", home, app);
        Assert.Equal("cn", cn.Agents.QoderEdition);
        Assert.Equal(Path.Combine(home, ".qoder-cn"), cn.Agents.QoderHome);
        Assert.Equal(cnLogs, cn.QoderDesktopLogsRoot);
        Assert.True(cn.QoderAutoDiscover);
        var global = LocalStartup.ApplyQoderEdition(cn, "global", home, app);
        Assert.Equal(globalLogs, global.QoderDesktopLogsRoot);
        Assert.Equal(Path.Combine(home, ".qoder"), global.Agents.QoderHome);
        Assert.Equal(home, global.Agents.ClaudeHome);
        var suffix = OperatingSystem.IsWindows() ? ".exe" : "";
        Assert.True(QoderCliDiscovery.IsNativePath(Path.Combine(home,"qoderclicn"+suffix),"cn"));
        Assert.False(QoderCliDiscovery.IsNativePath(Path.Combine(home,"qodercli"+suffix),"cn"));
        Assert.False(QoderCliDiscovery.IsNativePath(Path.Combine(home,"qoderclicn"+suffix),"global"));
        using var container = new ServiceCollection().AddAIMonitoringLocalMonitoring(cn).BuildServiceProvider();
        var sources = container.GetServices<IMonitoringSource>().Where(x=>x.Key.Provider=="qoder").ToArray();
        Assert.Contains(sources, x=>x.Key.Subject=="desktop-cn");
        Assert.DoesNotContain(sources, x=>x.Key.Subject=="desktop-global");
        Assert.Single(sources, x=>x.Key.Subject=="current-cli");
    }

    [Fact]
    public void CnAndGlobalLedgersRemainSeparate()
    {
        var home = Directory.CreateDirectory(Path.Combine(_root, "projects")).FullName;
        File.WriteAllText(Path.Combine(home,"fixture.jsonl"),
            """{"type":"assistant","timestamp":"2026-12-03T11:00:00Z","message":{"usage":{"request_id":"fixture","credits":1.125,"billable":true}}}"""+"\n");
        var globalDb=Path.Combine(_root,"usage.db.qoder-credits");
        var cnDb=Path.Combine(_root,"usage.db.qoder-cn-credits");
        var global=new QoderCreditLedger(globalDb);
        var cn=new QoderCreditLedger(cnDb);
        var from=new DateTimeOffset(2026,12,3,0,0,0,TimeSpan.Zero);
        Assert.True(new QoderCreditScanner(_root,QoderEdition.China,cn).Scan().Complete);
        Assert.Equal(1.125m,cn.Read(QoderEdition.China,from,from.AddDays(1)).BillableCredits);
        Assert.Equal(0m,global.Read(QoderEdition.Global,from,from.AddDays(1)).BillableCredits);
        Assert.Equal(0m,cn.Read(QoderEdition.Global,from,from.AddDays(1)).BillableCredits);
        Assert.Equal("cn",new QoderCreditStatistics(cn,TimeZoneInfo.Utc).Read(QoderEdition.China,from.AddHours(12),true,default).Edition);
        var q=QoderQuotaParser.Parse(Encoding.UTF8.GetBytes("""{"totalUsagePercentage":40}"""),QoderPercentageFormat.Points,"cn");
        Assert.Equal("cn",q?.Edition);
    }

    public void Dispose()
    {
        if(Directory.Exists(_root)) Directory.Delete(_root,true);
    }
}
