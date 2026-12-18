using System.Collections.Immutable;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Service;
using AIMonitoring.Tray;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QuotaControlTests
{
    private sealed class Sources : IMonitoringReader, IMonitoringController
    {
        public List<SourceKey> Calls { get; } = [];
        public ImmutableArray<SourceSnapshot> Read() => [
            new(new(MonitoringDomain.Subscription,"claude","statusline/local"),null,null,null,0),
            new(new(MonitoringDomain.Subscription,"qoder","desktop-cn"),null,null,null,0),
            new(new(MonitoringDomain.Subscription,"qoder","current-cli"),null,null,null,0),
            new(new(MonitoringDomain.Agent,"qoder","local"),null,null,null,0),
            new(new(MonitoringDomain.Subscription,"codex","current-cli"),null,null,null,0)];
        public void SetEnabled(SourceKey key,bool enabled) => throw new NotSupportedException();
        public Task<SourceSnapshot> RefreshAsync(SourceKey key, CancellationToken cancellationToken = default)
        {
            Calls.Add(key);
            return Task.FromResult(Read().Single(s => s.Key == key));
        }
    }

    [Fact]
    public async Task NativeOnlyRefreshLimitsEachProviderAndLeavesCodexAndUsageUntouched()
    {
        var sources = new Sources();
        var clock = new FakeTimeProvider();
        var refresh = new LocalQuotaRefresh(sources, sources, clock, NullLogger<LocalQuotaRefresh>.Instance);
        var key = new string('A',64);
        var access = new LocalApiAccess(key, "http://localhost:5173");
        async Task<int> Send(string provider, bool authenticated = true, bool origin = false, bool query = false)
        {
            var ctx = new DefaultHttpContext();
            ctx.Request.Host = new("127.0.0.1",18765);
            ctx.Request.Method = "POST";
            if (authenticated) ctx.Request.Headers.Authorization = "Bearer " + key;
            if (origin) ctx.Request.Headers.Origin = "http://localhost:5173";
            if (query) ctx.Request.QueryString = new("?test=1");
            await access.InvokeAsync(ctx, c =>
            {
                c.Response.StatusCode = (refresh.Begin(c,provider) as IStatusCodeHttpResult)?.StatusCode ?? 200;
                return Task.CompletedTask;
            });
            return ctx.Response.StatusCode;
        }
        Assert.Equal(401,await Send("claude",false));
        Assert.Equal(403,await Send("claude",origin:true));
        Assert.Equal(403,await Send("qoder",query:true));
        Assert.Equal(404,await Send("codex"));
        Assert.Empty(sources.Calls);
        await Send("claude");
        await Send("qoder");
        await Send("qoder");
        Assert.Equal(["statusline/local","desktop-cn","current-cli"],sources.Calls.Select(k=>k.Subject));
        clock.Advance(TimeSpan.FromSeconds(30));
        await Send("qoder");
        Assert.Equal(5,sources.Calls.Count);
    }

    [Fact]
    public void TrayKeepsSourcesSeparateAndShowsVerification()
    {
        using var doc = JsonDocument.Parse("""
        {"agents":[{"provider":"qoder","qoderEdition":"cn"}],"antigravityRefresh":{"status":"verification-required"},
         "quotas":[{"provider":"qoder","sourceId":"current-cli","health":{"state":"failed"},"failureCode":"cli-not-installed"},
         {"provider":"qoder","sourceId":"desktop-global","health":{"state":"fresh"},"creditQuota":{"edition":"global","quotaExceeded":true}},
         {"provider":"qoder","sourceId":"desktop-cn","health":{"state":"fresh"},"creditQuota":{"edition":"cn","addOn":{"unit":"credits","total":400,"used":100},"organization":{"unit":"credits","total":900,"remaining":800,"available":false}}},
         {"provider":"claude","sourceId":"statusline/local","health":{"state":"failed"},"failureCode":"statusline-no-quota"}]}
        """);
        var status = QuotaStatus.Describe(doc.RootElement);
        Assert.Contains("300/400",status["qoder"]);
        Assert.DoesNotContain("组织",status["qoder"]);
        Assert.DoesNotContain("耗尽",status["qoder"]);
        Assert.Contains("未提供",status["claude"]);
        Assert.Contains("验证",status["antigravity"]);
    }
}
