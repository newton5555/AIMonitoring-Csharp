using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Subscriptions.Antigravity;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class GeminiQuotaTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void LiveQuotaOnlyReturnsGeminiPoolsAndPreservesPercentUnits()
    {
        using var doc = JsonDocument.Parse("""
            {"response":{"groups":[
              {"buckets":[{"bucketId":"3p-weekly","window":"weekly","remainingFraction":0.99},
                          {"bucketId":"3p-5h","window":"5h","remainingFraction":0.01}]},
              {"buckets":[{"bucketId":"gemini-weekly","window":"weekly","remainingFraction":0.275,"resetTime":"2026-12-05T10:00:00Z"},
                          {"bucketId":"gemini-5h","window":"5h","remainingFraction":{"value":0.8},"resetTime":"2026-12-01T10:00:00Z"}]}
            ]}}
            """);
        var result = Assert.IsType<SubscriptionObservation>(GeminiQuotaParser.ParseLive(doc.RootElement, Now, "Google AI Pro"));
        Assert.Equal("Google AI Pro", result.Plan);
        Assert.Equal(Now, result.ObservedAt);
        Assert.Equal(2, result.Quotas.Length);
        Assert.All(result.Quotas, q => Assert.Equal("gemini", q.LimitId));
        Assert.Equal(72.5, result.Quotas.Single(q => q.Duration == TimeSpan.FromDays(7)).UsedPercent!.Value, 6);
        Assert.Equal(20, result.Quotas.Single(q => q.Duration == TimeSpan.FromHours(5)).UsedPercent!.Value, 6);
        Assert.All(result.Quotas, q => Assert.NotNull(q.ResetsAt));
    }

    [Fact]
    public void MissingDisabledInvalidAndThirdPartyWindowsDoNotInventQuota()
    {
        using var doc = JsonDocument.Parse("""
            {"groups":[{"buckets":[
              {"bucketId":"3p-weekly","remainingFraction":1},
              {"bucketId":"gemini-weekly","window":"weekly","disabled":true,"remainingFraction":1},
              {"bucketId":"gemini-5h","window":"5h","remainingFraction":1.1}]}]}
            """);
        Assert.Empty(GeminiQuotaParser.ParseLive(doc.RootElement, Now)!.Quotas);
        using var ambiguous = JsonDocument.Parse("""
            {"groups":[{"buckets":[{"bucketId":"gemini-weekly","remainingFraction":0.8},{"bucketId":"gemini-weekly","remainingFraction":0.9}]}]}
            """);
        Assert.Null(GeminiQuotaParser.ParseLive(ambiguous.RootElement, Now));
        using var wrongWindow = JsonDocument.Parse("""
            {"groups":[{"buckets":[{"bucketId":"gemini-5h","window":"daily","remainingFraction":0.8}]}]}
            """);
        Assert.Empty(GeminiQuotaParser.ParseLive(wrongWindow.RootElement, Now)!.Quotas);
    }

    [Fact]
    public void IslandCacheUsesOriginalTimestampAndRejectsStaleCache()
    {
        using var doc = JsonDocument.Parse("""
            {"AntigravityUsageStore.lastSnapshot.v1":{
              "UpdatedAt":"2026-12-01T07:55:00Z","Email":"not-for-display@example.test",
              "Snapshot":{"TierLabel":"Google AI Pro","Buckets":[
                {"BucketId":"gemini-weekly","Window":"weekly","UsedPercent":0.725,"ResetAt":"2026-12-06T08:00:00Z"},
                {"BucketId":"3p-weekly","Window":"weekly","UsedPercent":0.4},
                {"BucketId":"gemini-5h","Window":"5h","UsedPercent":0,"ResetAt":"2026-12-01T09:00:00Z"}]}}}
            """);
        var result = Assert.IsType<SubscriptionObservation>(GeminiQuotaParser.ParseIslandCache(doc.RootElement, Now, TimeSpan.FromMinutes(10)));
        Assert.Equal(Now.AddMinutes(-5), result.ObservedAt);
        Assert.Equal("Google AI Pro", result.Plan);
        Assert.Equal(2, result.Quotas.Length);
        Assert.Equal(72.5, result.Quotas.Single(q => q.Duration == TimeSpan.FromDays(7)).UsedPercent!.Value, 6);
        Assert.Equal(0, result.Quotas.Single(q => q.Duration == TimeSpan.FromHours(5)).UsedPercent);
        Assert.Null(GeminiQuotaParser.ParseIslandCache(doc.RootElement, Now.AddMinutes(11), TimeSpan.FromMinutes(10)));
        Assert.Null(GeminiQuotaParser.ParseIslandCache(doc.RootElement, Now.AddMinutes(-6), TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void TierNameIsReadFromUserTierNotLegacyPlan()
    {
        using var doc = JsonDocument.Parse("""
            {"userStatus":{"email":"not-for-display@example.test","userTier":{"name":"Antigravity Starter Quota"},"planStatus":{"planInfo":{"planName":"Pro"}}}}
            """);
        Assert.Equal("Antigravity Starter Quota", GeminiQuotaParser.ParsePlan(doc.RootElement));
    }

    [Fact]
    public void StatuslineOnlyGeminiAndRejectsStaleOrExpiredWindows()
    {
        using var doc = JsonDocument.Parse("""
            {"version":1,"captured_at":"2026-12-01T07:59:00Z","plan_tier":"Google AI Pro","quota":{
              "gemini-weekly":{"remaining_fraction":0.75,"reset_time":"2026-12-05T10:00:00Z"},
              "gemini-5h":{"remaining_fraction":0,"reset_time":"2026-12-01T09:00:00Z"},
              "3p-weekly":{"remaining_fraction":0.1}}}
            """);
        var result = Assert.IsType<SubscriptionObservation>(GeminiStatuslineQuotaSource.Parse(doc.RootElement, Now));
        Assert.Equal("Google AI Pro", result.Plan);
        Assert.Equal(Now.AddMinutes(-1), result.ObservedAt);
        Assert.Equal(2, result.Quotas.Length);
        Assert.Equal(25, result.Quotas.Single(q => q.Duration == TimeSpan.FromDays(7)).UsedPercent);
        Assert.Equal(100, result.Quotas.Single(q => q.Duration == TimeSpan.FromHours(5)).UsedPercent);
        Assert.Null(GeminiStatuslineQuotaSource.Parse(doc.RootElement, Now.AddMinutes(10)));

        using var expired = JsonDocument.Parse("""
            {"version":1,"captured_at":"2026-12-01T07:59:00Z","quota":{
              "gemini-weekly":{"remaining_fraction":0.75,"reset_time":"2026-12-01T07:58:00Z"},
              "gemini-5h":{"remaining_fraction":0.5,"disabled":true}}}
            """);
        Assert.Empty(GeminiStatuslineQuotaSource.Parse(expired.RootElement, Now)!.Quotas);
    }
}
