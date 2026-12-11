using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>
/// Raises <see cref="Saved"/> when a screenshot lands in the Screenshots folder (Pictures\Screenshots):
/// Win+PrtScn, and the Snipping Tool (Win+Shift+S, PrtScn) when it saves screenshots automatically.
/// Event driven (FileSystemWatcher).
/// </summary>
public sealed class ScreenshotWatcher : IDisposable
{
    static readonly Guid FOLDERID_Screenshots = new("b7bede81-df94-4682-a7d8-57a52620b86f");
    const uint KF_FLAG_DONT_VERIFY = 0x4000;
    static readonly string[] Pictures = [".png", ".jpg", ".jpeg"];

    readonly FileSystemWatcher _watcher;
    readonly Lock _lock = new();
    string _last = "";

    /// <summary>The new screenshot's full path, once it can be read. Raised on a background thread.</summary>
    public event Action<string>? Saved;

    /// <exception cref="DirectoryNotFoundException">There is no Screenshots folder (no screenshot was ever saved).</exception>
    public ScreenshotWatcher()
    {
        string folder = Folder() ?? throw new DirectoryNotFoundException("No Screenshots folder");
        _watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false };
        _watcher.Created += (_, e) => OnFile(e.FullPath);
        _watcher.Renamed += (_, e) => OnFile(e.FullPath); // Written under a temporary name first.
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>The Screenshots folder when it exists (Windows makes it at the first saved screenshot).</summary>
    public static string? Folder()
    {
        if (SHGetKnownFolderPath(FOLDERID_Screenshots, KF_FLAG_DONT_VERIFY, IntPtr.Zero, out IntPtr raw) != 0)
        {
            return null;
        }
        try
        {
            string? path = Marshal.PtrToStringUni(raw);
            return !string.IsNullOrEmpty(path) && Directory.Exists(path) ? path : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(raw);
        }
    }

    void OnFile(string path)
    {
        if (!Pictures.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            return;
        }
        lock (_lock)
        {
            if (path == _last)
            {
                return; // Created, then renamed to the same name.
            }
            _last = path;
        }
        // The file may still be being written: wait until it can be read, up to 2 seconds.
        for (int i = 0; i < 20; i++)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (file.Length > 0)
                {
                    Saved?.Invoke(path);
                    return;
                }
            }
            catch (FileNotFoundException)
            {
                return; // A temporary file, already renamed or deleted.
            }
            catch (IOException)
            {
                // Still being written.
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            Thread.Sleep(100);
        }
    }

    public void Dispose() => _watcher.Dispose();

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
