using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Service;
using AIMonitoring.Subscriptions.Codex;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class CodexAccountUsageTests
{
    [Fact]
    public void DelayedBucketsRemainSeparateAndMissingTodayIsUnknown()
    {
        using var doc = JsonDocument.Parse("""
            {"dailyUsageBuckets":[{"startDate":"2026-11-25","tokens":100},
            {"startDate":"2026-11-28","tokens":200},{"startDate":"2026-11-24","tokens":900},
            {"startDate":"2026-12-02","tokens":800}]}
            """);
        var days = CodexAccountUsageParser.Parse(doc.RootElement);
        var view = AccountTokenUsageView.From(days, new DateOnly(2026, 12, 1))!;
        Assert.Null(view.TodayTokens);
        Assert.Equal(300L, view.RecentSevenTokens);
        Assert.Equal(2, view.ReportedDays);
        Assert.Equal(new DateOnly(2026, 11, 28), view.LastReportedDate);
        var earlier = AccountTokenUsageView.From(days, new DateOnly(2026, 11, 28))!;
        Assert.Equal(200L, earlier.TodayTokens);
    }

    [Theory]
    [InlineData("""{"dailyUsageBuckets":[{"startDate":"2026-12-01","tokens":-1}]}""")]
    [InlineData("""{"dailyUsageBuckets":[{"startDate":"2026-12-01","tokens":1},{"startDate":"2026-12-01","tokens":2}]}""")]
    [InlineData("""{"dailyUsageBuckets":[{"startDate":"bad","tokens":1}]}""")]
    public void MalformedBucketsAreRejected(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Throws<InvalidDataException>(() => CodexAccountUsageParser.Parse(doc.RootElement));
    }

    [Fact]
    public void ExplicitZeroIsDifferentFromMissingAndUsageIsNotPersistedInQuotaHistory()
    {
        using var doc = JsonDocument.Parse("""{"dailyUsageBuckets":[{"startDate":"2026-12-01","tokens":0}]}""");
        var days = CodexAccountUsageParser.Parse(doc.RootElement);
        var view = AccountTokenUsageView.From(days, new DateOnly(2026, 12, 1))!;
        Assert.Equal(0L, view.TodayTokens);
        Assert.Equal(0L, view.RecentSevenTokens);
        Assert.Null(AccountTokenUsageView.From(null, new DateOnly(2026, 12, 1)));
        var q = new SubscriptionObservation(DateTimeOffset.UnixEpoch, null, [], null, null) { AccountTokenDays = days };
        Assert.DoesNotContain("AccountTokenDays", JsonSerializer.Serialize(q));
    }
}
