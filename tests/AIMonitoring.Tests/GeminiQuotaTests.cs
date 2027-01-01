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
    public void StatuslineRejectsMalformedResetButRetainsSiblingWithUnknownReset()
    {
        using var doc = JsonDocument.Parse("""
            {"version":1,"captured_at":"2026-12-01T07:55:00Z","quota":{
              "gemini-5h":{"remaining_fraction":0,"reset_time":"invalid"},
              "gemini-weekly":{"remaining_fraction":1,"reset_time":null}}}
            """);
        var window = Assert.Single(GeminiStatuslineQuotaSource.Parse(doc.RootElement, Now)!.Quotas);
        Assert.Equal(TimeSpan.FromDays(7), window.Duration);
        Assert.Equal(0d, window.UsedPercent);
    }

    [Fact]
    public void IslandRejectsDisabledAndMalformedResetWindows()
    {
        using var doc = JsonDocument.Parse("""
            {"AntigravityUsageStore.lastSnapshot.v1":{"UpdatedAt":"2026-12-01T07:55:00Z",
              "Snapshot":{"Buckets":[
                {"BucketId":"gemini-weekly","Disabled":true,"UsedPercent":0.2},
                {"BucketId":"gemini-5h","ResetAt":"invalid","UsedPercent":1}]}}}
            """);
        Assert.Empty(GeminiQuotaParser.ParseIslandCache(doc.RootElement, Now, TimeSpan.FromMinutes(10))!.Quotas);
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
    [Fact]
    public void DedicatedUsageRequiresKnownVersionAndExplicitVerificationMessage()
    {
        Assert.False(GeminiHeadlessQuotaSource.SupportsUsageCommand("1.5.21"));
        Assert.False(GeminiHeadlessQuotaSource.SupportsUsageCommand("unknown"));
        Assert.True(GeminiHeadlessQuotaSource.SupportsUsageCommand("1.5.22"));
        Assert.True(GeminiHeadlessQuotaSource.SupportsUsageCommand("1.6.0"));
        Assert.True(GeminiHeadlessQuotaSource.RequiresVerification(
            "Error: Eligibility check failed: Your current account is not eligible for Antigravity. Verify your account to continue.\n"));
        Assert.False(GeminiHeadlessQuotaSource.RequiresVerification("Network timeout. Verify your account to continue."));
    }

    private const string Headless = """
        {"conversation_id":"","status":"SUCCESS","response":"ignored display text","num_turns":0,
         "usage":{"input_tokens":0,"output_tokens":0,"thinking_tokens":0,"cache_read_tokens":0,"total_tokens":0},
         "command":{"name":"usage","data":{"groups":[
           {"name":"Gemini Models","buckets":[
             {"id":"gemini-weekly","window":"weekly","remaining_fraction":0.74909508228302,"reset_time":"2026-12-08T07:48:32Z"},
             {"id":"gemini-5h","window":"5h","remaining_fraction":1,"reset_time":"2026-12-01T18:46:09Z"}]},
           {"name":"Third Party","buckets":[{"id":"3p-weekly","window":"weekly","remaining_fraction":0.9}]}]}}}
        """;

    private static SubscriptionObservation? ParseHeadless(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return GeminiHeadlessQuotaSource.Parse(doc.RootElement, Now);
    }

    [Fact]
    public void HeadlessOfficialEnvelopeKeepsExactFractionsAndAbsoluteResetTimes()
    {
        var result = Assert.IsType<SubscriptionObservation>(ParseHeadless(Headless));
        Assert.Null(result.Plan);
        Assert.Equal(Now, result.ObservedAt);
        Assert.Equal(2, result.Quotas.Length);
        var week = result.Quotas.Single(w => w.Duration == TimeSpan.FromDays(7));
        var five = result.Quotas.Single(w => w.Duration == TimeSpan.FromHours(5));
        Assert.Equal(25.090491771698, week.UsedPercent!.Value, 9);
        Assert.Equal(0, five.UsedPercent);
        Assert.Equal(DateTimeOffset.Parse("2026-12-08T07:48:32Z"), week.ResetsAt);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T18:46:09Z"), five.ResetsAt);
        Assert.All(result.Quotas, w => Assert.Equal("gemini", w.LimitId));
        Assert.Equal(100, ParseHeadless(Headless.Replace("\"remaining_fraction\":1,", "\"remaining_fraction\":0,"))!
            .Quotas.Single(w => w.Duration == TimeSpan.FromHours(5)).UsedPercent);
    }

    [Fact]
    public void HeadlessRejectsNonReadOnlyOrNonUsageResponses()
    {
        foreach (var (from, to) in new[]
        {
            ("\"num_turns\":0", "\"num_turns\":1"),
            ("\"total_tokens\":0", "\"total_tokens\":1"),
            ("\"input_tokens\":0", "\"input_tokens\":1"),
            ("\"name\":\"usage\"", "\"name\":\"model\""),
            ("\"status\":\"SUCCESS\"", "\"status\":\"ERROR\""),
            ("\"conversation_id\":\"\"", "\"conversation_id\":\"unexpected\"")
        })
            Assert.Null(ParseHeadless(Headless.Replace(from, to)));
        Assert.Null(ParseHeadless("{}"));
    }

    [Fact]
    public void HeadlessMissingInvalidExpiredAndDuplicateWindowsAreNotInvented()
    {
        Assert.Single(ParseHeadless(Headless.Replace("2026-12-01T18:46:09Z", "2026-12-01T07:59:00Z"))!.Quotas);
        Assert.Single(ParseHeadless(Headless.Replace("\"remaining_fraction\":1,", "\"remaining_fraction\":1.1,"))!.Quotas);
        Assert.Single(ParseHeadless(Headless.Replace("\"window\":\"5h\"", "\"window\":\"daily\""))!.Quotas);
        Assert.Null(ParseHeadless(Headless.Replace("\"id\":\"3p-weekly\"", "\"id\":\"gemini-weekly\"")));
        Assert.Empty(ParseHeadless(Headless.Replace("gemini-weekly", "other-weekly").Replace("gemini-5h", "other-5h"))!.Quotas);
    }

    [Theory]
    [InlineData("1.1.10", false)]
    [InlineData("1.1.11", true)]
    [InlineData("1.5.20", true)]
    [InlineData("1.5.20-preview", false)]
    [InlineData("unknown", false)]
    public void HeadlessRequiresKnownReadOnlyVersion(string version, bool expected) =>
        Assert.Equal(expected, GeminiHeadlessQuotaSource.SupportsReadOnlyUsage(version));

}
