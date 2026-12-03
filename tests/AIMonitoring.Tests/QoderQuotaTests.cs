using System.Text;
using AIMonitoring.Subscriptions.Qoder;
using AIMonitoring.Core;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QoderQuotaTests
{
    private static CreditAccountQuota? Parse(string json) => QoderQuotaParser.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void PreservesSeparateBucketsAndExpiry()
    {
        var q = Assert.IsType<CreditAccountQuota>(Parse("""
            {"usage":{"userId":"not exported","userType":"pro","expiresAt":1798761600000,
            "userQuota":{"total":1000,"used":125.75,"remaining":874.25,"percentage":12.575,"unit":"credits"},
            "addOnQuota":{"total":100,"used":0,"remaining":100,"percentage":0,"unit":"credits"},
            "orgResourcePackage":{"cap":500,"used":50,"remaining":450,"unit":"credits","available":false},
            "isQuotaExceeded":false,"totalUsagePercentage":10.5,"isPlanQuotaProrated":true,
            "upgradeUrl":"not exported","session":{"total_credits":25}}}
            """));
        Assert.Equal("global",q.Edition);
        Assert.Equal("pro",q.Plan);
        Assert.Equal(874.25m,q.Included?.Remaining);
        Assert.Equal(100m,q.AddOn?.Remaining);
        Assert.Equal(450m,q.Organization?.Remaining);
        Assert.False(q.Organization?.Available);
        Assert.Equal(10.5m,q.OverallUsedPercent);
        Assert.False(q.QuotaExceeded);
        Assert.True(q.Prorated);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1798761600000),q.ExpiresAt);
        var serialized = System.Text.Json.JsonSerializer.Serialize(q);
        Assert.DoesNotContain("not exported",serialized);
        Assert.DoesNotContain("session",serialized,StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingAndSessionOnlyDoNotCreateQuota()
    {
        Assert.Null(Parse("null"));
        Assert.Null(Parse("""{"session":{"total_credits":15}}"""));
        Assert.Null(Parse("""{"usage":null,"session":{"total_credits":15}}"""));
        Assert.Null(Parse("""{"userQuota":{"total":999,"unit":"tokens"}}"""));
        Assert.Null(Parse("""{"userType":"pro","userQuota":{"total":100}}"""));
    }

    [Fact]
    public void UnknownFieldsAndTrueZeroStayDistinct()
    {
        var q = Assert.IsType<CreditAccountQuota>(Parse("""
            {"userQuota":{"total":100,"used":100,"remaining":0,"percentage":100,"unit":"credits"},
            "addOnQuota":{"total":-1,"remaining":"0","percentage":102,"unit":"credits"},
            "expiresAt":999999999999999999,"totalUsagePercentage":-1,"isQuotaExceeded":true}
            """));
        Assert.Equal(0m,q.Included?.Remaining);
        Assert.True(q.QuotaExceeded);
        Assert.Null(q.AddOn);
        Assert.Null(q.ExpiresAt);
        Assert.Null(q.OverallUsedPercent);
    }
}
