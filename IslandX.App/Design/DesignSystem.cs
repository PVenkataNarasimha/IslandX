using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using IslandX.Core;

namespace IslandX.App;

/// <summary>Run-time parts of the design system (Design/Design.xaml): the theme's accent and palette, and the window backdrop.</summary>
public static class DesignSystem
{
    static ResourceDictionary? _light;

    /// <summary>The light palette (Design/Light.xaml), loaded once.</summary>
    static ResourceDictionary Light => _light ??= new ResourceDictionary { Source = new Uri("pack://application:,,,/IslandX;component/Design/Light.xaml") };

    /// <summary>
    /// Colors from the island theme: its accent, and the light palette for light themes
    /// (laid over the dark one in Design.xaml; removing the keys brings the dark one back).
    /// </summary>
    public static void ApplyTheme(ResourceDictionary resources, IslandTheme theme)
    {
        ApplyAccent(resources, theme.AccentColor);
        bool light = theme.IsLight();
        foreach (object key in Light.Keys)
        {
            if (light)
            {
                resources[key] = Light[key];
            }
            else
            {
                resources.Remove(key);
            }
        }
    }

    /// <summary>Outlines on cards and buttons, or none (the minimal default). Keyboard focus is always outlined.</summary>
    public static void ApplyOutlines(ResourceDictionary resources, bool on) =>
        resources["Ix.Outline"] = new Thickness(on ? 1 : 0);

    /// <summary>Sets the accent brushes (switches, primary buttons, selection) from the island theme's accent.</summary>
    public static void ApplyAccent(ResourceDictionary resources, string accentHex)
    {
        Color accent;
        try
        {
            accent = (Color)ColorConverter.ConvertFromString(accentHex);
        }
        catch (FormatException)
        {
            accent = Color.FromRgb(0x7C, 0x83, 0xFF);
        }
        accent.A = 255; // A translucent accent would make switches unreadable.
        // Dark text on light accents (white, mint), white on dark ones.
        double luminance = (0.2126 * accent.R + 0.7152 * accent.G + 0.0722 * accent.B) / 255;
        resources["Ix.Accent"] = Frozen(accent);
        resources["Ix.OnAccent"] = Frozen(luminance > 0.55 ? Color.FromRgb(0x0B, 0x0B, 0x0F) : Colors.White);
        resources["Ix.AccentSoft"] = Frozen(Color.FromArgb(0x33, accent.R, accent.G, accent.B));
        // WPF's Fluent controls (sliders, combo boxes, text boxes) use these keys for their accent.
        foreach (string key in new[] { "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush", "AccentTextFillColorPrimaryBrush", "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed", "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed" })
        {
            resources[key] = Frozen(accent);
        }
    }

    static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>A dark or light title bar (and Mica tone). Does nothing before the window has a handle.</summary>
    public static void ApplyTitleBar(Window window, bool light)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        int dark = light ? 0 : 1;
        if (hwnd != IntPtr.Zero)
        {
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        }
    }

    /// <summary>
    /// On Windows 11 22H2 or later, the Mica backdrop (the desktop color, softly blurred,
    /// behind the window). Elsewhere the window keeps its solid background. Call from SourceInitialized.
    /// </summary>
    public static void ApplyBackdrop(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (Environment.OSVersion.Version.Build < 22621)
        {
            return; // DWMWA_SYSTEMBACKDROP_TYPE needs 22H2.
        }
        int mica = DWMSBT_MAINWINDOW;
        if (DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref mica, sizeof(int)) != 0)
        {
            return;
        }
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
        {
            target.BackgroundColor = Colors.Transparent;
        }
        // A faint tint over Mica keeps text contrast on bright wallpapers; light or dark with the theme.
        window.SetResourceReference(Control.BackgroundProperty, "Ix.Backdrop");
    }

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_SYSTEMBACKDROP_TYPE = 38, DWMSBT_MAINWINDOW = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);
}
