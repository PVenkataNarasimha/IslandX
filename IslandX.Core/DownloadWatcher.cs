namespace IslandX.Core;

/// <summary>
/// Raises <see cref="Finished"/> when a browser completes a download into the folder:
/// browsers write to a temporary name (".crdownload", ".part") and rename the file at the end.
/// Files that other apps save there directly are not reported. Event driven (FileSystemWatcher).
/// </summary>
public sealed class DownloadWatcher : IDisposable
{
    readonly FileSystemWatcher _watcher;

    /// <summary>The finished file's full path. Raised on a background thread.</summary>
    public event Action<string>? Finished;

    /// <param name="folder">The Downloads folder; it has to exist.</param>
    public DownloadWatcher(string folder)
    {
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
