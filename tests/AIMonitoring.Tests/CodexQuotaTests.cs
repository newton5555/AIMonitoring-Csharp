using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Subscriptions.Codex;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class CodexQuotaTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static CodexQuotaReading Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return CodexQuotaParser.Parse(doc.RootElement, Now);
    }

    [Fact]
    public void PrimaryOnlyWeeklyIsNotFiveHourAndMissingValuesAreUnknown()
    {
        var reading = Parse("""
            {"accountId":"fixture","rateLimits":{"planType":"pro","primary":{"usedPercent":30,
                "windowDurationMins":10080,"resetsAt":604800},"secondary":null}}
            """);
        var window = Assert.Single(reading.Observation.Quotas);
        Assert.Equal(TimeSpan.FromDays(7), window.Duration);
        Assert.Equal(30d, window.UsedPercent);
        Assert.Equal(Now.AddDays(7), window.ResetsAt);
        Assert.Null(reading.Observation.Credits);
        Assert.Null(reading.Observation.OrdinaryUsageAllowed);
        Assert.NotNull(reading.AccountKey);
        Assert.DoesNotContain("fixture", reading.AccountKey, StringComparison.Ordinal);
    }

    [Fact]
    public void MultiBucketDoesNotDuplicateHistoricalWindowAndKeepsCreditUnits()
    {
        var reading = Parse("""
            {"accountId":"fixture","ordinaryUsageAllowed":false,"rateLimitResetCredits":{"availableCount":2},
              "rateLimits":{"limitId":"codex","primary":{"usedPercent":20}},
              "rateLimitsByLimitId":{
                "codex":{"planType":"plus","primary":{"usedPercent":20,"windowDurationMins":300},
                  "secondary":{"usedPercent":80,"windowDurationMins":10080},
                  "credits":{"balance":"12.5","hasCredits":true,"unlimited":false}},
                "other":{"primary":{"usedPercent":null,"windowDurationMins":60}}
              }}
            """);
        var observation = reading.Observation;
        Assert.Equal(3, observation.Quotas.Length);
        Assert.Equal("plus", observation.Plan);
        Assert.Equal(12.5m, observation.Credits!.Balance);
        Assert.Null(observation.Balance);
        Assert.Null(observation.Currency);
        Assert.False(observation.OrdinaryUsageAllowed);
        Assert.Equal(2L, observation.AvailableResetCredits);
        Assert.Null(observation.Quotas.Single(q => q.LimitId == "other").UsedPercent);
    }

    [Theory]
    [InlineData("""{"rateLimits":{"primary":{"usedPercent":101}}}""")]
    [InlineData("""{"rateLimits":{"primary":{"resetsAt":999999999999}}}""")]
    [InlineData("""{"rateLimits":{"primary":{"windowDurationMins":-1}}}""")]
    [InlineData("""{}""")]
    public void MalformedPayloadIsNotPublished(string json) =>
        Assert.Throws<InvalidDataException>(() => Parse(json));

    [Fact]
    public async Task SourceRejectsMissingAndChangedAccountIdentity()
    {
        var a = Parse("""{"accountId":"a","rateLimits":{"primary":{"usedPercent":20}}}""");
        var b = Parse("""{"accountId":"b","rateLimits":{"primary":{"usedPercent":30}}}""");
        var unbound = Parse("""{"rateLimits":{"primary":{"usedPercent":40}}}""");
        var client = new FakeClient(a);
        var source = new CodexQuotaSource(a.AccountKey!, client);
        Assert.Equal(MonitoringDomain.Subscription, source.Key.Domain);
        Assert.Same(a.Observation, await source.CollectAsync(default));
        client.Reading = b;
        await Assert.ThrowsAsync<CodexAccountIdentityException>(async () => { await source.CollectAsync(default); });
        client.Reading = unbound;
        await Assert.ThrowsAsync<CodexAccountIdentityException>(async () => { await source.CollectAsync(default); });
    }

    private sealed class FakeClient(CodexQuotaReading reading) : ICodexQuotaClient
    {
        public CodexQuotaReading Reading { get; set; } = reading;
        public ValueTask<CodexQuotaReading> ReadAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Reading);
    }
}
