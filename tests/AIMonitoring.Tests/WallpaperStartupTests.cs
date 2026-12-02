using AIMonitoring.Service;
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

    public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
}
