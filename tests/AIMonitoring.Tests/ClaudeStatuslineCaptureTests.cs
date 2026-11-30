using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Subscriptions.Claude;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class ClaudeStatuslineCaptureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aimonitoring-statusline-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch.AddDays(1);
    private string Capture => Path.Combine(_dir, "quota.json");

    [Fact]
    public async Task CapturesOnlyQuotaAndPreservesOriginalCaptureTimestamp()
    {
        using var payload = JsonDocument.Parse("""
            {"session_id":"private-fixture","workspace":{"current_dir":"private-path"},
             "rate_limits":{"five_hour":{"used_percentage":30,"resets_at":100000}}}
            """);
        ClaudeStatuslineCapture.Write(Capture, payload.RootElement, At);
        var text = File.ReadAllText(Capture);
        Assert.DoesNotContain("private-fixture", text);
        Assert.DoesNotContain("private-path", text);
        var clock = new FakeTimeProvider(At.AddMinutes(1));
        var source = new ClaudeStatuslineQuotaSource(Capture, clock: clock, maxAge: TimeSpan.FromMinutes(2));
        Assert.Equal(MonitoringDomain.Subscription, source.Key.Domain);
        Assert.False((IMonitoringSource)source is ISubscriptionSource);
        var sample = Assert.IsType<SubscriptionObservation>(await source.CollectAsync(default));
        Assert.Equal(At, sample.ObservedAt);
        Assert.Equal(30d, Assert.Single(sample.Quotas).UsedPercent);
        clock.Advance(TimeSpan.FromMinutes(2));
        await Assert.ThrowsAsync<ClaudeQuotaStaleException>(async () => { await source.CollectAsync(default); });
    }

    [Fact]
    public void MissingQuotaInvalidatesPreviousCaptureAndCorruptInputIsRejected()
    {
        using var first = JsonDocument.Parse("""{"rate_limits":{"seven_day":{"used_percentage":80}}}""");
        ClaudeStatuslineCapture.Write(Capture, first.RootElement, At);
        Assert.Equal(80d, Assert.Single(ClaudeStatuslineCapture.Read(Capture, At, TimeSpan.FromMinutes(1)).Quotas).UsedPercent);
        using var absent = JsonDocument.Parse("{}");
        ClaudeStatuslineCapture.Write(Capture, absent.RootElement, At.AddSeconds(1));
        Assert.Throws<ClaudeQuotaUnavailableException>(() => ClaudeStatuslineCapture.Read(Capture, At.AddSeconds(1), TimeSpan.FromMinutes(1)));
        using var invalid = JsonDocument.Parse("""{"rate_limits":{"five_hour":{"used_percentage":-1}}}""");
        Assert.Throws<InvalidDataException>(() => ClaudeStatuslineCapture.Write(Capture, invalid.RootElement, At));
        Assert.Single(Directory.EnumerateFiles(_dir));
    }

    [Fact]
    public void FutureAndOversizeCapturesFailClosed()
    {
        using var payload = JsonDocument.Parse("""{"rate_limits":{"five_hour":{"used_percentage":10}}}""");
        ClaudeStatuslineCapture.Write(Capture, payload.RootElement, At);
        Assert.Throws<ClaudeQuotaStaleException>(() => ClaudeStatuslineCapture.Read(Capture, At.AddSeconds(-1), TimeSpan.FromMinutes(1)));
        File.WriteAllText(Capture, new string('x', 65537));
        Assert.Throws<InvalidDataException>(() => ClaudeStatuslineCapture.Read(Capture, At, TimeSpan.FromMinutes(1)));
    }

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
}
