using IslandX.Core;
using IslandX.Services;
using static IslandX.App.NativeMethods;

namespace IslandX.App;

/// <summary>
/// Keyboard shortcuts for the actions in <see cref="Shortcuts.All"/>: each one the user gave keys
/// to is a Windows hotkey (RegisterHotKey), so nothing listens to the keyboard and an unused one costs nothing.
/// </summary>
public partial class IslandWindow
{
    /// <summary>Hotkey ids for the actions: this plus the action's place in <see cref="Shortcuts.All"/>.</summary>
    const int HotkeyActionBase = 100;

    /// <summary>What is registered now, by hotkey id, so only changes re-register (and re-report a conflict).</summary>
    readonly Dictionary<int, string> _registeredActions = [];

    /// <summary>
    /// The keys each action should have: keys already taken by the three main shortcuts, or by an action
    /// earlier in the list, are left out (Windows would refuse them anyway, and Settings names the clash).
    /// </summary>
    Dictionary<int, string> WantedActionShortcuts()
    {
        var taken = new HashSet<string>(new[] { _s.ToggleHotkey, _s.VisibilityHotkey, _s.CaptureHotkey }.Where(k => k.Length > 0));
        var wanted = new Dictionary<int, string>();
        for (int i = 0; i < Shortcuts.All.Count; i++)
        {
            string text = _s.Shortcuts.GetValueOrDefault(Shortcuts.All[i].Id, "");
            wanted[HotkeyActionBase + i] = text.Length > 0 && taken.Add(text) ? text : "";
        }
        return wanted;
    }

    /// <summary>Before the main shortcuts register: frees keys an action gives up, so a main shortcut can take them.</summary>
    void ReleaseChangedActionShortcuts(Dictionary<int, string> wanted)
    {
        foreach (var (id, text) in wanted)
        {
            if (_registeredActions.GetValueOrDefault(id, "") is { Length: > 0 } held && held != text)
            {
                UnregisterHotKey(_hwnd, id);
                _registeredActions[id] = "";
            }
        }
    }

    /// <summary>After the main shortcuts: only changes register, so a slider drag doesn't re-report a conflict.</summary>
    void RegisterChangedActionShortcuts(Dictionary<int, string> wanted)
    {
        foreach (var (id, text) in wanted)
        {
            if (_registeredActions.GetValueOrDefault(id, "") != text)
            {
                _registeredActions[id] = text;
                RegisterHotkey(id, text); // "" only unregisters.
            }
        }
    }

    void UnregisterActionShortcuts()
    {
        foreach (int id in _registeredActions.Keys)
        {
            UnregisterHotKey(_hwnd, id);
        }
        _registeredActions.Clear();
    }

    void RunShortcut(int hotkeyId)
    {
        int index = hotkeyId - HotkeyActionBase;
        if (index < 0 || index >= Shortcuts.All.Count)
        {
            return;
        }
        RunShortcut(Shortcuts.All[index].Id);
    }

    void RunShortcut(string id)
    {
        if (id.StartsWith(Shortcuts.PagePrefix, StringComparison.Ordinal)
            && Enum.TryParse<DashPage>(id[Shortcuts.PagePrefix.Length..], ignoreCase: true, out var page))
        {
            TogglePage(page);
            return;
        }
        switch (id)
        {
            case "media.playpause": _ = _media.TogglePlayPauseAsync(); break;
            case "media.next": _ = _media.NextAsync(); break;
            case "media.previous": _ = _media.PreviousAsync(); break;
            case "focus.toggle": ToggleFocus(); break;
            case "water.add": AddWaterByShortcut(); break;
            case "mic.mute": ToggleMicMute(); break;
            case "message.flash": FlashMessage(); break;
            case "phone.pair": StartPairing(); break;
        }
    }

    /// <summary>Opens the dashboard on the page; pressed again while it shows that page, closes it.</summary>
    void TogglePage(DashPage page)
    {
        if (!IsVisible || !_s.DashboardEnabled || page == DashPage.Controls && !_s.ControlsEnabled)
        {
            return;
        }
        var d = View.Dashboard;
        if (_isExpanded && _pinned && _dashboard && d.Page == page)
        {
            Collapse(restoreFocus: true);
            return;
        }
        if (!_isExpanded || !_pinned || !_dashboard)
        {
            Expand(pinned: true, dashboard: true);
        }
        d.ShowPage(page);
    }

    void AddWaterByShortcut()
    {
        AddWater(1);
        int glasses = _water.Today(DateOnly.FromDateTime(DateTime.Now));
        PushActivity(new IslandActivity
        {
            Kind = "water", // Pressed again: the count updates in place.
            Priority = 2,
            Title = "Water",
            Value = $"{glasses} of {_s.WaterGoal} glasses",
            Glyph = "",
            Tone = glasses >= _s.WaterGoal ? ActivityTone.Good : ActivityTone.Normal,
            Duration = TimeSpan.FromSeconds(2),
            DismissOnOpen = true,
        });
    }

    void ToggleMicMute()
    {
        // The Controls page keeps one open while it shows; otherwise one just for this.
        using var own = _mic is null ? new AudioVolume(microphone: true) : null;
        var mic = _mic ?? own!;
        if (!mic.IsAvailable)
        {
            return;
        }
        mic.SetMuted(!mic.Muted);
        bool muted = mic.Muted; // Read back from Windows.
        if (_mic is not null)
        {
            View.Dashboard.SetMic(true, mic.Volume, muted);
        }
        PushActivity(new IslandActivity
        {
            Kind = "micmute",
            Priority = 2,
            Title = muted ? "Microphone muted" : "Microphone on",
            Glyph = muted ? "" : "",
            Tone = muted ? ActivityTone.Caution : ActivityTone.Normal,
            Duration = TimeSpan.FromSeconds(2),
            DismissOnOpen = true,
        });
    }
}
