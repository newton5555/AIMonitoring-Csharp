namespace AIMonitoring.Service;

/// <summary>Ephemeral UI state shared by connected wallpapers. Never persisted.</summary>
public sealed class WallpaperRuntimeUiState
{
    private int _visible;
    public bool SettingsPanelVisible => Volatile.Read(ref _visible) != 0;

    public void HideSettingsPanel() => Interlocked.Exchange(ref _visible, 0);

    public bool ToggleSettingsPanel()
    {
        while (true)
        {
            var old = Volatile.Read(ref _visible);
            var next = old == 0 ? 1 : 0;
            if (Interlocked.CompareExchange(ref _visible, next, old) == old) return next != 0;
        }
    }
}
