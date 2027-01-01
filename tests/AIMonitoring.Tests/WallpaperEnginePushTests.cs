using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIMonitoring.Core;
using AIMonitoring.Service;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class WallpaperEnginePushTests
{
    [Fact]
    public void OnlyExplicitUnambiguousMonitorIdsAreAccepted()
    {
        var profile = new { general = new { wallpaperconfig = new { selectedwallpapers = new {
            Monitor2 = new { file = "selected" }, Monitor32 = new { file = "other" },
            Monitor01 = new { file = "bad" }, Default = new { file = "all" } } } } };
        var selected = WallpaperEngineTargets.Selected(JsonSerializer.SerializeToElement(new { profile }));
        Assert.Equal("selected", Assert.Single(selected).Value);
        Assert.Equal(2, selected.Single().Key);
        Assert.Empty(WallpaperEngineTargets.Selected(JsonSerializer.SerializeToElement(new { profile, other = profile })));
        Assert.False(WallpaperEngineTargets.Verified(@"\\server\share\index.html"));
        Assert.False(WallpaperEngineTargets.Verified("http://127.0.0.1/wallpaper/index.html"));
    }

    [Fact]
    public void ProjectionOmitsAccountLabelsMetadataAndFailedBalances()
    {
        var at = DateTimeOffset.UtcNow;
        var health = new SourceHealth("fresh", at, null, null, 0);
        var view = new QuotaView("codex", "private-account", true, health, "private-plan",
            [new("private-window", "private-id", "private-slot", 35, 65, at.AddHours(1), 18000)], null,null,null);
        var qoder = view with { Provider = "qoder", SourceId = "current-cli", Windows = [], AccountVerified = false,
            CreditQuota = new("cn", "private-credit-plan", new(100, 10, 90, 10, "credits", true), null, null, 10, null, false, null) };
        var frame = new MonitoringFrame(1, at, [], [view, qoder, view with {Health = health with {State = "failed"}}]);
        var data = WallpaperPushFrame.Project(frame);
        Assert.DoesNotContain("private", data);
        using var json = JsonDocument.Parse(data);
        var quotas = json.RootElement.GetProperty("quotas");
        Assert.Equal(2, quotas.GetArrayLength());
        Assert.Equal(65, quotas[0].GetProperty("windows")[0].GetProperty("remainingPercent").GetInt32());
        Assert.Equal(90, quotas[1].GetProperty("creditQuota").GetProperty("included").GetProperty("remaining").GetInt32());
    }

    [Fact]
    public void RendererMustOwnEphemeralKeyToReadReceiptAndPayload()
    {
        using var page = RSA.Create(2048);
        using var recipient = WallpaperPushReplies.Import(Convert.ToBase64String(page.ExportSubjectPublicKeyInfo()));
        var at = DateTimeOffset.UtcNow;
        var packet = WallpaperPushReplies.Seal(recipient, "usage", at, "receipt");
        Assert.StartsWith("F1.", packet);
        var bytes = Convert.FromBase64String(packet[3..]);
        var key = page.Decrypt(bytes[..256], RSAEncryptionPadding.OaepSHA256);
        using var aes = new AesGcm(key, 16);
        var plain = new byte[bytes.Length-284];
        aes.Decrypt(bytes[256..268], bytes[268..^16], bytes[^16..], plain);
        Assert.Equal($"receipt\n{at.ToUnixTimeMilliseconds()}\nusage", Encoding.UTF8.GetString(plain));
        using var other = RSA.Create(2048);
        Assert.ThrowsAny<CryptographicException>(() => other.Decrypt(bytes[..256], RSAEncryptionPadding.OaepSHA256));
    }

    [Theory]
    [InlineData(true,9,false)]
    [InlineData(true,10,true)]
    [InlineData(false,24,false)]
    [InlineData(false,25,true)]
    public void CoalescesChangesAndSendsHeartbeat(bool changed,int seconds,bool due) =>
        Assert.Equal(due,WallpaperEnginePush.Due(changed,TimeSpan.FromSeconds(seconds)));
}
