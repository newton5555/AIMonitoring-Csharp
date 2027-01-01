using System.Text;
using AIMonitoring.Subscriptions.Qoder;
using AIMonitoring.Core;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class QoderQuotaTests
{
    private static CreditAccountQuota? Parse(string json) => QoderQuotaParser.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public async Task AlreadyCancelledQuerySkipsDiscoveryAndProcessStartup()
    {
        var token = new CancellationToken(true);
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "qodercli.exe");
        var source = new QoderCliQuotaSource(missing, TimeProvider.System);
        var client = new QoderCliQuotaClient(missing);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.CollectAsync(token).AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ReadAsync(token));
    }

    [Fact]
    public void PreservesSeparateBucketsAndExpiry()
    {
        var q = Assert.IsType<CreditAccountQuota>(Parse("""
            {"usage":{"userId":"not exported","userType":"pro","expiresAt":1798761600000,
            "userQuota":{"total":1000,"used":125.75,"remaining":874.25,"percentage":0.12575,"unit":"credits"},
            "addOnQuota":{"total":100,"used":0,"remaining":100,"percentage":0,"unit":"credits"},
            "orgResourcePackage":{"cap":500,"used":50,"remaining":450,"unit":"credits","available":false},
            "isQuotaExceeded":false,"totalUsagePercentage":0.105,"isPlanQuotaProrated":true,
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
            {"userQuota":{"total":100,"used":100,"remaining":0,"percentage":1,"unit":"credits"},
            "addOnQuota":{"total":-1,"remaining":"0","percentage":102,"unit":"credits"},
            "expiresAt":999999999999999999,"totalUsagePercentage":-1,"isQuotaExceeded":true}
            """));
        Assert.Equal(0m,q.Included?.Remaining);
        Assert.True(q.QuotaExceeded);
        Assert.Null(q.AddOn);
        Assert.Null(q.ExpiresAt);
        Assert.Null(q.OverallUsedPercent);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("0.8", "0.8")]
    [InlineData("1", "1")]
    [InlineData("25", "25")]
    [InlineData("100", "100")]
    public void CliPercentagePointsAreNeverTreatedAsFraction(string input, string expected)
    {
        var json = "{\"totalUsagePercentage\":" + input + "}";
        var quota = Assert.IsType<CreditAccountQuota>(QoderQuotaParser.Parse(Encoding.UTF8.GetBytes(json), QoderPercentageFormat.Points));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), quota.OverallUsedPercent);
    }

    [Fact]
    public void SourceSpecificPercentageValidation()
    {
        var data = Encoding.UTF8.GetBytes("""{"userQuota":{"unit":"credits","total":100,"percentage":1},"totalUsagePercentage":25}""");
        var cli = Assert.IsType<CreditAccountQuota>(QoderQuotaParser.Parse(data, QoderPercentageFormat.Points));
        Assert.Equal(1m, cli.Included?.UsedPercent);
        Assert.Equal(25m, cli.OverallUsedPercent);
        var desktop = Assert.IsType<CreditAccountQuota>(QoderQuotaParser.Parse(data, QoderPercentageFormat.Fraction));
        Assert.Equal(100m, desktop.Included?.UsedPercent);
        Assert.Null(desktop.OverallUsedPercent);
        Assert.Null(QoderQuotaParser.Parse(Encoding.UTF8.GetBytes("""{"totalUsagePercentage":101}"""), QoderPercentageFormat.Points));
    }

    [Fact]
    public void ExplicitRegionMismatchCannotBeRelabelled()
    {
        var wrong = Encoding.UTF8.GetBytes("""{"usage":{"region":"cn","totalUsagePercentage":40}}""");
        Assert.Null(QoderQuotaParser.Parse(wrong, QoderPercentageFormat.Points, "global"));
        Assert.Equal(40m, QoderQuotaParser.Parse(wrong, QoderPercentageFormat.Points, "cn")?.OverallUsedPercent);
    }

    [Fact]
    public async Task DomesticDesktopReadsNewDirectoryAndRejectsInternationalSource()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var source = new QoderDesktopQuotaSource(root, edition: "cn");
        await Assert.ThrowsAsync<QoderDesktopQuotaUnavailableException>(async () => await source.CollectAsync());
        try
        {
            Directory.CreateDirectory(root);
            var file = Path.Combine(root, "main.log");
            var at = DateTimeOffset.UtcNow.AddMinutes(-1);
            await File.WriteAllTextAsync(file, DesktopLine(at, DesktopResponse.Replace("global", "cn")));
            var observation = Assert.IsType<SubscriptionObservation>(await source.CollectAsync());
            Assert.Equal("cn", observation.CreditQuota?.Edition);
            Assert.Equal(4m, observation.CreditQuota?.AddOn?.Remaining);
            Assert.Equal("desktop-cn",source.Key.Subject);
            await File.AppendAllTextAsync(file, DesktopLine(at.AddSeconds(1)));
            await Assert.ThrowsAsync<QoderDesktopQuotaUnavailableException>(async () => await source.CollectAsync());
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("global")]
    [InlineData("cn")]
    public async Task RotationPreservesOriginalTimeButNeverOverridesANewerFailure(string edition)
    {
        var root = Directory.CreateTempSubdirectory("qoder-rotation-");
        try
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()-120);
            var response = DesktopResponse.Replace("global", edition);
            var previous = Path.Combine(root.FullName, "main.1.log");
            var current = Path.Combine(root.FullName, "main.log");
            await File.WriteAllTextAsync(previous, DesktopLine(at,response));
            await File.WriteAllTextAsync(current, "new log\n");
            var source = new QoderDesktopQuotaSource(root.FullName, edition: edition);
            var observed = Assert.IsType<SubscriptionObservation>(await source.CollectAsync());
            Assert.Equal(at, observed.ObservedAt);
            Assert.Equal(edition, observed.CreditQuota?.Edition);
            await File.AppendAllTextAsync(current, DesktopLine(at.AddMinutes(1),response.Replace(":200", ":401")));
            await Assert.ThrowsAsync<QoderDesktopQuotaUnavailableException>(async () => await source.CollectAsync());
        }
        finally { root.Delete(true); }
    }

    private const string DesktopPrefix = " [INFO] [main] [Auth] [AccountUsage] \u7528\u91cf\u54cd\u5e94\u6458\u8981 ";
    private const string DesktopResponse = """
        {"operation":"account.getQuotaUsage","status":200,"environment":"prod","region":"global","displayMode":"qoder",
        "hasQoderUsage":true,"hasEnterpriseUsage":false,"qoderUsage":{"usageType":"credits","userType":"invalid",
        "expiresAt":253402214400000,"totalUsagePercentage":0.99,"isQuotaExceeded":false,
        "userQuota":{"total":0,"used":0,"remaining":0,"percentage":0,"unit":"credits"},
        "addOnQuota":{"total":1400,"used":1396,"remaining":4,"percentage":0.99,"unit":"credits"}}}
        """;
    private static string DesktopLine(DateTimeOffset at, string response = DesktopResponse) =>
        "[" + at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture) +
        "]" + DesktopPrefix + response.Replace("\r", "").Replace("\n", "") + "\n";

    [Theory]
    [InlineData("global")]
    [InlineData("cn")]
    public async Task OversizedResponseInvalidatesOldQuotaButDoesNotBlockRecovery(string edition)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(root.FullName, "main.log");
            var at = DateTimeOffset.UtcNow.AddMinutes(-3);
            var valid = DesktopResponse.Replace("global", edition);
            var oversized = valid.Replace("invalid", new string('x', 1024 * 1024));
            var source = new QoderDesktopQuotaSource(root.FullName, edition: edition);
            await File.WriteAllTextAsync(file, DesktopLine(at, valid) + DesktopLine(at.AddMinutes(1), oversized));
            await Assert.ThrowsAsync<QoderDesktopQuotaUnavailableException>(async () => await source.CollectAsync());
            var recovered = DateTimeOffset.FromUnixTimeMilliseconds(at.AddMinutes(2).ToUnixTimeMilliseconds());
            await File.AppendAllTextAsync(file, DesktopLine(recovered, valid));
            Assert.Equal(recovered, (await source.CollectAsync()).ObservedAt);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task DesktopReadsOriginalResponseTimeAndNormalizesRatio()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "session"));
            var at = new DateTimeOffset(2026, 11, 30, 14, 27, 4, TimeSpan.Zero);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "main.log"), DesktopLine(at));
            var source = new QoderDesktopQuotaSource(root);
            var observation = Assert.IsType<SubscriptionObservation>(await source.CollectAsync());
            Assert.Equal(at, observation.ObservedAt);
            Assert.Equal("desktop-global", source.Key.Subject);
            Assert.Empty(observation.Quotas);
            Assert.Equal(99m, observation.CreditQuota?.OverallUsedPercent);
            Assert.Equal(99m, observation.CreditQuota?.AddOn?.UsedPercent);
            Assert.Equal(4m, observation.CreditQuota?.AddOn?.Remaining);
            Assert.Null(observation.CreditQuota?.ExpiresAt);
            Assert.Null(observation.OrdinaryUsageAllowed);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task DesktopRejectsNewerUnusableResponseAndIncompleteTail()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "main.log");
            var at = new DateTimeOffset(2026, 11, 30, 14, 27, 4, TimeSpan.Zero);
            var rejected = DesktopResponse.Replace("\"status\":200", "\"status\":401");
            var complete = DesktopLine(at);
            await File.WriteAllTextAsync(path, complete + DesktopLine(at.AddMinutes(1), rejected).TrimEnd('\n'));
            var source = new QoderDesktopQuotaSource(root);
            var q = Assert.IsType<SubscriptionObservation>(await source.CollectAsync());
            Assert.Equal(at, q.ObservedAt);
            await File.AppendAllTextAsync(path, "\n");
            await Assert.ThrowsAsync<QoderDesktopQuotaUnavailableException>(async () => await source.CollectAsync());
            await File.WriteAllTextAsync(path, complete + DesktopLine(at.AddMinutes(2),
                DesktopResponse.Replace("\"region\":\"global\"", "\"region\":\"cn\"")));
            await Assert.ThrowsAsync<QoderDesktopQuotaUnavailableException>(async () => await source.CollectAsync());
        }
        finally { Directory.Delete(root, true); }
    }
}
