using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IslandX.Core;
using IslandX.Services;
using Windows.Devices.Radios;

namespace IslandX.App;

/// <summary>
/// The Diagnostics page: every module's real state. A module reads Working only
/// after a test, or real use, succeeded in this session (<see cref="DiagnosticsLog"/>).
/// </summary>
public partial class SettingsWindow
{
    List<DiagCheck> _checks = [];
    bool _testingAll;

    void InitDiagnostics(IslandWindow island)
    {
        _checks = BuildChecks(island);
        DiagnosticsLog.Changed += OnDiagnosticsChanged;
        Closed += (_, _) => DiagnosticsLog.Changed -= OnDiagnosticsChanged;
        TestAllButton.Click += async (_, _) =>
        {
            if (_testingAll)
            {
                return;
            }
            _testingAll = true;
            TestAllButton.IsEnabled = false;
            foreach (var check in _checks.Where(c => c.Test is not null))
            {
                await RunTest(check);
            }
            TestAllButton.IsEnabled = true;
            _testingAll = false;
        };
    }

    void OnDiagnosticsChanged()
    {
        if (PageDiagnostics.IsVisible)
        {
            RenderDiagnostics();
        }
        if (PageOverview.IsVisible)
        {
            RenderOverviewSummary();
        }
    }

    /// <summary>The current state: off or unavailable now wins over an older result; otherwise the latest test or use.</summary>
    static DiagResult Current(DiagCheck check)
    {
        var status = check.Status();
        if (status.State is DiagState.Off or DiagState.Unavailable)
        {
            return status;
        }
        return DiagnosticsLog.Get(check.Id) ?? status;
    }

    /// <summary>Sends a real notification and waits for the listener to report it: proof of the whole path.</summary>
    static async Task<DiagResult> TestNotificationsAsync(IslandWindow island)
    {
        var sentAt = DateTime.Now;
        if (island.SendTestNotification() is { } refused)
        {
            return new(DiagState.Unavailable, refused);
        }
        for (int i = 0; i < 16; i++)
        {
            await Task.Delay(500);
            if (DiagnosticsLog.Get("notifications") is { State: DiagState.Working } got && got.Checked >= sentAt)
            {
                return got with { Detail = "Sent a test notification and IslandX received it." };
            }
        }
        var result = new DiagResult(DiagState.Error, "Sent a test notification, but it didn't reach IslandX within 8 seconds. Check that Windows shows notifications (Settings > System > Notifications) and that IslandX has notification access.");
        DiagnosticsLog.Set("notifications", result);
        return result;
    }

    /// <summary>Adds a test event to IslandX's own calendar and reads it back with the same call the dashboard uses.</summary>
    async Task<DiagResult> TestCalendarEventAsync(IslandWindow island)
    {
        DiagResult result;
        if (!AppPackage.IsPackaged || !_vm.Settings.CalendarEnabled)
        {
            return new(DiagState.Off, "Turn the calendar on first (installed version only).");
        }
        var start = DateTimeOffset.Now.AddMinutes(_vm.Settings.CalendarReminderMinutes + 1);
        start = start.AddSeconds(-start.Second).AddMinutes(1); // On a whole minute.
        try
        {
            await CalendarReader.AddTestEventAsync(start);
            var back = await CalendarReader.GetAsync(start.AddMinutes(-1), TimeSpan.FromMinutes(15));
            result = back.Any(e => e.Subject == CalendarReader.TestSubject)
                ? new(DiagState.Working, $"Added the test event at {start.LocalDateTime:t} and read it back."
                    + (_vm.Settings.CalendarReminders ? $" Its reminder is due at {start.AddMinutes(-_vm.Settings.CalendarReminderMinutes).LocalDateTime:t}." : ""))
                : new(DiagState.Error, "Added the test event, but reading the calendar didn't return it.");
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            result = new(DiagState.Error, e.Message);
        }
        DiagnosticsLog.Set("calendar", result);
        island.CalendarChanged();
        return result;
    }

    static async Task RunTest(DiagCheck check)
    {
        DiagResult result;
        try
        {
            result = await check.Test!();
        }
        catch (Exception e) // A diagnostic must report any failure, whatever its type.
        {
            result = new DiagResult(DiagState.Error, e.Message);
        }
        DiagnosticsLog.Set(check.Id, result);
    }

