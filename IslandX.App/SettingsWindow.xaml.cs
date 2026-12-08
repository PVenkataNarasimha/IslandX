using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Data;
using IslandX.Core;
using IslandX.Services;
using Microsoft.Win32;

namespace IslandX.App;

/// <summary>
/// The settings window. Controls bind to the view model's settings copy;
/// every edit applies to the island at once and is saved automatically.
/// </summary>
public partial class SettingsWindow : Window
{
    static readonly string[] PageNames = ["PageOverview", "PageGeneral", "PageAppearance", "PageIsland", "PageLive", "PageControlCenter", "PageMusic", "PageNotifications", "PageSystem", "PageBattery", "PageClipboard", "PageProductivity", "PageDisplays", "PageStartup", "PageUpdates", "PageDiagnostics", "PageAbout"];

    // Pages that change how the island looks show the live preview above them.
    static readonly HashSet<string> PreviewPages = ["PageIsland", "PageAppearance"];

    readonly SettingsViewModel _vm;

    public SettingsWindow(SettingsViewModel vm, IslandWindow island, UpdateController updates, string settingsFolder)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        // Every control bound with {c:Setting ...} reports its edits here.
        AddHandler(Binding.SourceUpdatedEvent, new EventHandler<DataTransferEventArgs>(OnSourceUpdated));
        SourceInitialized += (_, _) => DesignSystem.ApplyBackdrop(this);
        vm.Changed += UpdatePreview;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.Settings))
            {
                UpdatePreview(IslandJson.Clone(vm.Settings).Normalize());
                RenderShortcutList(); // Reset, or the file changed.
            }
        };
        vm.Error += message => MessageBox.Show(this, message, "IslandX", MessageBoxButton.OK, MessageBoxImage.Warning);
        vm.SavedThemes.CollectionChanged += OnSavedThemesChanged;
        OnSavedThemesChanged(null, null);

        InitDiagnostics(island);
        InitOverview();
        InitUpdates(updates);
        InitSearch();
        BarAccentButton.Click += (_, _) => _vm.Edit(s => s.MusicBarColor = "");
        RenderShortcutList();
        Nav.SelectionChanged += (_, _) => ShowPage();
        ShowPage();
        UpdatePreview(IslandJson.Clone(vm.Settings).Normalize());

        ResetAllButton.Click += (_, _) =>
        {
            if (Confirm("Reset every setting and return to the default theme? Your saved themes are kept."))
            {
                _vm.ResetAll();
            }
        };
        TryAnimationButton.Click += (_, _) => island.ToggleExpanded();
        SpeedSlowButton.Click += (_, _) => _vm.SetAnimationSpeed(0.6);
        SpeedNormalButton.Click += (_, _) => _vm.SetAnimationSpeed(1.0);
        SpeedFastButton.Click += (_, _) => _vm.SetAnimationSpeed(1.6);
        ClearScreenTimeButton.Click += (_, _) =>
        {
            if (Confirm("Delete today's screen time?"))
            {
                island.ClearScreenTime();
            }
        };
        ClearClipboardButton.Click += (_, _) => island.ClearClipboardHistory();
        FlashMessageButton.Click += (_, _) =>
        {
            // The text box may still hold an edit that hasn't reached the settings.
            MessageTextBox.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
            if (!island.FlashMessage())
            {
                MessageTextBox.Focus();
            }
        };
        DeleteNotesButton.Click += (_, _) =>
        {
            if (Confirm("Delete all your notes? This can't be undone."))
            {
                island.DeleteAllNotes();
            }
        };
        PackageNote.Text = AppPackage.IsPackaged
            ? "This is the installed version of IslandX, so Windows can give it notifications and calendar events once you allow it."
            : "You are running IslandX from a folder, not the installed version. Windows gives notifications and calendars only to installed apps, so these work only after installing IslandX with its installer.";
        CalendarPackageNote.Text = AppPackage.IsPackaged ? "" : "The calendar works only in the installed version of IslandX: Windows gives calendars only to installed apps.";
        StartupNote.Text = AppPackage.IsPackaged
            ? "Uses Windows' startup list for installed apps. You can also switch it in Task Manager > Startup apps or Settings > Apps > Startup."
            : "Adds this copy of IslandX to your Startup apps (no administrator rights needed). You can also switch it off in Task Manager.";
        NotificationPrivacyButton.Click += (_, _) => OpenUri("ms-settings:privacy-notifications");
        NotificationTestButton.Click += async (_, _) =>
        {
            NotificationTestButton.IsEnabled = false;
            NotificationTestResult.Text = "Sending…";
            NotificationTestResult.Text = (await TestNotificationsAsync(island)).Detail;
            NotificationTestButton.IsEnabled = true;
        };
        WindowsFocusNote.Text = island.WindowsFocusSupported
            ? $"Windows Focus is {(island.WindowsFocusActive ? "on" : "off")} right now."
            : _vm.Settings.NotificationsEnabled ? "This version of Windows doesn't report Focus to apps (it needs Windows 11 22H2 or later)." : "";
        CalendarPrivacyButton.Click += (_, _) => OpenUri("ms-settings:privacy-calendar");
        CalendarTestButton.Click += async (_, _) =>
        {
            CalendarTestButton.IsEnabled = false;
            CalendarTestResult.Text = "Adding…";
            CalendarTestResult.Text = (await TestCalendarEventAsync(island)).Detail;
            CalendarTestButton.IsEnabled = true;
        };
        CalendarRemoveTestButton.Click += async (_, _) =>
        {
            try
            {
                int removed = await CalendarReader.RemoveTestEventsAsync();
                CalendarTestResult.Text = removed == 0 ? "No test events to remove." : $"Removed {removed} test event{(removed == 1 ? "" : "s")}.";
                island.CalendarChanged();
            }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                CalendarTestResult.Text = e.Message;
            }
        };
        void ShowNotificationProblem()
        {
            NotificationProblemText.Text = island.NotificationProblem ?? "";
            NotificationProblemText.Visibility = island.NotificationProblem is null ? Visibility.Collapsed : Visibility.Visible;
        }
        island.NotificationProblemChanged += ShowNotificationProblem;
        Closed += (_, _) => island.NotificationProblemChanged -= ShowNotificationProblem;
        ShowNotificationProblem();
        RefreshMonitorsButton.Click += (_, _) => _vm.RefreshMonitors();
        OpenFolderButton.Click += (_, _) =>
            Process.Start(new ProcessStartInfo(settingsFolder) { UseShellExecute = true });

        SaveThemeButton.Click += (_, _) => SaveTheme();
        ApplySavedButton.Click += (_, _) =>
        {
            if (SavedThemeList.SelectedItem is IslandTheme theme)
            {
                _vm.ApplyTheme(theme);
            }
        };
        DeleteSavedButton.Click += (_, _) =>
        {
            if (SavedThemeList.SelectedItem is IslandTheme theme && Confirm($"Delete the theme \"{theme.Name}\"?"))
            {
                _vm.DeleteTheme(theme);
            }
        };
        ImportButton.Click += (_, _) => ImportTheme();
        ExportButton.Click += (_, _) => ExportTheme();

        string version = AppVersion();
        VersionText.Text = $"IslandX {version}";
        SidebarVersion.Text = $"Version {version}";
        AboutBuild.Text = (AppPackage.IsPackaged ? "Installed version (MSIX package)." : "Running from a folder (not installed).") + $" .NET {Environment.Version}, Windows build {Environment.OSVersion.Version.Build}.";
    }

    void OnSourceUpdated(object? sender, DataTransferEventArgs e)
    {
        string? path = BindingOperations.GetBindingExpression(e.TargetObject, e.Property)?.ParentBinding.Path.Path;
        if (path is not null && path.StartsWith("Settings.", StringComparison.Ordinal))
        {
            _vm.OnEdited(path);
        }
    }

    void ShowPage()
    {
        string selected = (Nav.SelectedItem as FrameworkElement)?.Tag as string ?? PageNames[0];
        foreach (string name in PageNames)
        {
            ((FrameworkElement)FindName(name)).Visibility = name == selected ? Visibility.Visible : Visibility.Collapsed;
        }
        PreviewArea.Visibility = PreviewPages.Contains(selected) ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.ScrollToTop();
        if (selected == "PageOverview")
        {
            ShowOverview();
        }
        if (selected == "PageUpdates")
        {
            RenderUpdates();
        }
        if (selected == "PageDiagnostics")
        {
            RenderDiagnostics();
            StartResources();
        }
        else
        {
            StopResources();
        }
    }

    /// <summary>Opens a page as if it were clicked in the sidebar.</summary>
    void Navigate(string page) =>
        Nav.SelectedItem = Nav.Items.OfType<FrameworkElement>().FirstOrDefault(i => (string?)i.Tag == page) ?? Nav.SelectedItem;

    static string AppVersion() =>
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    void UpdatePreview(IslandSettings settings)
    {
        DesignSystem.ApplyAccent(Resources, settings.Theme.AccentColor);
        DesignSystem.ApplyOutlines(Resources, settings.Outlines);
        if (PageOverview.IsVisible)
        {
            RenderOverviewModules();
        }
        PreviewCompact.SetShape(settings.Shape, settings.IdleLayout);
        PreviewExpanded.SetShape(settings.Shape, settings.IdleLayout);
        PreviewCompact.ApplyTheme(settings.Theme);
        var now = DateTime.Now;
        PreviewCompact.SetCompactClock(settings.IdleStyle == IdleStyle.Clock ? Clock.Time(now, settings.ClockFormat, System.Globalization.CultureInfo.CurrentCulture) : null, now, null, null);
        if (settings.Shape == IslandShape.Line)
        {
            PreviewCompact.SetFrame(IslandView.MusicCompactWidth(settings.Theme), IslandView.LineHeight, settings.Theme.CompactCornerRadius, 0);
        }
        else
        {
            PreviewCompact.ShowAtRest(expanded: false);
        }
        PreviewExpanded.ApplyTheme(settings.Theme);
        PreviewExpanded.ShowAtRest(expanded: true);
    }

    // Themes page

    void OnPresetClick(object sender, RoutedEventArgs e) =>
        _vm.ApplyTheme((IslandTheme)((FrameworkElement)sender).DataContext);

    void OnPresetPreviewLoaded(object sender, RoutedEventArgs e)
    {
        var view = (IslandView)sender;
        view.ApplyTheme((IslandTheme)view.DataContext);
        view.ShowAtRest(expanded: true);
    }

    void OnSavedThemesChanged(object? sender, NotifyCollectionChangedEventArgs? e) =>
        NoSavedThemes.Visibility = _vm.SavedThemes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    void SaveTheme()
    {
        string name = ThemeNameBox.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, "Type a name for the theme first.", "IslandX", MessageBoxButton.OK, MessageBoxImage.Information);
            ThemeNameBox.Focus();
            return;
        }
        if (_vm.SavedThemes.Any(t => string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase))
            && !Confirm($"Replace your saved theme \"{name}\"?"))
        {
            return;
        }
        _vm.SaveTheme(name);
        ThemeNameBox.Clear();
    }

    void ImportTheme()
    {
        var dialog = new OpenFileDialog { Title = "Import an IslandX theme", Filter = "IslandX theme (*.json)|*.json" };
        if (dialog.ShowDialog(this) == true)
        {
            _vm.ImportTheme(dialog.FileName);
        }
    }

    void ExportTheme()
    {
        string name = string.Concat(_vm.CurrentThemeName.Split(Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog
        {
            Title = "Export the current theme",
            Filter = "IslandX theme (*.json)|*.json",
            FileName = name + ".json",
        };
        if (dialog.ShowDialog(this) == true)
        {
            _vm.ExportTheme(dialog.FileName);
        }
    }

    bool Confirm(string question) =>
        MessageBox.Show(this, question, "IslandX", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    static void OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No handler for ms-settings: (very old Windows): nothing to open.
        }
    }
}
