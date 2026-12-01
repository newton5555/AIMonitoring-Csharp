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
    public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
}
