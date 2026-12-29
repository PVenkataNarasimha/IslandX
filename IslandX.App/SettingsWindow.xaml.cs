using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Data;
using System.Windows.Shell;
using IslandX.Core;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// The settings window. Controls bind to the view model's settings copy;
/// every edit applies to the island at once and is saved automatically.
/// </summary>
public partial class SettingsWindow : Window
{
    static readonly string[] PageNames = ["PageGeneral", "PageShortcuts", "PageAppearance", "PageFeatures", "PagePhone", "PageUpdates", "PageDiagnostics", "PageAbout"];

    // Pages that change how the island looks show the live preview above them.
    static readonly HashSet<string> PreviewPages = ["PageAppearance"];

    readonly SettingsViewModel _vm;

    public SettingsWindow(SettingsViewModel vm, IslandWindow island, UpdateController updates, string settingsFolder)
    {
        // Before InitializeComponent: WPF loads the Fluent controls' light or dark resources with the
        // window's resources; set later, before the window is shown, the change isn't picked up.
        _light = vm.Settings.Theme.IsLight();
        SetThemeMode(_light.Value);
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        // Every control bound with {c:Setting ...} reports its edits here.
        AddHandler(Binding.SourceUpdatedEvent, new EventHandler<DataTransferEventArgs>(OnSourceUpdated));
        SourceInitialized += (_, _) =>
        {
            DesignSystem.ApplyBackdrop(this);
            DesignSystem.ApplyTitleBar(this, _light == true);
        };
        TrafficClose.Click += (_, _) => SystemCommands.CloseWindow(this);
        TrafficMinimize.Click += (_, _) => SystemCommands.MinimizeWindow(this);
        TrafficZoom.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        StateChanged += (_, _) => FitFrame();
        vm.Changed += UpdatePreview;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.Settings))
            {
                UpdatePreview(IslandJson.Clone(vm.Settings).Normalize());
                RenderShortcutList(); // Reset, or the file changed.
                RenderActionShortcuts();
            }
        };
        vm.Error += message => MessageBox.Show(this, message, "IslandX", MessageBoxButton.OK, MessageBoxImage.Warning);

        InitDiagnostics(island);
        InitResources();
        InitUpdates(updates);
        InitPhone(island);
        RenderShortcutList();
        RenderActionShortcuts();
        vm.Changed += _ => RenderShortcutConflicts(); // Any shortcut box, the three main ones included.
        Nav.SelectionChanged += (_, _) => ShowPage();
        ShowPage();
        UpdatePreview(IslandJson.Clone(vm.Settings).Normalize());

        ResetAllButton.Click += (_, _) =>
        {
            if (Confirm("Put every setting back to how IslandX comes? Your notes and screen time are kept."))
            {
                _vm.ResetAll();
            }
        };
        ClearScreenTimeButton.Click += (_, _) =>
        {
            if (Confirm("Delete today's screen time?"))
            {
                island.ClearScreenTime();
            }
        };
        DeleteNotesButton.Click += (_, _) =>
        {
            if (Confirm("Delete all your notes? This can't be undone."))
            {
                island.DeleteAllNotes();
            }
        };
        UnmuteAllButton.Click += (_, _) => _vm.Edit(s => s.NotificationMutedApps = []);
        OpenDiagnosticsButton.Click += (_, _) => Navigate("PageDiagnostics");
        WelcomeTourButton.Click += (_, _) => new WelcomeWindow(_vm.Settings) { Owner = this }.ShowDialog();
        PackageNote.Text = AppPackage.IsPackaged
            ? "Other apps' notifications on the island, and a list of recent ones. Windows asks you once."
            : "Other apps' notifications on the island. Works only in the installed version: Windows gives notifications only to installed apps.";
        CalendarPackageNote.Text = AppPackage.IsPackaged ? "" : "The calendar works only in the installed version of IslandX.";
        CalendarPackageNote.Visibility = AppPackage.IsPackaged ? Visibility.Collapsed : Visibility.Visible;
        StartupNote.Text = AppPackage.IsPackaged
            ? "You can also switch it in Task Manager > Startup apps."
            : "Adds this copy of IslandX to your Startup apps. You can switch it off in Task Manager.";
        NotificationPrivacyButton.Click += (_, _) => OpenUri("ms-settings:privacy-notifications");
        CalendarPrivacyButton.Click += (_, _) => OpenUri("ms-settings:privacy-calendar");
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

        string version = AppVersion();
        VersionText.Text = $"IslandX {version}";
        SidebarVersion.Text = $"Version {version}";
        RenderSidebarUpdate();
        AboutBuild.Text = (AppPackage.IsPackaged ? "Installed version." : "Running from a folder (not installed).") + $" .NET {Environment.Version}, Windows build {Environment.OSVersion.Version.Build}.";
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
        if (selected == "PageFeatures")
        {
            RenderMuted();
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
        DesignSystem.ApplyTheme(Resources, settings.Theme);
        ApplyWindowStyle(settings.Theme);
        DesignSystem.ApplyOutlines(Resources, settings.Outlines);
        RenderMuted();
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

    /// <summary>"Unmute all apps (2)", only while some app is muted (from the Alerts page's Mute button).</summary>
    void RenderMuted()
    {
        int muted = _vm.Settings.NotificationMutedApps.Count;
        UnmuteAllButton.Content = muted == 1 ? "Unmute 1 app" : $"Unmute {muted} apps";
        UnmuteAllButton.ToolTip = muted > 0 ? string.Join(", ", _vm.Settings.NotificationMutedApps) : null;
        UnmuteAllButton.Visibility = muted > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Themes

    bool? _light;
    bool _trafficLights;

    /// <summary>
    /// The window follows the island theme: a light or dark title bar and controls, and for
    /// macOS themes its own title bar with traffic-light buttons in place of Windows' caption.
    /// </summary>
    void ApplyWindowStyle(IslandTheme theme)
    {
        bool light = theme.IsLight();
        if (_trafficLights && !theme.TrafficLights)
        {
            // Before the light or dark change: that one drops the window's template until the next layout,
            // and WPF crashes when WindowChrome is taken away from a window without a template.
            WindowChrome.SetWindowChrome(this, null);
        }
        if (_light != light)
        {
            _light = light;
            SetThemeMode(light);
            DesignSystem.ApplyTitleBar(this, light);
        }
        if (_trafficLights == theme.TrafficLights)
        {
            return;
        }
        _trafficLights = theme.TrafficLights;
        if (_trafficLights)
        {
            // Without Windows' caption: the top strip drags the window, the frame still resizes and snaps.
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = TitleStrip.Height,
                ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
                GlassFrameThickness = new Thickness(-1),
                UseAeroCaptionButtons = false,
            });
        }
        else if (IsInitialized && new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero)
        {
            DesignSystem.ApplyBackdrop(this); // Taking WindowChrome away also takes the frame out of the client area: Mica again.
        }
        TitleStrip.Visibility = _trafficLights ? Visibility.Visible : Visibility.Collapsed;
        Root.Margin = new Thickness(0, _trafficLights ? TitleStrip.Height : 0, 0, 0);
        FitFrame();
    }

#pragma warning disable WPF0001 // ThemeMode is marked experimental; it styles the Fluent controls (lists, text boxes, sliders).
    void SetThemeMode(bool light) => ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001

    /// <summary>A maximized window without Windows' caption reaches past the screen by its frame width: keep the content on screen.</summary>
    void FitFrame() =>
        WindowFrame.Margin = _trafficLights && WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : default;

    void OnPresetClick(object sender, RoutedEventArgs e) =>
        _vm.ApplyTheme((IslandTheme)((FrameworkElement)sender).DataContext);

    void OnPresetPreviewLoaded(object sender, RoutedEventArgs e)
    {
        var view = (IslandView)sender;
        view.ApplyTheme((IslandTheme)view.DataContext);
        view.ShowAtRest(expanded: true);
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