    List<DiagCheck> BuildChecks(IslandWindow island) =>
    [
        new()
        {
            Id = "package", Name = "Installed version", Glyph = "", Api = "Package identity (MSIX)",
            Status = () => AppPackage.IsPackaged
                ? new(DiagState.Info, "Installed: Windows can give IslandX notifications and calendars once you allow them.")
                : new(DiagState.Info, "Running from a folder, not installed: notifications and the calendar need the installed version."),
        },
        new()
        {
            Id = "startup", Name = "Start with Windows", Glyph = "", Page = "PageStartup",
            Api = AppPackage.IsPackaged ? "Package startup task (Windows.ApplicationModel.StartupTask)" : "Per-user Run key (HKCU)",
            Status = () => _vm.StartWithWindows
                ? new(DiagState.NotTested, "Registered. Whether it starts after a restart hasn't been checked.")
                : new(DiagState.Off, "IslandX doesn't start with Windows."),
        },
        new()
        {
            Id = "notifications", Name = "Notifications", Glyph = "", Page = "PageNotifications",
            Api = "UserNotificationListener (needs the installed version and your permission)",
            Status = () =>
                !_vm.Settings.NotificationsEnabled ? new(DiagState.Off, "Turned off.")
                : !AppPackage.IsPackaged ? new(DiagState.Unavailable, "Needs the installed version of IslandX.")
                : island.NotificationProblem is { } problem ? new(DiagState.Error, problem)
                : island.NotificationsListening ? new(DiagState.NotTested, "Listening. This shows Working once a notification arrives.")
                : new(DiagState.NotTested, "Starting."),
            Test = () => TestNotificationsAsync(island),
        },
        new()
        {
            Id = "focus", Name = "Windows Focus", Glyph = "", Page = "PageNotifications",
            Api = "FocusSessionManager (read only: starting Focus is limited to apps Microsoft approves)",
            Status = () =>
                !_vm.Settings.NotificationsEnabled ? new(DiagState.Off, "Used only with notifications, which are off.")
                : !island.WindowsFocusSupported ? new(DiagState.Unavailable, "This version of Windows doesn't report Focus to apps.")
                : new(DiagState.Working, $"Windows reports Focus {(island.WindowsFocusActive ? "on: IslandX is quiet" : "off")}."),
        },
        new()
        {
            Id = "calendar", Name = "Calendar", Glyph = "", Page = "PageCalendar",
            Api = "AppointmentStore (needs the installed version and your permission)",
            Status = () =>
                !AppPackage.IsPackaged ? new(DiagState.Unavailable, "Needs the installed version of IslandX.")
                : !_vm.Settings.CalendarEnabled ? new(DiagState.Off, "Turned off.")
                : new(DiagState.NotTested, "Not read yet."),
            Test = async () =>
            {
                if (!AppPackage.IsPackaged || !_vm.Settings.CalendarEnabled)
                {
                    return new(DiagState.Off, "Turn the calendar on first.");
                }
                var events = await CalendarReader.GetAsync(new DateTimeOffset(DateTime.Today), TimeSpan.FromDays(2));
                return new(DiagState.Working, $"Read {events.Count} event{(events.Count == 1 ? "" : "s")} for today and tomorrow.");
            },
        },
        new()
        {
            Id = "calendar-reminder", Name = "Calendar reminders", Glyph = "", Page = "PageCalendar",
            Api = "AppointmentStore, read every 15 minutes; one timer for the next reminder",
            Status = () =>
                !AppPackage.IsPackaged ? new(DiagState.Unavailable, "Needs the installed version of IslandX.")
                : !_vm.Settings.CalendarEnabled || !_vm.Settings.CalendarReminders ? new(DiagState.Off, "Turned off.")
                : new(DiagState.NotTested, "No reminder shown yet. Add a test event on the Calendar page to check."),
        },
        new()
        {
            Id = "media", Name = "Media sessions", Glyph = "", Page = "PageMusic",
            Api = "GlobalSystemMediaTransportControlsSessionManager",
            Status = () =>
                !island.MediaConnected ? new(DiagState.Error, "Windows' media sessions didn't answer.")
                : island.NowPlayingText is { } playing ? new(DiagState.Working, $"Connected. Now: {playing}.")
                : new(DiagState.Working, "Connected. No app is reporting media right now."),
            Test = async () =>
            {
                int count = await MediaSession.CountSessionsAsync();
                return new(DiagState.Working, $"Windows reports {count} app{(count == 1 ? "" : "s")} with media.");
            },
        },
        new()
        {
            Id = "clipboard", Name = "Clipboard history", Glyph = "", Page = "PageClipboard",
            Api = "AddClipboardFormatListener",
            Status = () =>
                !_vm.Settings.ClipboardHistoryEnabled ? new(DiagState.Off, "Turned off.")
                : island.ClipboardListening ? new(DiagState.Working, "Windows accepted IslandX as a clipboard listener.")
                : new(DiagState.Error, "Windows didn't accept IslandX as a clipboard listener."),
        },
        new()
        {
            Id = "system", Name = "System monitor", Glyph = "", Page = "PageSystem",
            Api = "GetSystemTimes, GlobalMemoryStatusEx, performance counters (PDH)",
            Status = () => new(DiagState.NotTested, "Not measured yet."),
            Test = () => Task.Run(() =>
            {
                using var monitor = new SystemMonitor();
                monitor.Sample();
                Thread.Sleep(700); // CPU and disk are measured between two samples.
                var s = monitor.Sample();
                return new DiagResult(DiagState.Working,
                    $"CPU {SystemStats.FormatPercent(s.Cpu)}, memory {SystemStats.FormatPercent(s.Memory)}, GPU {SystemStats.FormatPercent(s.Gpu)}, disk {SystemStats.FormatPercent(s.Disk)}.");
            }),
        },
        new()
        {
            Id = "brightness", Name = "Brightness", Glyph = "", Page = "PageQuickActions",
            Api = "WMI WmiMonitorBrightness (built-in screen), DDC/CI (external monitors)",
            Status = () => new(DiagState.NotTested, "Displays not checked yet."),
            Test = () => Task.Run(() =>
            {
                var found = Brightness.Find();
                int displays = DisplayMonitors.Enumerate().Count;
                try
                {
                    if (found.Count == 0)
                    {
                        return new DiagResult(DiagState.Unavailable,
                            "No display here lets apps change its brightness. External monitors need DDC/CI turned on in their own menu.");
                    }
                    string list = string.Join(", ", found.Select(b => $"{b.Name} {b.Percent} %"));
                    int others = Math.Max(0, displays - found.Count);
                    return new DiagResult(DiagState.Working,
                        $"Adjustable: {list}." + (others > 0 ? $" {others} other display{(others == 1 ? "" : "s")} didn't answer (no DDC/CI)." : ""));
                }
                finally
                {
                    found.ForEach(b => b.Dispose());
                }
            }),
        },
        new()
        {
            Id = "volume", Name = "Volume", Glyph = "", Page = "PageQuickActions",
            Api = "Core Audio IAudioEndpointVolume",
            Status = () => new(DiagState.NotTested, "Not checked yet."),
            Test = () => Task.Run(() =>
            {
                using var volume = new AudioVolume();
                return volume.IsAvailable
                    ? new DiagResult(DiagState.Working, $"Default output at {Math.Round(volume.Volume * 100)} %{(volume.Muted ? ", muted" : "")}.")
                    : new DiagResult(DiagState.Unavailable, "No default speakers or headphones.");
            }),
        },
        new()
        {
            Id = "radios", Name = "Wi-Fi and Bluetooth", Glyph = "", Page = "PageQuickActions",
            Api = "Windows.Devices.Radios",
            Status = () => new(DiagState.NotTested, "Not checked yet."),
            Test = async () =>
            {
                using var radios = await RadioSwitches.OpenAsync();
                if (!radios.Allowed)
                {
                    return new(DiagState.Unavailable, "Windows doesn't let apps switch radios (Privacy and security > Radios).");
                }
                static string State(bool? on) => on switch { true => "on", false => "off", null => "none reported" };
                return new(DiagState.Working, $"Wi-Fi: {State(radios.IsOn(RadioKind.WiFi))} · Bluetooth: {State(radios.IsOn(RadioKind.Bluetooth))}. Airplane mode isn't readable by apps.");
            },
        },
        new()
        {
            Id = "weather", Name = "Weather", Glyph = "", Page = "PageProductivity",
            Api = "Open-Meteo (internet, only when turned on)",
            Status = () =>
                !_vm.Settings.WeatherEnabled ? new(DiagState.Off, "Turned off.")
                : _vm.Settings.WeatherCity.Length == 0 ? new(DiagState.Unavailable, "No city set.")
                : new(DiagState.NotTested, "Not fetched in this check yet."),
            Test = async () =>
            {
                if (!_vm.Settings.WeatherEnabled || _vm.Settings.WeatherCity.Length == 0)
                {
                    return new(DiagState.Off, "Turn the weather on and set a city first.");
                }
                using var service = new WeatherService();
                try
                {
                    var now = await service.GetAsync(_vm.Settings.WeatherCity);
                    return new(DiagState.Working, $"{now.Temperature:0}°, {now.Description} in {now.Place}.");
                }
                catch (Exception e) when (e is InvalidOperationException or HttpRequestException or TaskCanceledException)
                {
                    return new(DiagState.Error, e.Message);
                }
            },
        },
        new()
        {
            Id = "displays", Name = "Displays", Glyph = "", Page = "PageDisplay",
            Api = "EnumDisplayMonitors, display configuration",
            Status = () =>
            {
                var monitors = DisplayMonitors.Enumerate();
                return new(DiagState.Working, string.Join(" · ", monitors.Select(m => m.Label)));
            },
        },
        new()
        {
            Id = "battery", Name = "Battery", Glyph = "", Page = "PageBattery",
            Api = "GetSystemPowerStatus, power notifications",
            Status = () =>
            {
                var b = PowerStatus.Read();
                return b.HasBattery
                    ? new(DiagState.Working, $"{(b.Percent >= 0 ? $"{b.Percent} %, " : "")}{b.StatusText}.")
                    : new(DiagState.Unavailable, "This PC has no battery.");
            },
        },
    ];

