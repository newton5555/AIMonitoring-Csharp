using AIMonitoring.Core;
using AIMonitoring.Sdk;
using AIMonitoring.Service;
using AIMonitoring.Storage;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QuotaHistoryEndpointTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-quota-api-" + Guid.NewGuid().ToString("N"));
    private static readonly string A = new('A', 64), B = new('B', 64);
    private static readonly DateTimeOffset At = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private LocalMonitoringOptions Options => new(new(Path.Combine(_dir, "usage.db"), CodexHome: _dir),
        new([new(A, "fixture", _dir), new(B, "fixture", _dir, Enabled: false)]), Path.Combine(_dir, "quota.db"));
    private static DefaultHttpContext Request(string id, string extra = "", string range = "from=2026-11-01&to=2026-11-02")
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.QueryString = new QueryString("?sourceId=" + id + "&" + range + extra);
        return ctx;
    }
    private static int? Code(IResult result) => ((IStatusCodeHttpResult)result).StatusCode;
    private static QuotaHistoryView View(IResult result) => Assert.IsType<QuotaHistoryView>(((IValueHttpResult)result).Value);

    [Fact]
    public async Task ReadPagesPreserveTicksAccountIsolationAndUnknownQuota()
    {
        var store = new SqliteSubscriptionHistoryStore(Options.QuotaHistoryPath!);
        SubscriptionObservation Sample(DateTimeOffset time, double? used) => new(time, "fixture",
            [new("weekly", used, At.AddDays(7)) { Duration = TimeSpan.FromDays(7), LimitId = "codex", Slot = "primary" }],
            null, null);
        var account = new SourceKey(MonitoringDomain.Subscription, "codex", A);
        store.Append(account, Sample(At.AddTicks(1), 30));
        store.Append(account, Sample(At.AddTicks(2), null));
        store.Append(account, Sample(At.AddDays(1), 100));
        store.Append(account with { Subject = B }, Sample(At.AddTicks(1), 90));
        using var endpoint = new QuotaHistoryEndpoint(Options, store);
        var first = View(await endpoint.ReadAsync(Request(A.ToLowerInvariant(), "&pageSize=1")));
        Assert.Equal(A, first.SourceId);
        Assert.True(first.AccountVerified);
        Assert.Equal(70d, Assert.Single(Assert.Single(first.Samples).Windows).RemainingPercent);
        Assert.Equal(At.AddTicks(1), first.NextAfter);
        var after = Uri.EscapeDataString(first.NextAfter!.Value.ToString("O"));
        var second = View(await endpoint.ReadAsync(Request(A, "&pageSize=1&after=" + after)));
        Assert.Null(Assert.Single(Assert.Single(second.Samples).Windows).RemainingPercent);
        Assert.Null(second.NextAfter);
        Assert.Equal(404, Code(await endpoint.ReadAsync(Request(B))));
        Assert.Equal(404, Code(await endpoint.ReadAsync(Request(new string('C', 64)))));
    }

    [Theory]
    [InlineData("&pageSize=0")]
    [InlineData("&pageSize=101")]
    [InlineData("&after=2026-11-02T00%3A00%3A00Z")]
    [InlineData("&after=2026-10-31T23%3A59%3A59Z")]
    [InlineData("&from=2026-11-01")]
    [InlineData("&provider=claude")]
    public async Task InvalidParametersFailClosed(string extra)
    {
        using var endpoint = new QuotaHistoryEndpoint(Options);
        Assert.Equal(400, Code(await endpoint.ReadAsync(Request(A, extra))));
    }

    [Fact]
    public async Task BoundsAndMissingStoreAreExplicit()
    {
        using var endpoint = new QuotaHistoryEndpoint(Options);
        Assert.Equal(400, Code(await endpoint.ReadAsync(Request("statusline%2Flocal"))));
        Assert.Equal(400, Code(await endpoint.ReadAsync(Request(A, range: "from=2026-01-01&to=2026-12-01"))));
        Assert.Equal(503, Code(await endpoint.ReadAsync(Request(A))));
    }

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
}
