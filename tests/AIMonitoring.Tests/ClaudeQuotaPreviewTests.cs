using System.Text.Json;
using AIMonitoring.Subscriptions.Claude;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ClaudeQuotaPreviewTests
{
    [Fact]
    public async Task CaptureReaderRecoversAfterInterruptedWriterAndStaleReplacement()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "quota.json");
            var reader = new ClaudeStatuslineQuotaSource(path);
            await File.WriteAllTextAsync(path, "{");
            await Assert.ThrowsAnyAsync<JsonException>(() => reader.CollectAsync(default).AsTask());
            using var doc = JsonDocument.Parse("""{"rate_limits":{"five_hour":{"used_percentage":23}}}""");
            ClaudeStatuslineCapture.Write(path, doc.RootElement, DateTimeOffset.UtcNow.AddMinutes(-11));
            await Assert.ThrowsAsync<ClaudeQuotaStaleException>(() => reader.CollectAsync(default).AsTask());
            ClaudeStatuslineCapture.Write(path, doc.RootElement, DateTimeOffset.UtcNow);
            var observation = Assert.IsType<AIMonitoring.Core.SubscriptionObservation>(await reader.CollectAsync(default));
            Assert.Equal(23d, Assert.Single(observation.Quotas).UsedPercent);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void ParseOnlyDocumentedWindowsAndDoNotInventAccountPlan()
    {
        using var doc = JsonDocument.Parse("""{"session_id":"fixture","rate_limits":{"five_hour":{"used_percentage":23.5,"resets_at":1738425600},"seven_day":{"used_percentage":41.2,"resets_at":1738857600}}}""");
        var at = DateTimeOffset.UnixEpoch;
        var reading = ClaudeStatuslineQuotaParser.Parse(doc.RootElement, at)!;
        Assert.Equal(at, reading.ObservedAt);
        Assert.Null(reading.Plan);
        Assert.Equal(2, reading.Quotas.Length);
        Assert.Equal(23.5, reading.Quotas[0].UsedPercent);
        Assert.Equal(TimeSpan.FromHours(5), reading.Quotas[0].Duration);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1738857600), reading.Quotas[1].ResetsAt);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"rate_limits":null}""")]
    [InlineData("""{"rate_limits":{}}""")]
    public void AbsentRateLimitsRemainUnknown(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        Assert.Null(ClaudeStatuslineQuotaParser.Parse(doc.RootElement, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void MissingFieldsStayUnknownAndInvalidValuesFail()
    {
        using var empty = JsonDocument.Parse("""{"rate_limits":{"seven_day":{}}}""");
        var result = ClaudeStatuslineQuotaParser.Parse(empty.RootElement, DateTimeOffset.UnixEpoch)!;
        Assert.Null(Assert.Single(result.Quotas).UsedPercent);
        using var bad = JsonDocument.Parse("""{"rate_limits":{"five_hour":{"used_percentage":101}}}""");
        Assert.Throws<InvalidDataException>(() => ClaudeStatuslineQuotaParser.Parse(bad.RootElement, DateTimeOffset.UnixEpoch));
    }
}
