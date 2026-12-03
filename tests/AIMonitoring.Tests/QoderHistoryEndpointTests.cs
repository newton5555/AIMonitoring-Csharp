using System.Collections.Immutable;
using AIMonitoring.Agents.Qoder;
using AIMonitoring.Core;
using AIMonitoring.Sdk;
using AIMonitoring.Service;
using AIMonitoring.Storage;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QoderHistoryEndpointTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aim-qoder-api-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = new(2026,12,3,12,0,0,TimeSpan.Zero);
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Reader(ImmutableArray<SourceSnapshot> snapshots) : IMonitoringReader
    {
        public ImmutableArray<SourceSnapshot> Read() => snapshots;
    }

    [Fact]
    public async Task SnapshotAndHistoryKeepCreditsSeparateAndPreserveSessionState()
    {
        var project = Directory.CreateDirectory(Path.Combine(_root,"projects")).FullName;
        File.WriteAllText(Path.Combine(project,"fixture.jsonl"),
            """{"type":"assistant","timestamp":"2026-12-03T11:00:00Z","message":{"usage":{"request_id":"private-fixture","credits":1.125,"billable":true},"stop_reason":"end_turn"}}""" + "\n");
        var clock = new FixedClock();
        var options = new LocalMonitoringOptions(new(Path.Combine(_root,"usage.db"), Subject:"fixture", QoderHome:_root),TimeZoneId:"UTC");
        var ledger = new QoderCreditLedger(Path.Combine(_root,"credit.db"));
        var stats = new QoderCreditStatistics(ledger,TimeZoneInfo.Utc);
        var key = new SourceKey(MonitoringDomain.Agent,"qoder","fixture");
        var creditSource = new QoderCreditSource(_root,ledger,key,TimeZoneInfo.Utc,clock:clock);
        var usage = Assert.IsType<AgentObservation>(await creditSource.CollectAsync(default));
        var sessions = await new QoderSessionSource(_root,"fixture",clock).CollectAsync(default);
        var quota = new CreditAccountQuota("global","fixture",new(100m,20m,80m,20m,"credits",true),null,null,20m,null,false,false);
        var observation = new SubscriptionObservation(Now.AddMinutes(-15),"fixture",[],null,null){CreditQuota=quota};
        ImmutableArray<SourceSnapshot> snapshots =
        [
            new(key,usage,Now,null,1),
            new(key with {Subject="fixture/sessions"},sessions,Now,null,1),
            new(new(MonitoringDomain.Subscription,"qoder","current-cli"),observation,Now,"QoderCliAuthExpiredException",1)
        ];
        var tokens=new ConsumptionStatistics(new SqliteConsumptionStore(options.Agents.DatabasePath),clock,TimeZoneInfo.Utc);
        using var publisher=new SnapshotPublisher(new Reader(snapshots),tokens,options,clock);
        var frame=publisher.Build(snapshots,Now);
        var agent=Assert.Single(frame.Agents);
        Assert.Equal(SessionActivity.Idle,agent.Activity);
        Assert.Null(agent.RecordedLifetime);
        Assert.Equal(1.125m,agent.CreditUsage?.Today?.BillableCredits);
        var q=Assert.Single(frame.Quotas);
        Assert.Equal("authorization-expired",q.FailureCode);
        Assert.Equal("failed",q.Health.State);
        Assert.Null(q.CreditQuota);
        Assert.Equal(80m,q.LastCreditQuota?.Included?.Remaining);
        Assert.False(q.AccountVerified);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await publisher.StartAsync(deadline.Token);
        try
        {
            while(publisher.Latest is null) await Task.Delay(20,deadline.Token);
            using var endpoint=new HistoryEndpoint(tokens,options,publisher,clock,stats);
            var result=await endpoint.ReadRecentForWallpaperAsync(new DefaultHttpContext(),"qoder");
            var days=Assert.IsType<WallpaperDailyCredits[]>(((IValueHttpResult)result).Value);
            Assert.Equal(15,days.Length);
            Assert.Equal(0m,days[0].TotalCredits);
            Assert.Equal(1.125m,days[^1].TotalCredits);
            var request=new DefaultHttpContext();
            request.Request.QueryString=new QueryString("?from=2026-12-02&to=2026-12-04");
            var api=Assert.IsType<QoderHistoryView>(((IValueHttpResult)
                await endpoint.ReadAsync(request,"qoder","2026-12-02","2026-12-04")).Value);
            Assert.Equal("credits",api.Unit);
            Assert.True(api.History.ConsistentRead);
            Assert.Equal(1.125m,api.History.Days[^1].Period.BillableCredits);
            Assert.Equal(404,((IStatusCodeHttpResult)await endpoint.ReadRecentForWallpaperAsync(new DefaultHttpContext(),"codex")).StatusCode);
        }
        finally { await publisher.StopAsync(CancellationToken.None); }
    }

    public void Dispose()
    {
        if(Directory.Exists(_root))Directory.Delete(_root,true);
    }
}
