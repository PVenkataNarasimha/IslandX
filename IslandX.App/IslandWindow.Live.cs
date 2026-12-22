using System.Windows.Threading;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Live activities that need no page: the volume level when it changes, a "Copied" tick,
/// the greeting and your own message. All event driven; nothing runs while idle.
/// </summary>
public partial class IslandWindow
{
    AudioVolume? _hudVolume;
    bool _deviceWatch;
    readonly DispatcherTimer _greetingDelay = new() { Interval = TimeSpan.FromSeconds(1.5) };
    bool _greetedAtStart;

    /// <summary>From <see cref="Apply"/>: opens or closes what the chosen activities need.</summary>
    void ApplyLive()
    {
        OnMediaChanged(); // "Show browser media" may have changed.
        if (_s.VolumeActivity && _hudVolume is null)
        {
            OpenHudVolume();
            if (!_deviceWatch)
            {
                try
                {
                    // Headphones plugged in: follow the new default device.
                    Windows.Media.Devices.MediaDevice.DefaultAudioRenderDeviceChanged += OnDefaultDeviceChanged;
                    _deviceWatch = true;
                }
                catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
                {
                    LogMessage?.Invoke("Volume: can't follow device changes: " + e.Message);
                }
            }
        }
        else if (!_s.VolumeActivity && _hudVolume is not null)
        {
            CloseHudVolume();
        }
        UpdateClipboardListener();
        if (!_greetedAtStart)
        {
            _greetedAtStart = true;
            _greetingDelay.Tick += (_, _) =>
            {
                _greetingDelay.Stop();
                ShowGreeting();
                ShowBriefingIfDue(); // IslandX started in the morning (the PC was switched on).
            };
            _greetingDelay.Start(); // After the island has faded in.
        }
    }

    void OpenHudVolume()
    {
        _hudVolume = new AudioVolume();
        _hudVolume.Changed += (v, muted) => Dispatcher.BeginInvoke(() => ShowVolume(v, muted));
    }

    void CloseHudVolume()
    {
        _hudVolume?.Dispose();
        _hudVolume = null;
    }

    void OnDefaultDeviceChanged(object? sender, object e) => Dispatcher.BeginInvoke(() =>
    {
        if (_hudVolume is not null)
        {
            CloseHudVolume();
            OpenHudVolume();
        }
    });

    void ShowVolume(float volume, bool muted, bool always = false)
    {
        if (!(_s.VolumeActivity || always) || _isExpanded)
        {
            return; // The open island has its own slider.
        }
        int percent = (int)Math.Round(volume * 100);
        string glyph = muted || percent == 0 ? "" : percent < 34 ? "" : percent < 67 ? "" : "";
        PushActivity(new IslandActivity
        {
            Kind = "volume",
            Priority = 2,
            Title = muted ? "Muted" : "Volume",
            Value = $"{percent}%",
            Glyph = glyph,
            Level = muted ? 0 : volume,
            Duration = TimeSpan.FromSeconds(1.6),
            DismissOnOpen = true,
        });
    }

    void ShowCopied()
    {
        if (!_s.CopiedActivity || _isExpanded || ClipboardWatcher.Kind() is not { } kind)
        {
            return;
        }
        PushActivity(new IslandActivity
        {
            Kind = "copied",
            Priority = 1,
            Title = "Copied",
            Value = kind,
            Glyph = "",
            Duration = TimeSpan.FromSeconds(1.6),
            DismissOnOpen = true,
        });
    }

    void ShowGreeting()
    {
        if (!_s.GreetingEnabled)
        {
            return;
        }
        PushActivity(new IslandActivity
        {
            Kind = "greeting",
            Priority = 1,
            Title = IslandText.Greeting(DateTime.Now.Hour, _s.GreetingName),
            Centered = true,
            Mark = true,
            Animation = MessageAnimation.Slide,
            Duration = TimeSpan.FromSeconds(4),
            DismissOnOpen = true,
        });
    }

    /// <summary>Shows "Your message" now (Settings' Flash button, the tray). False when there is no text.</summary>
    public bool FlashMessage()
    {
        string text = IslandText.OneLine(_s.MessageText, IslandText.MessageMaxLength);
        if (text.Length == 0)
        {
            return false;
        }
        PushActivity(new IslandActivity
        {
            Kind = "message",
            Priority = 3,
            Title = text,
            Centered = true,
            TitleColors = _s.MessageFinish == MessageFinish.Gradient
                ? [_s.MessageColor, IslandText.PartnerColor(_s.MessageColor)]
                : [_s.MessageColor],
            Animation = _s.MessageAnimation,
            Duration = _s.MessageUntilTaken ? TimeSpan.FromHours(1) : TimeSpan.FromSeconds(_s.MessageSeconds),
            DismissOnOpen = true,
        });
        return true;
    }

    void StopLive()
    {
        _greetingDelay.Stop();
        CloseHudVolume();
        if (_deviceWatch)
        {
            Windows.Media.Devices.MediaDevice.DefaultAudioRenderDeviceChanged -= OnDefaultDeviceChanged;
            _deviceWatch = false;
        }
    }
}
