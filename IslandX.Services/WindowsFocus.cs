using System.Runtime.InteropServices;
using Windows.UI.Shell;

namespace IslandX.Services;

/// <summary>
/// Whether Windows' Focus session is on (Windows 11 22H2 and later). Read only:
/// starting or ending Focus is a Limited Access Feature that needs an unlock
/// token from Microsoft, so IslandX never tries.
/// </summary>
public sealed class WindowsFocus : IDisposable
{
    readonly FocusSessionManager? _manager;

    /// <summary>Raised on a Windows thread when Focus turns on or off.</summary>
    public event Action? Changed;

    public WindowsFocus()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            return;
        }
        try
        {
            if (FocusSessionManager.IsSupported)
            {
                _manager = FocusSessionManager.GetDefault();
                _manager.IsFocusActiveChanged += OnChanged;
            }
        }
        catch (Exception e) when (e is COMException or TypeLoadException or UnauthorizedAccessException)
        {
            _manager = null; // Not on this build of Windows.
        }
    }

    /// <summary>False where Windows doesn't report Focus to apps.</summary>
    public bool IsSupported => _manager is not null;

    public bool IsActive
    {
        get
        {
            try
            {
                return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && _manager?.IsFocusActive == true;
            }
            catch (COMException)
            {
                return false;
            }
        }
    }

    void OnChanged(FocusSessionManager sender, object args) => Changed?.Invoke();

    public void Dispose()
    {
        if (_manager is not null && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            _manager.IsFocusActiveChanged -= OnChanged;
        }
    }
}
