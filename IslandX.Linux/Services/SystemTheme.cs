using Avalonia;
using Avalonia.Platform;

namespace IslandX.Linux.Services;

/// <summary>
/// Whether Ubuntu's style is light or dark (Settings > Appearance), as the desktop portal reports it
/// through Avalonia. "No preference" counts as light, as Ubuntu shows it.
/// </summary>
static class SystemTheme
{
    public static bool IsLight() =>
        Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant != PlatformThemeVariant.Dark;

    /// <summary>Calls <paramref name="changed"/> on the UI thread when the style changes.</summary>
    public static void Watch(Action changed)
    {
        if (Application.Current?.PlatformSettings is { } p)
        {
            p.ColorValuesChanged += (_, _) => changed();
        }
    }
}
