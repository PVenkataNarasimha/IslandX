using IslandX.Linux.Services;

namespace IslandX.Linux;

/// <summary>A new version: said once on the island and kept in Ubuntu's notification list. Settings has the rest.</summary>
partial class IslandWindow
{
    readonly UpdateWatcher _updates = new();

    void StartUpdates()
    {
        _updates.Found += release =>
        {
            string text = $"IslandX {release.VersionText} is out";
            Say(Icons.Download, $"{text} · See what's new", seconds: 10, click: () => _updates.OpenPage(release));
            _ = _machine.Desktop.NotifyAsync(text, "Click to see what's new and download it.", () => _updates.OpenPage(release));
        };
        if (_updates.UpdatedFrom() is { Length: > 0 } before)
        {
            Say(Icons.Download, $"IslandX updated · {before} to {Core.Releases.Text(UpdateWatcher.Installed)}", seconds: 5);
        }
    }
}
