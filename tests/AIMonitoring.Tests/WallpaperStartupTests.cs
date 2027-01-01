using AIMonitoring.Core;
using AIMonitoring.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using System.Text.Json;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class WallpaperStartupTests : IDisposable
{
    [Fact]
    public async Task VersionMarkerOnlyMatchesCurrentHostAndPreservesLegacyProbe()
    {
        var endpoint = new WallpaperEndpoint(null!, null!, null!, null!, null!, null!, null!);
        var version = typeof(WallpaperEndpoint).Assembly.GetName().Version!.ToString(3);
        async Task<int> Probe(string name, string origin = "null", string query = "")
        {
            var context = new DefaultHttpContext();
            context.Request.Host = new HostString("127.0.0.1", 18765);
            context.Request.Path = "/wallpaper/" + name;
            context.Request.Method = HttpMethods.Get;
            context.Request.Headers.Origin = origin;
            context.Request.Headers["Sec-Fetch-Site"] = "cross-site";
            context.Request.QueryString = new QueryString(query);
            context.Response.Body = new MemoryStream();
            await endpoint.InvokeAsync(context);
            Assert.False(context.Response.Headers.ContainsKey("Access-Control-Allow-Origin"));
            return context.Response.StatusCode;
        }
        Assert.Equal(200, await Probe("presence.svg"));
        var marker = $"presence-{version}.svg";
        Assert.Equal(200, await Probe(marker));
        Assert.Equal(403, await Probe("presence-999.999.999.svg"));
        Assert.Equal(403, await Probe(marker, "https://example.org"));
        Assert.Equal(403, await Probe(marker, query: "?x=1"));
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(),"aimonitoring-startup-"+Guid.NewGuid().ToString("N"));
    [Fact] public void KeyPersistsAndSessionSurvivesRestartAndCanBeRevoked()
    {
        var key=LocalStartup.GetOrCreateKey(_dir);
        Assert.Equal(64,key.Length);
        Assert.Equal(key,LocalStartup.GetOrCreateKey(_dir));
        var sessions=new WallpaperSessionStore(key,_dir);
        var cookie=sessions.Create(null);
        Assert.NotNull(cookie);
        Assert.True(new WallpaperSessionStore(key,_dir).IsValid(cookie));
        Assert.False(new WallpaperSessionStore(new string('B',64),_dir).IsValid(cookie));
        var restarted=new WallpaperSessionStore(key,_dir);
        restarted.Revoke(cookie);
        Assert.False(new WallpaperSessionStore(key,_dir).IsValid(cookie));
        Assert.DoesNotContain(cookie!,File.ReadAllText(Path.Combine(_dir,"wallpaper-sessions.json")));
    }
    [Fact] public void PairingIsOneTimeAndLatestOnly()
    {
        var pairing=new WallpaperPairing();
        var first=pairing.Issue();
        var second=pairing.Issue();
        Assert.False(pairing.Redeem(first));
        Assert.True(pairing.Redeem(second));
        Assert.False(pairing.Redeem(second));
    }
    [Fact]
    public void ManualPairingIsSingleUseAndLocksAfterFiveGuesses()
    {
        var pairing = new WallpaperPairing();
        var launchCode = pairing.Issue();
        var manualCode = pairing.IssueManualCode();
        Assert.Matches("^[0-9]{8}$", manualCode);
        Assert.True(pairing.Redeem(manualCode));
        Assert.False(pairing.Redeem(manualCode));
        Assert.True(pairing.Redeem(launchCode));

        manualCode = pairing.IssueManualCode();
        var wrongCode = manualCode == "00000000" ? "11111111" : "00000000";
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.False(pairing.Redeem(wrongCode));
        Assert.False(pairing.Redeem(manualCode));
    }

    [Fact]
    public void LegacyQoderDiscoveryHonorsExplicitNullAndChinaAmbiguity()
    {
        Directory.CreateDirectory(_dir);
        var home = Path.Combine(_dir, "home");
        var appData = Path.Combine(_dir, "appdata");
        var qoder = Path.Combine(home, ".qoder");
        Directory.CreateDirectory(Path.Combine(qoder, "projects"));
        var config = Path.Combine(_dir, "monitoring.json");
        var legacy = new { agents = new { databasePath = Path.Combine(_dir, "usage.db"), claudeHome = home } };
        File.WriteAllText(config, JsonSerializer.Serialize(legacy));
        var options = AIMonitoring.Sdk.LocalMonitoringOptions.Load(config, out var specified);
        Assert.False(specified);
        Assert.Equal(qoder, LocalStartup.DiscoverLegacyQoder(options, specified, home, appData).Agents.QoderHome);
        Assert.Null(options.Agents.QoderHome);
        Directory.CreateDirectory(Path.Combine(home, ".qoder-cn"));
        Assert.Null(LocalStartup.DiscoverLegacyQoder(options, specified, home, appData).Agents.QoderHome);
        Directory.Delete(Path.Combine(home, ".qoder-cn"));
        Directory.CreateDirectory(Path.Combine(appData, "QoderCN"));
        Assert.Null(LocalStartup.DiscoverLegacyQoder(options, specified, home, appData).Agents.QoderHome);
        Directory.Delete(Path.Combine(appData, "QoderCN"));
        File.WriteAllText(config, JsonSerializer.Serialize(new
        {
            Agents = new { databasePath = Path.Combine(_dir, "usage.db"), claudeHome = home, QODERHOME = (string?)null }
        }));
        options = AIMonitoring.Sdk.LocalMonitoringOptions.Load(config, out specified);
        Assert.True(specified);
        Assert.Null(LocalStartup.DiscoverLegacyQoder(options, specified, home, appData).Agents.QoderHome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostStartupUsesOnlyPassiveAntigravitySources(bool discover)
    {
        Directory.CreateDirectory(_dir);
        var config = Path.Combine(_dir, "monitoring.json");
        var statusline = Path.Combine(_dir, "quota-capture.json");
        var cache = Path.Combine(_dir, "island.json");
        var executable = Path.Combine(_dir, "agy.exe");
        await File.WriteAllTextAsync(executable, "");
        await File.WriteAllTextAsync(config, JsonSerializer.Serialize(new
        {
            agents = new { databasePath = Path.Combine(_dir, "usage.db"), antigravityRoots = new[] { _dir } },
            antigravityAutoDiscover = true,
            antigravityCurrentExecutable = executable,
            antigravityStatuslinePath = statusline,
            antigravityIslandCachePath = cache
        }));

        var options = await LocalStartup.PrepareAsync(config, discover);

        Assert.False(options.AntigravityAutoDiscover);
        Assert.Null(options.AntigravityCurrentExecutable);
        Assert.Equal(statusline, options.AntigravityStatuslinePath);
        Assert.Equal(cache, options.AntigravityIslandCachePath);
        Assert.True(options.Agents.IsEnabled("antigravity"));
    }

    [Fact]
    public async Task ManualAntigravityRefreshOnlyQueriesFromSameOriginWhenOnline()
    {
        const string origin = "http://127.0.0.1:18765";
        var key = new string('A', 64);
        var sessions = new WallpaperSessionStore(key, null);
        var session = sessions.Create(null);
        var query = new QuotaRefreshSource();
        var online = false;
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var refresh = new AntigravityQuotaRefresh(query, clock, _ => Task.FromResult(online));
        var endpoint = new WallpaperEndpoint(new LocalApiAccess(key, null), null!, new WallpaperPairing(),
            sessions, new WallpaperRuntimeUiState(), refresh, null!);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        DefaultHttpContext Request(string requestOrigin)
        {
            var context = new DefaultHttpContext();
            context.Request.Host = new HostString("127.0.0.1", 18765);
            context.Request.Path = "/wallpaper/antigravity-quota/refresh";
            context.Request.Method = HttpMethods.Post;
            context.Request.Headers.Origin = requestOrigin;
            context.Request.Headers.Cookie = "StellarSession=" + session;
            context.Request.Headers["X-Stellar-Client"] = "1";
            context.Response.Body = new MemoryStream();
            return context;
        }

        var rejected = Request("https://example.test");
        await endpoint.InvokeAsync(rejected);
        Assert.Equal(403, rejected.Response.StatusCode);
        Assert.Equal(0, query.Calls);

        var offline = Request(origin);
        await endpoint.InvokeAsync(offline);
        Assert.Equal(202, offline.Response.StatusCode);
        offline.Response.Body.Position = 0;
        var queued = await JsonSerializer.DeserializeAsync<AntigravityQuotaAttempt>(offline.Response.Body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("pending", queued?.Status);
        await WaitForResult();
        Assert.Equal("preflight-unconfirmed", refresh.Attempt?.Status);
        Assert.Equal(0, query.Calls);

        online = true;
        clock.Advance(TimeSpan.FromSeconds(30));
        var accepted = Request(origin);
        await endpoint.InvokeAsync(accepted);
        Assert.Equal(202, accepted.Response.StatusCode);
        await WaitForResult();
        Assert.Equal(1, query.Calls);
        Assert.Equal("updated", refresh.Attempt?.Status);
        Assert.Equal(2, Assert.IsType<SubscriptionObservation>(refresh.Latest?.LastSuccess).Quotas.Length);
        Assert.Equal(refresh.Attempt, refresh.BeginRefresh());
        Assert.Equal(1, query.Calls);

        async Task WaitForResult()
        {
            while (refresh.Attempt?.Status == "pending") await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class QuotaRefreshSource : IMonitoringSource
    {
        public SourceKey Key => new(MonitoringDomain.Subscription, "antigravity", "headless");
        public TimeSpan Interval => TimeSpan.FromMinutes(3);
        public int Calls { get; private set; }

        public ValueTask<Observation> CollectAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult<Observation>(new SubscriptionObservation(DateTimeOffset.UtcNow, null,
                [new("Gemini weekly", 25, null), new("Gemini 5h", 50, null)], null, null));
        }
    }

    public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
}
