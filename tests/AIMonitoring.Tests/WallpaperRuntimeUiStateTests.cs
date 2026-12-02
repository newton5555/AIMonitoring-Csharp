using AIMonitoring.Service;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class WallpaperRuntimeUiStateTests
{
    [Fact]
    public void VisibilityStartsHiddenAndDoesNotPersist()
    {
        var ui = new WallpaperRuntimeUiState();
        Assert.False(ui.SettingsPanelVisible);
        Assert.True(ui.ToggleSettingsPanel());
        Assert.True(ui.SettingsPanelVisible);
        Assert.False(new WallpaperRuntimeUiState().SettingsPanelVisible);
        Assert.False(ui.ToggleSettingsPanel());
        Assert.False(ui.SettingsPanelVisible);
    }

    [Fact]
    public void ConcurrentTogglesAreAtomic()
    {
        var ui = new WallpaperRuntimeUiState();
        var results = new bool[1000];
        Parallel.For(0, results.Length, i => results[i] = ui.ToggleSettingsPanel());
        Assert.Equal(500, results.Count(v => v));
        Assert.False(ui.SettingsPanelVisible);
    }
}