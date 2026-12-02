using AIMonitoring.Service;
using System.Text.Json;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class WallpaperStartupTests : IDisposable
{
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

    public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
}
