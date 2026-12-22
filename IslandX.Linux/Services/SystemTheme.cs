using Avalonia;
using Avalonia.Platform;

namespace IslandX.Linux.Services;

/// <summary>
/// Whether the system's style is light or dark, as Avalonia reports it (on Ubuntu from the desktop portal).
/// "No preference" counts as light, as Ubuntu shows it.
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
