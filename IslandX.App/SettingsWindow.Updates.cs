using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using IslandX.Core;

namespace IslandX.App;

/// <summary>The Updates page, and the update line on the Overview page.</summary>
public partial class SettingsWindow
{
    UpdateController? _updates;

    void InitUpdates(UpdateController updates)
    {
        _updates = updates;
        updates.Changed += OnUpdatesChanged;
        Closed += (_, _) => updates.Changed -= OnUpdatesChanged;
        UpdateSource.Text = $"New versions come from the Releases of github.com/{updates.Config.Owner}/{updates.Config.Repo}.";
        UpdateCheckButton.Click += async (_, _) => await updates.CheckAsync(manual: true);
        UpdateDownloadButton.Click += async (_, _) => await updates.DownloadAsync();
        UpdateInstallButton.Click += async (_, _) => await updates.InstallAsync();
        UpdateReleasePage.Click += (_, _) =>
        {
            if (Releases.IsTrustedUrl(updates.Available?.PageUrl ?? updates.Latest?.PageUrl))
            {
                OpenUri((updates.Available ?? updates.Latest)!.PageUrl);
            }
        };
    }

    void OnUpdatesChanged()
    {
        if (PageUpdates.IsVisible)
        {
            RenderUpdates();
        }
        if (PageOverview.IsVisible)
        {
            RenderOverviewUpdate();
        }
    }

    void RenderUpdates()
    {
        if (_updates is not { } u)
        {
            return;
        }
        string installed = Releases.Text(u.Installed);
        string? next = u.Available?.VersionText;
        UpdateHeadline.Text = u.Stage switch
        {
            UpdateStage.Checking => "Checking for updates…",
            UpdateStage.UpToDate => "IslandX is up to date",
            UpdateStage.Available => $"IslandX {next} is available",
            UpdateStage.Downloading => $"Downloading IslandX {next}… {u.Progress:P0}",
            UpdateStage.Ready => $"IslandX {next} is ready to install",
            UpdateStage.Installing => $"Installing IslandX {next}…",
            UpdateStage.Failed => "The last update step didn't work",
            UpdateStage.Unsupported => "Updates aren't available here",
            _ => u.State.LastCheck is null ? "Not checked yet" : "IslandX",
        };
        UpdateDetail.Text = u.Stage switch
        {
            UpdateStage.Ready => "IslandX closes for a moment and opens again as the new version.",
            UpdateStage.Installing => "Windows is replacing the app. IslandX restarts by itself.",
            UpdateStage.Available => _vm.Settings.UpdatesAutoDownload ? "Downloading shortly." : "Download it when you like.",
            _ => "",
        };
        UpdateMessage.Text = u.Message ?? "";
        UpdateMessage.Visibility = u.Message is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateMessage.Foreground = (System.Windows.Media.Brush)FindResource(u.Stage == UpdateStage.Failed ? "Ix.Warning" : "Ix.TextSecondary");
        UpdateProgress.Visibility = u.Stage == UpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgress.Value = u.Progress;
        UpdateCheckButton.IsEnabled = u.CanCheck;
        UpdateCheckButton.Visibility = u.Stage == UpdateStage.Unsupported ? Visibility.Collapsed : Visibility.Visible;
        UpdateDownloadButton.Visibility = u.Stage == UpdateStage.Available ? Visibility.Visible : Visibility.Collapsed;
        UpdateInstallButton.Visibility = u.Stage == UpdateStage.Ready ? Visibility.Visible : Visibility.Collapsed;

        UpdateInstalled.Text = installed;
        UpdateLatest.Text = u.State.LatestVersion is { Length: > 0 } latest ? latest : "–";
        UpdateLastCheck.Text = u.State.LastCheck is { } at ? When(at) : "Never";

        var notesFrom = u.Available ?? u.Latest;
        UpdateNotesCard.Visibility = notesFrom is not null && notesFrom.Notes.Trim().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (notesFrom is not null)
        {
            UpdateNotesTitle.Text = $"What's new in {notesFrom.VersionText}";
            UpdateNotes.Text = notesFrom.Notes.Trim();
            UpdateReleasePage.Visibility = Releases.IsTrustedUrl(notesFrom.PageUrl) ? Visibility.Visible : Visibility.Collapsed;
        }

        UpdateHistoryList.Children.Clear();
        if (u.State.History.Count == 0)
        {
            UpdateHistoryList.Children.Add(new TextBlock { Text = "No updates yet.", Style = (Style)FindResource("Note"), Margin = new Thickness(0) });
        }
        foreach (var entry in u.State.History.Take(10))
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var date = new TextBlock { Text = When(entry.At), Style = (Style)FindResource("Note"), Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(date, Dock.Right);
            row.Children.Add(date);
            row.Children.Add(new TextBlock { Text = $"{entry.Version}  ·  {entry.Result}", FontSize = 13, TextWrapping = TextWrapping.Wrap });
            UpdateHistoryList.Children.Add(row);
        }
    }

    void RenderOverviewUpdate()
    {
        if (_updates is not { } u)
        {
            return;
        }
        OverviewVersion.Text = Releases.Text(u.Installed);
        OverviewUpdate.Text = u.Stage switch
        {
            UpdateStage.Available or UpdateStage.Downloading => $"{u.Available?.VersionText} available",
            UpdateStage.Ready => $"{u.Available?.VersionText} ready to install",
            UpdateStage.UpToDate => "Up to date",
            UpdateStage.Checking => "Checking…",
            UpdateStage.Unsupported => "Updates off in this copy",
            UpdateStage.Failed => "Update problem: see Updates",
            _ => u.State.LastCheck is null ? "Not checked yet" : "Updates",
        };
        OverviewUpdate.Foreground = (System.Windows.Media.Brush)FindResource(u.Stage is UpdateStage.Available or UpdateStage.Ready ? "Ix.Info" : "Ix.TextSecondary");
    }

    static string When(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        return local.Date == DateTime.Today ? $"Today {local:t}" : local.Date == DateTime.Today.AddDays(-1) ? $"Yesterday {local:t}" : local.ToString("d MMM yyyy");
    }
}
