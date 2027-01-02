using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using IslandX.Core;
using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>An ordinary window with IslandX's options. Every change applies and is saved at once.</summary>
sealed class SettingsWindow : Window
{
    /// <summary>Options the island changes itself too, and where they are kept.</summary>
    readonly List<(CheckBox Box, Func<IslandSettings, bool> Value)> _shared = [];
    static readonly (string, string)[] Themes = [.. ThemePresets.All().Select(t => (t.Name, t.Name))];
    ComboBox _theme = null!, _lightTheme = null!, _darkTheme = null!;
    readonly StackPanel _ignored = new() { Spacing = 6 };
    readonly StackPanel _shortcuts = new() { Spacing = 8 };
    readonly StackPanel _phones = new() { Spacing = 6 };
    readonly TextBlock _phoneAddress = Hint("");
    readonly Action<string> _forgetPhone;
    readonly UpdateWatcher _updates;
    readonly TextBlock _updateStatus = new() { TextWrapping = TextWrapping.WrapWithOverflow };
    readonly StackPanel _updateButtons = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    bool _takingOver;
    IslandSettings _s;
    readonly Action<IslandSettings> _changed;

    /// <param name="flash">Shows the user's message on the island now.</param>
    /// <param name="setUpScreenTime">Turns on IslandX's GNOME extension, which tells the app in front.</param>
    /// <param name="clearScreenTime">Forgets today's and the week's screen time.</param>
    /// <param name="pairPhone">Lets a phone pair for a few minutes.</param>
    /// <param name="forgetPhone">Forgets a paired phone, by its id.</param>
    public SettingsWindow(IslandSettings current, Action<IslandSettings> changed, UpdateWatcher updates, Action flash, Action setUpScreenTime, Action clearScreenTime,
        Action pairPhone, Action<string> forgetPhone, Action sendFiles)
    {
        _forgetPhone = forgetPhone;
        _s = IslandJson.Clone(current);
        _changed = changed;
        _updates = updates;
        updates.Checked += ShowUpdate;
        Closed += (_, _) => updates.Checked -= ShowUpdate;
        ShowUpdate();
        Title = "IslandX Settings";
        Width = 520;
        Height = 640;
        MinWidth = 420;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.W && e.KeyModifiers == Application.Current?.PlatformSettings?.HotkeyConfiguration.CommandModifiers)
            {
                Close(); // Ctrl+W, and Cmd+W on a Mac, as in the system's own windows.
            }
        };
        ApplyVariant();

        var note = new TextBlock { TextWrapping = TextWrapping.WrapWithOverflow, IsVisible = false, Foreground = Brushes.IndianRed };
        var startup = new CheckBox { Content = "Start IslandX when I log in", IsChecked = Autostart.IsEnabled };
        startup.IsCheckedChanged += (_, _) =>
        {
            string? error = Autostart.SetEnabled(startup.IsChecked == true);
            note.IsVisible = error is not null;
            note.Text = $"That didn't work: {error}";
        };

        ShowIgnored();
        ShowShortcuts();

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 12,
                Children =
                {
                    Heading("General"),
                    startup, note,
                    Button("Show the welcome tour", () => _ = WelcomeWindow.OpenAsync(_s, this)),
                    Row("Your name", Text(_s.GreetingName, "For the greeting", v => _s.GreetingName = v)),
                    Row("Clock", Choice([(ClockFormat.Windows, $"As {Os.Name} shows it"), (ClockFormat.TwelveHour, "12-hour (3:05 PM)"), (ClockFormat.TwentyFourHour, "24-hour (15:05)")],
                        _s.ClockFormat, v => _s.ClockFormat = v)),

                    Heading("Appearance"),
                    Row("Theme", _theme = Choice(Themes, _s.Theme.Name, name =>
                    {
                        _s.Theme = ThemePresets.Find(name) ?? ThemePresets.Default();
                        ThemePresets.Picked(_s, name, SystemTheme.IsLight());
                        ApplyVariant();
                    })),
                    Check($"Follow {Os.Name}'s light and dark style", _s.ThemeFollowsSystem, v => _s.ThemeFollowsSystem = v),
                    Row("In the light style", _lightTheme = Choice(Themes, _s.LightTheme, v => _s.LightTheme = v)),
                    Row("In the dark style", _darkTheme = Choice(Themes, _s.DarkTheme, v => _s.DarkTheme = v)),
                    Hint($"A theme picked above while following becomes the one for the style {Os.Name} is in now."),
                    Row("Motion", Choice([(MotionStyle.Calm, "Calm: slower, no bounce"), (MotionStyle.Smooth, "Smooth: quick, settles softly"), (MotionStyle.Bouncy, "Bouncy: springs past and back")],
                        _s.MotionStyle, v => _s.MotionStyle = v)),
                    Check("Edge light: a light runs along the island's outline when something happens", _s.EdgeLight, v => _s.EdgeLight = v),
                    Check("Scroll over the island to change the volume; swipe sideways on it to skip songs", _s.IslandScroll, v => _s.IslandScroll = v),
                    Check("Fade the closed island when nothing is on it", _s.AutoHide, v => _s.AutoHide = v),
                    Row("Fade after (seconds)", Number(_s.AutoHideDelaySeconds, 1, 600, v => _s.AutoHideDelaySeconds = v, step: 1)),
                    Row("Faded to (%)", Number(_s.AutoHideOpacity, 5, 100, v => _s.AutoHideOpacity = v)),
                    Check("Hold the closed island and drag it to move it anywhere, also to another screen", _s.AllowDrag, v => _s.AllowDrag = v),
                    Hint("Near an edge or the middle it snaps in place. To put it back, right-click it and choose Reset position."),
                    Row("Hide it while in front", List(_s.ExcludedApps, "steam, vlc", v => _s.ExcludedApps = v)),
                    Hint("Apps (a game, a video player) that hide the island while they are in front. Full-screen apps cover it anyway." + (Os.TellsFrontApp ? "" : " Needs the GNOME extension (Screen time, below).")),

                    Heading("Music"),
                    Check("Show what's playing", _s.MusicEnabled, v => _s.MusicEnabled = v),
                    Check("Open the island for a moment when a new song starts", _s.MusicShowOnTrackChange, v => _s.MusicShowOnTrackChange = v),
                    Check("Take colours from the album picture", _s.MusicArtColors, v => _s.MusicArtColors = v),
                    Check("Move the bars while a song plays", _s.MusicWaveform, v => _s.MusicWaveform = v),
                    Hint("They move with the song, not with its sound: following the sound would mean recording what the speakers play."),
                    When(Os.FollowsBrowsers, Check("Also from web browsers", _s.MusicFromBrowsers, v => _s.MusicFromBrowsers = v)),

                    Heading("Messages on the island"),
                    Check("Volume changes", _s.VolumeActivity, v => _s.VolumeActivity = v),
                    Check("Charging and low battery", _s.BatteryActivities, v => _s.BatteryActivities = v),
                    Check("The battery bar fills up when the charger is plugged in", _s.ChargingAnimation, v => _s.ChargingAnimation = v),
                    Check("The battery is charged", _s.ChargedActivity, v => _s.ChargedActivity = v),
                    Row("Charged at (%)", Number(_s.ChargedPercent, 50, 100, v => _s.ChargedPercent = v)),
                    When(Os.TellsDevices, Check("Screen brightness changes", _s.BrightnessActivity, v => _s.BrightnessActivity = v)),
                    Check("The internet connection drops or comes back", _s.NetworkActivity, v => _s.NetworkActivity = v),
                    When(Os.TellsDevices, Check("A Bluetooth device connects or disconnects", _s.BluetoothActivity, v => _s.BluetoothActivity = v)),
                    Check("A browser finishes a download", _s.DownloadActivity, v => _s.DownloadActivity = v),
                    Check("A screenshot is saved", _s.ScreenshotActivity, v => _s.ScreenshotActivity = v),
                    Check("An app turns the camera on or off", _s.SensorActivity, v => _s.SensorActivity = v),

                    Check("How long a call runs (an app uses the microphone); a click on it mutes", _s.CallTimer, v => _s.CallTimer = v),
                    Check("Something is copied", _s.CopiedActivity, v => _s.CopiedActivity = v),
                    Check("Caps Lock or Num Lock is pressed", _s.LockKeysActivity, v => _s.LockKeysActivity = v),

                    Heading("Your message"),
                    Row("Message", Text(_s.MessageText, "Shown when you ask for it", v => _s.MessageText = v, IslandText.MessageMaxLength)),
                    Row("Colour", Choice(MessageColors, _s.MessageColor, v => _s.MessageColor = v)),
                    Row("Seconds", Number(_s.MessageSeconds, 2, 30, v => _s.MessageSeconds = v, step: 1)),
                    Check("Keep it until I point at the island or click it", _s.MessageUntilTaken, v => _s.MessageUntilTaken = v),
                    Button("Show it now", flash),
                    Hint("It also shows from IslandX's icon at the top of the screen, and from a shortcut (below)."),

                    When(Os.ReadsNotifications, new StackPanel
                    {
                        Spacing = 12,
                        Children =
                        {
                            Heading("Notifications"),
                            Shared("Keep other apps' notifications on the Notifications page", s => s.NotificationsEnabled, v => _s.NotificationsEnabled = v),
                            Check("Show them on the island instead of Ubuntu's own pop-ups", _s.NotificationsOnIsland, v =>
                            {
                                _s.NotificationsOnIsland = v;
                                _s.NotificationsEnabled |= v; // Nothing to show without.
                            }),
                            Hint("Ubuntu's Do Not Disturb is on while the island shows them, and off again when IslandX closes."),
                            Shared("Quiet: none on the island", s => s.NotificationsQuiet, v => _s.NotificationsQuiet = v),
                            Check("Quiet while a round of focus runs", _s.NotificationsQuietDuringFocus, v => _s.NotificationsQuietDuringFocus = v),
                            _ignored,
                        },
                    }),

                    Heading("Calendar"),
                    Shared($"Show the calendars of {Os.Name}'s own Calendar app", s => s.CalendarEnabled, v => _s.CalendarEnabled = v),
                    Check("Count down to the next meeting on the closed island", _s.CalendarReminders, v => _s.CalendarReminders = v),
                    Row("Minutes before", Number(_s.CalendarReminderMinutes, 1, 120, v => _s.CalendarReminderMinutes = v)),
                    Check($"Morning briefing: the day's meetings and the weather, the first time I use the {Os.Computer} in the morning", _s.MorningBriefing, v => _s.MorningBriefing = v),
                    Hint("Meetings when the calendar is on, the weather when it is on. Once a day, before noon."),

                    Heading("Clipboard"),
                    Shared("Keep what I copy on the Clipboard page", s => s.ClipboardHistoryEnabled, v => _s.ClipboardHistoryEnabled = v),
                    Hint($"In memory only, until IslandX closes. What you pin is saved on this {Os.Computer}. Off forgets all of it."),

                    Heading("Phone"),
                    Shared("Link IslandX on my phone: what I copy goes both ways", s => s.PhoneLinkEnabled, v => _s.PhoneLinkEnabled = v),
                    Check("The same notes and copied texts on the phone", _s.PhoneSyncEnabled, v => _s.PhoneSyncEnabled = v),
                    Hint("What you write, change or delete on one is so on the other. Copied texts need the clipboard page, above; pictures and files don't go with them: send those as files."),
                    Button("Pair a phone", pairPhone),
                    Button("Send files to the phone", sendFiles),
                    Hint($"Or drop files on the island{(Os.HasFilesScripts ? ", or pick Scripts > Send to phone on them in Files" : "")}. What the phone sends lands in Downloads."),
                    _phones,
                    Hint($"Install IslandX on the phone, open it and pick this {Os.Computer}; both screens show a code to compare. Copies go encrypted, on this network only. Off, nothing listens on the network."),
                    _phoneAddress,

                    Heading("Keyboard shortcuts"),
                    _shortcuts,

                    Heading("Focus"),
                    Row("Focus (minutes)", Number(_s.FocusMinutes, 1, 180, v => _s.FocusMinutes = v)),
                    Row("Break (minutes)", Number(_s.BreakMinutes, 1, 60, v => _s.BreakMinutes = v)),
                    Row("Timer (minutes)", Number(_s.TimerMinutes, 1, 600, v => _s.TimerMinutes = v)),
                    Check("Show the running timer on the closed island", _s.FocusOnIsland, v => _s.FocusOnIsland = v),

                    Heading("Screen time"),
                    Shared($"Count how long each app is in front (on this {Os.Computer} only)", s => s.ScreenTimeEnabled, v => _s.ScreenTimeEnabled = v),
                    When(!Os.TellsFrontApp, new StackPanel
                    {
                        Spacing = 12,
                        Children =
                        {
                            Hint("Ubuntu lets only the desktop see the app in front: IslandX's small GNOME extension tells it that, and nothing else. It starts at the next login."),
                            Button("Turn on the GNOME extension", setUpScreenTime),
                        },
                    }),
                    Row("Daily limit (minutes)", Number(_s.ScreenTimeLimitMinutes, 0, 24 * 60, v => _s.ScreenTimeLimitMinutes = v, step: 15)),
                    Hint("The island says so once when today's screen time passes it. 0: no limit."),
                    Row("Distracting apps", List(_s.DistractingApps, "discord, steam", v => _s.DistractingApps = v)),
                    Row("Distracting websites", List(_s.DistractingSites, "youtube, instagram.com", v => _s.DistractingSites = v)),
                    Hint("During a round of focus the island nudges you when one comes to the front. A website is told by its name in the browser's window title." + Os.TitlesHint),
                    Row("Shared limit (minutes)", Number(_s.DistractingLimitMinutes, 0, 24 * 60, v => _s.DistractingLimitMinutes = v)),
                    Hint("They share it. Once it's used up, the island says so while one of them is in front. 0: no limit."),
                    Check("Daily summary: screen time, focus, water and meetings, once a day", _s.DailySummary, v => _s.DailySummary = v),
                    Row("At (hour, 0-23)", Number(_s.DailySummaryHour, 0, 23, v => _s.DailySummaryHour = v, step: 1)),
                    Check("On Sundays, the week too", _s.WeeklySummary, v => _s.WeeklySummary = v),
                    Button("Clear screen time", clearScreenTime),

                    Heading("Breaks and water"),
                    Check("Remind me to rest my eyes and to stretch", _s.BreakReminders, v => _s.BreakReminders = v),
                    Row("Eyes (minutes)", Number(_s.EyeBreakMinutes, 0, 120, v => _s.EyeBreakMinutes = v)),
                    Row("Stretch (minutes)", Number(_s.StretchBreakMinutes, 0, 240, v => _s.StretchBreakMinutes = v)),
                    Hint("They count time at the keyboard and mouse without a pause. 0 turns one off."),
                    Row("Water (glasses)", Number(_s.WaterGoal, 1, 30, v => _s.WaterGoal = v, step: 1)),

                    Heading("Weather"),
                    Shared("Show the weather (type your city on the island's Weather page)", s => s.WeatherEnabled, v => _s.WeatherEnabled = v),
                    Row("Temperature", Choice([(TemperatureUnit.Auto, $"As {Os.Name}'s region"), (TemperatureUnit.Celsius, "Celsius"), (TemperatureUnit.Fahrenheit, "Fahrenheit")],
                        _s.TemperatureUnit, v => _s.TemperatureUnit = v)),
                    Hint("From Open-Meteo, a free weather service. Only the city's name and place are sent."),

                    Heading("Updates"),
                    Check("Look for a new version every six hours", _s.UpdatesAutoCheck, v => _s.UpdatesAutoCheck = v),
                    Row("Versions", Choice([(UpdateChannel.Stable, "Finished versions"), (UpdateChannel.Preview, "Also previews (may have bugs)")], _s.UpdateChannel, v => _s.UpdateChannel = v)),
                    _updateStatus,
                    _updateButtons,
                    Hint("IslandX asks GitHub, where it is published, and sends nothing about you. It never installs anything itself: download the new version and open it to install it."),

                    Hint($"\nIslandX {Releases.Text(UpdateWatcher.Installed)} for {Os.Name}. Settings and notes stay on this {Os.Computer}."),
                },
            },
        };
    }

    /// <summary>The island changed its settings itself: later changes here build on those.</summary>
    public void TakeOver(IslandSettings current)
    {
        _s = IslandJson.Clone(current);
        ShowShared();
        ShowIgnored();
    }

    void ShowShared()
    {
        _takingOver = true;
        foreach (var (box, value) in _shared)
        {
            box.IsChecked = value(_s);
        }
        // The theme switches by itself when it follows the system's style.
        _theme.SelectedIndex = Array.FindIndex(Themes, t => t.Item1 == _s.Theme.Name);
        _lightTheme.SelectedIndex = Array.FindIndex(Themes, t => t.Item1 == _s.LightTheme);
        _darkTheme.SelectedIndex = Array.FindIndex(Themes, t => t.Item1 == _s.DarkTheme);
        ApplyVariant();
        _takingOver = false;
    }

    void ShowUpdate()
    {
        _updateStatus.Text = _updates.Status.Length > 0 ? _updates.Status : "Not checked since IslandX started.";
        _updateButtons.Children.Clear();
        _updateButtons.Children.Add(Button("Check now", () => _ = _updates.CheckAsync(_s.UpdateChannel)));
        if (_updates.Available is { } release)
        {
            _updateButtons.Children.Add(Button($"Download {release.VersionText}", () => _updates.Download(release)));
            _updateButtons.Children.Add(Button("What's new", () => _updates.OpenPage(release)));
        }
    }

    static Button Button(string text, Action click)
    {
        var b = new Button { Content = text };
        b.Click += (_, _) => click();
        return b;
    }

    CheckBox Shared(string label, Func<IslandSettings, bool> value, Action<bool> set)
    {
        var box = Check(label, value(_s), set);
        _shared.Add((box, value));
        return box;
    }

    /// <summary>The paired phones, each with Forget; and where the phone can find this PC by hand.</summary>
    public void ShowPhones(IReadOnlyList<PairedPhone> phones, IReadOnlyList<string> addresses)
    {
        _phones.Children.Clear();
        foreach (var phone in phones)
        {
            var forget = new Button { Content = "Forget" };
            AutomationProperties.SetName(forget, $"Forget {phone.Name}");
            forget.Click += (_, _) => _forgetPhone(phone.Id);
            _phones.Children.Add(Beside($"Paired: {phone.Name}", forget));
        }
        _phoneAddress.IsVisible = addresses.Count > 0;
        _phoneAddress.Text = $"If the phone doesn't find this {Os.Computer} by itself, type this on the phone: {string.Join(" or ", addresses.Select(a => $"{a}:{PhoneLink.Port}"))}";
    }

    /// <summary>The apps whose notifications are ignored, each with a way back.</summary>
    void ShowIgnored()
    {
        _ignored.Children.Clear();
        _ignored.IsVisible = _s.NotificationMutedApps.Count > 0;
        foreach (string app in _s.NotificationMutedApps)
        {
            var again = new Button { Content = "Allow again" };
            AutomationProperties.SetName(again, $"Allow {app} again");
            again.Click += (_, _) =>
            {
                Change(() => _s.NotificationMutedApps.Remove(app));
                ShowIgnored();
            };
            _ignored.Children.Add(Beside($"Ignored: {app}", again));
        }
    }

    static DockPanel Beside(string text, params Control[] end)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        buttons.Children.AddRange(end);
        DockPanel.SetDock(buttons, Dock.Right);
        return new DockPanel { Children = { buttons, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } };
    }

    // Keyboard shortcuts

    async void ShowShortcuts()
    {
        var keys = await DesktopShortcuts.ReadAsync();
        _shortcuts.Children.Clear();
        if (keys is null)
        {
            _shortcuts.Children.Add(Hint("They need the GNOME desktop. On another one, add shortcuts in its own settings that run a command such as \"islandx open\"."));
            return;
        }
        var problem = new TextBlock { TextWrapping = TextWrapping.WrapWithOverflow, IsVisible = false, Foreground = Brushes.IndianRed };
        _shortcuts.Children.AddRange([Hint(DesktopShortcuts.Hint), problem]);
        foreach (var action in DesktopShortcuts.Actions)
        {
            var set = new Button { Width = 170, HorizontalContentAlignment = HorizontalAlignment.Center };
            var none = new Button { Content = "None" };
            AutomationProperties.SetName(none, $"No keys for {action.Name}");
            ShowKeys();
            set.Click += (_, _) => set.Content = "Press the keys…";
            set.LostFocus += (_, _) => ShowKeys();
            set.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (set.Content is not "Press the keys…")
                {
                    return;
                }
                e.Handled = true;
                if (e.Key == Key.Escape)
                {
                    ShowKeys();
                }
                else if (ToHotkey(e) is { } hotkey)
                {
                    Assign(hotkey);
                }
            }, RoutingStrategies.Tunnel);
            none.Click += (_, _) => Assign(null);
            _shortcuts.Children.Add(Beside(action.Name, set, none));

            void ShowKeys()
            {
                string text = keys.GetValueOrDefault(action.Id, "");
                text = DesktopShortcuts.Shown(text);
                set.Content = text.Length > 0 ? text : "Set…";
                none.IsVisible = text.Length > 0;
                AutomationProperties.SetName(set, $"{action.Name}: {(text.Length > 0 ? text : "no keys")}");
            }

            async void Assign(Hotkey? hotkey)
            {
                string text = hotkey?.ToString() ?? "";
                string? other = text.Length == 0 ? null : DesktopShortcuts.Actions.FirstOrDefault(a => a != action && keys.GetValueOrDefault(a.Id) == text)?.Name;
                string? error = other is not null ? $"{text} is already \"{other}\"." : await DesktopShortcuts.SetAsync(action, hotkey);
                problem.IsVisible = error is not null;
                problem.Text = error;
                if (error is null)
                {
                    keys[action.Id] = text;
                }
                ShowKeys();
            }
        }
    }

    /// <summary>Null while only Ctrl or the like is down, and for keys a shortcut can't have.</summary>
    static Hotkey? ToHotkey(KeyEventArgs e)
    {
        var m = e.KeyModifiers;
        string text = (m.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "") + (m.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") + (m.HasFlag(KeyModifiers.Shift) ? "Shift+" : "") + (m.HasFlag(KeyModifiers.Meta) ? "Win+" : "")
            + (e.Key is >= Key.D0 and <= Key.D9 ? (e.Key - Key.D0).ToString() : e.Key.ToString());
        // Shift alone types: it would take a letter from every app.
        return Hotkey.TryParse(text, out var h) && h.Modifiers != HotkeyModifiers.Shift ? h : null;
    }

    /// <summary>Hidden where the system has nothing for it.</summary>
    static Control When(bool available, Control control)
    {
        control.IsVisible = available;
        return control;
    }

    static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.6, TextWrapping = TextWrapping.WrapWithOverflow };

    void ApplyVariant() => RequestedThemeVariant = _s.Theme.IsLight() ? ThemeVariant.Light : ThemeVariant.Dark;

    static TextBlock Heading(string text) => new() { Text = text, FontSize = 18, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 0) };

    static DockPanel Row(string label, Control control)
    {
        var text = new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(control, label);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        DockPanel.SetDock(text, Dock.Left);
        return new DockPanel { Children = { text, control } };
    }

    CheckBox Check(string label, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = label, IsChecked = value };
        box.IsCheckedChanged += (_, _) => Change(() => set(box.IsChecked == true));
        return box;
    }

    ComboBox Choice<T>((T Value, string Label)[] options, object? current, Action<T> set)
    {
        var box = new ComboBox { ItemsSource = options.Select(o => o.Label).ToList(), SelectedIndex = Array.FindIndex(options, o => Equals(o.Value, current)) };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0)
            {
                Change(() => set(options[box.SelectedIndex].Value));
            }
        };
        return box;
    }

    static readonly (string, string)[] MessageColors =
        [("#7FE0C8", "Mint"), ("#FFFFFF", "White"), ("#FFD166", "Yellow"), ("#FF8FA3", "Pink"), ("#8EC5FF", "Blue"), ("#C3A6FF", "Purple"), ("#FF9F5A", "Orange")];

    /// <summary>Apps or websites, separated by commas; Windows' "discord.exe" shows as "discord".</summary>
    TextBox List(List<string> values, string hint, Action<List<string>> set) =>
        Text(string.Join(", ", values.Select(v => v.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? v[..^4] : v)), hint,
            v => set([.. v.Split([',', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)]), 4000);

    TextBox Text(string value, string hint, Action<string> set, int maxLength = IslandText.NameMaxLength)
    {
        var box = new TextBox { Text = value, PlaceholderText = hint, MaxLength = maxLength };
        box.TextChanged += (_, _) =>
        {
            if (box.Text != value)
            {
                value = box.Text ?? "";
                Change(() => set(value));
            }
        };
        return box;
    }

    NumericUpDown Number(int value, int min, int max, Action<int> set, int step = 5)
    {
        var box = new NumericUpDown { Value = value, Minimum = min, Maximum = max, Increment = step, FormatString = "0" };
        box.ValueChanged += (_, e) =>
        {
            if (e.NewValue is { } v)
            {
                Change(() => set((int)v));
            }
        };
        return box;
    }

    void Change(Action change)
    {
        if (_takingOver)
        {
            return;
        }
        change();
        ShowShared(); // One option can switch another.
        _changed(_s);
    }
}
