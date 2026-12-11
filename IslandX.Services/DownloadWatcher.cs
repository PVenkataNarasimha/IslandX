using IslandX.Core;

namespace IslandX.Services;

/// <summary>
/// Raises <see cref="Finished"/> when a browser completes a download into the Downloads folder:
/// browsers write to a temporary name (".crdownload", ".part") and rename the file at the end.
/// Files that other apps save there directly are not reported. Event driven (FileSystemWatcher).
/// </summary>
public sealed class DownloadWatcher : IDisposable
{
    readonly FileSystemWatcher _watcher;

    /// <summary>The finished file's full path. Raised on a background thread.</summary>
    public event Action<string>? Finished;

    /// <exception cref="DirectoryNotFoundException">There is no Downloads folder.</exception>
    public DownloadWatcher()
    {
        string folder = KnownFolders.Path(KnownFolders.Downloads) ?? throw new DirectoryNotFoundException("No Downloads folder");
        _watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false };
        _watcher.Renamed += (_, e) =>
        {
            if (Downloads.Finished(e.OldName ?? "", e.Name ?? ""))
            {
                Finished?.Invoke(e.FullPath);
            }
        };
        _watcher.EnableRaisingEvents = true;
    }

    public void Dispose() => _watcher.Dispose();
}
