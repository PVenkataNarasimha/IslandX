using Avalonia;
using Avalonia.Animation;
using Avalonia.Input;
using Avalonia.Threading;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>
/// Auto-hide: the closed island fades after a while without anything on it, and comes back for the mouse or a message.
/// </summary>
partial class IslandWindow
{
    DispatcherTimer? _idle;

    /// <summary>Called whenever the face or the mouse changes: shows the island, and fades it later when it rests.</summary>
    void UpdatePresence()
    {
        _idle ??= Once(() =>
        {
            if (Resting)
            {
                _pill.Opacity = _s.AutoHideOpacity / 100.0;
            }
        });
        _pill.Transitions ??= [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(400) }];
        _pill.Opacity = 1;
        _idle.Stop();
        if (_s.AutoHide && Resting)
        {
            Start(_idle, _s.AutoHideDelaySeconds * 1000);
        }
    }

    /// <summary>Nothing to see: closed, no message, nobody pointing at it.</summary>
    bool Resting => _face == Face.Compact && !_mouseOver && !Dragging && !_calls.Any;
}