    void RenderDiagnostics()
    {
        DiagnosticsList.Children.Clear();
        foreach (var check in _checks)
        {
            DiagnosticsList.Children.Add(DiagnosticRow(check, Current(check)));
        }
    }

    FrameworkElement DiagnosticRow(DiagCheck check, DiagResult result)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Top,
            Background = (Brush)FindResource("Ix.Surface"),
            Child = new TextBlock { Text = check.Glyph, Style = (Style)FindResource("Ix.Icon"), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center },
        };
        grid.Children.Add(icon);

        var text = new StackPanel { Margin = new Thickness(4, 0, 16, 0) };
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = check.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        title.Children.Add(StatusPill(result.State));
        text.Children.Add(title);
        text.Children.Add(new TextBlock { Text = check.Api, FontSize = 11.5, Foreground = (Brush)FindResource("Ix.TextTertiary"), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
        bool tested = DiagnosticsLog.Get(check.Id) == result;
        text.Children.Add(new TextBlock
        {
            Text = result.Detail + (tested ? $"  ·  checked {result.Checked:t}" : ""),
            FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource(result.State == DiagState.Error ? "Ix.Error" : "Ix.TextSecondary"),
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        if (check.Page is { } page)
        {
            var open = new Button { Content = "Settings", Style = (Style)FindResource("Ix.QuietButton"), Margin = new Thickness(0, 0, 6, 0) };
            System.Windows.Automation.AutomationProperties.SetName(open, $"{check.Name} settings");
            open.Click += (_, _) => Navigate(page);
            buttons.Children.Add(open);
        }
        if (check.Test is not null && result.State is not (DiagState.Off or DiagState.Unavailable))
        {
            var test = new Button { Content = "Test", MinWidth = 72 };
            System.Windows.Automation.AutomationProperties.SetName(test, $"Test {check.Name}");
            test.Click += async (_, _) =>
            {
                test.IsEnabled = false;
                test.Content = "Testing…";
                await RunTest(check); // Re-renders the list through DiagnosticsLog.Changed.
            };
            buttons.Children.Add(test);
        }
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);

        return new Border { Style = (Style)FindResource("Ix.Card"), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 8), Child = grid };
    }

    FrameworkElement StatusPill(DiagState state)
    {
        var (label, brushKey) = state switch
        {
            DiagState.Working => ("Working", "Ix.Success"),
            DiagState.Unavailable => ("Unavailable", "Ix.Warning"),
            DiagState.Error => ("Error", "Ix.Error"),
            DiagState.Off => ("Off", "Ix.TextTertiary"),
            DiagState.Info => ("Info", "Ix.Info"),
            _ => ("Not tested", "Ix.TextSecondary"),
        };
        var brush = (Brush)FindResource(brushKey);
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = brush, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = brush, Margin = new Thickness(6, 0, 0, 0) });
        return new Border { Style = (Style)FindResource("Ix.Pill"), Margin = new Thickness(10, 0, 0, 0), Child = content };
    }
}
