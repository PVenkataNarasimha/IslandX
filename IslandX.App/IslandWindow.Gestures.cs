using IslandX.Core;
using IslandX.Services;
using static IslandX.App.NativeMethods;

namespace IslandX.App;

/// <summary>
/// Scrolling over the closed island changes the volume; swiping sideways on it (a touchpad, a tilt wheel or
/// Shift and the wheel) skips to the next or previous song while music is on it.
/// </summary>
public partial class IslandWindow
{
    readonly IslandGestures _gestures = new();

    /// <summary>The output volume when the volume message isn't watching it already.</summary>
    AudioVolume? _wheelVolume;

    /// <param name="sideways">WM_MOUSEHWHEEL: positive is towards the right.</param>
    /// <param name="delta">120 for a wheel notch; a touchpad sends parts of one.</param>
    /// <param name="keys">The MK_ flags: Shift turns the wheel sideways.</param>
    void OnIslandWheel(bool sideways, int delta, int keys)
    {
        double notches = delta / 120.0;
        _hoverTimer.Stop(); // No hover panel while scrolling: it would cover the volume level.
        if (sideways || (keys & MK_SHIFT) != 0)
        {
            // Shift and the wheel down scrolls to the right, as in browsers.
            Swipe(sideways ? notches : -notches);
        }
        else
        {
            ScrollVolume(notches);
        }
    }

    void ScrollVolume(double notchesUp)
    {
        int add = _gestures.Volume(notchesUp);
        var volume = _hudVolume ?? (_wheelVolume ??= new AudioVolume());
        if (add == 0 || !volume.IsAvailable)
        {
            return;
        }
        float level = IslandGestures.Clamp((int)Math.Round(volume.Volume * 100), add) / 100f;
        volume.SetVolume(level);
        if (_hudVolume is null)
        {
            ShowVolume(level, volume.Muted, always: true); // Else its own change event shows it.
        }
    }

    void Swipe(double notchesRight)
    {
        int skip = _gestures.Swipe(notchesRight, Environment.TickCount64);
        if (skip != 0 && MusicShown)
        {
            _ = skip > 0 ? _media.NextAsync() : _media.PreviousAsync();
        }
    }
}
