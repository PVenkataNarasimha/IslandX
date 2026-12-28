using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>
/// Reports when the window in front changes (event driven, no polling), and
/// answers whether a fullscreen app is running. Ported from the C++ island.
/// Create it on the UI thread: Windows delivers the events through that
/// thread's message loop.
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    readonly WinEventProc _proc; // Kept in a field: Windows calls it after this constructor returns.
    IntPtr _hook;

    /// <summary>The new foreground window (never one of IslandX's own).</summary>
    public event Action<IntPtr>? ForegroundChanged;

    public ForegroundWatcher()
    {
        _proc = (_, _, hwnd, _, _, _, _) => ForegroundChanged?.Invoke(hwnd);
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    public static IntPtr Foreground() => GetForegroundWindow();

    /// <summary>
    /// The window that gets the keyboard once IslandX is done with it: <paramref name="before"/>, which had it before,
    /// or if that one is gone or minimized, the next one on the screen. With none, the desktop.
    /// </summary>
    public static IntPtr Next(IntPtr before)
    {
        if (CanHaveKeyboard(before))
        {
            return before;
        }
        IntPtr next = IntPtr.Zero;
        EnumWindows((hwnd, _) => // From the top one down.
        {
            const long NotToTypeIn = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            if (CanHaveKeyboard(hwnd) && (GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & NotToTypeIn) == 0 && Title(hwnd).Length > 0)
            {
                next = hwnd;
            }
            return next == IntPtr.Zero;
        }, IntPtr.Zero);
        return next != IntPtr.Zero ? next : GetShellWindow();
    }

    /// <summary>The user sees it and can type in it. A window on another desktop is "visible" too, but cloaked, as is an app that sleeps.</summary>
    static bool CanHaveKeyboard(IntPtr hwnd) => IsWindowVisible(hwnd) && IsWindowEnabled(hwnd) && !IsIconic(hwnd)
        && (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) != 0 || cloaked == 0);

    /// <summary>
    /// True while a fullscreen game, video or presentation covers
    /// <paramref name="monitor"/>. A maximized window with a title bar
    /// (e.g. with an auto-hiding taskbar) is not fullscreen.
    /// </summary>
    public static bool IsFullscreen(IntPtr monitor)
    {
        if (SHQueryUserNotificationState(out int state) == 0 &&
            state is QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE)
        {
            return true;
        }
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            return false;
        }
        fg = GetAncestor(fg, GA_ROOT);
        if (fg == IntPtr.Zero || IsShellWindow(fg) || !IsWindowVisible(fg) || IsOwnWindow(fg))
        {
            return false;
        }
        if (MonitorFromWindow(fg, MONITOR_DEFAULTTONULL) != monitor)
        {
            return false;
        }
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi) || !GetWindowRect(fg, out RECT wr))
        {
            return false;
        }
        bool covers = wr.Left <= mi.rcMonitor.Left && wr.Top <= mi.rcMonitor.Top &&
                      wr.Right >= mi.rcMonitor.Right && wr.Bottom >= mi.rcMonitor.Bottom;
        return covers && (GetWindowLongPtr(fg, GWL_STYLE).ToInt64() & WS_CAPTION) != WS_CAPTION;
    }

    /// <summary>The desktop and the taskbars: they never count as "the app in front".</summary>
    public static bool IsShellWindow(IntPtr hwnd)
    {
        var cls = new char[64];
        int n = GetClassName(hwnd, cls, cls.Length);
        return new string(cls, 0, n) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    /// <summary>The window's class name ("ConsoleWindowClass"), or "".</summary>
    public static string ClassName(IntPtr hwnd)
    {
        var cls = new char[256];
        int n = GetClassName(hwnd, cls, cls.Length);
        return new string(cls, 0, Math.Max(0, n));
    }

    /// <summary>The window's title ("YouTube - Google Chrome"), or "".</summary>
    public static string Title(IntPtr hwnd)
    {
        var text = new char[512];
        int n = GetWindowText(hwnd, text, text.Length);
        return new string(text, 0, Math.Max(0, n));
    }

    public static bool IsOwnWindow(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == Environment.ProcessId;
    }

    /// <summary>Lower-case program file name ("chrome.exe"), or "" if it can't be read (e.g. an elevated app).</summary>
    public static string ProcessName(IntPtr hwnd) => Path.GetFileName(ProcessPath(hwnd)).ToLowerInvariant();

    /// <summary>Full path of the window's program, or "" if it can't be read.</summary>
    public static string ProcessPath(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return ProcessPathOf(pid);
    }

    /// <summary>Full path of a process's program, or "" if it can't be read (an elevated app, or it has exited).</summary>
    public static string ProcessPathOf(uint pid)
    {
        if (pid == 0)
        {
            return "";
        }
        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero)
        {
            return "";
        }
        try
        {
            var buffer = new char[1024];
            int size = buffer.Length;
            return QueryFullProcessImageName(process, 0, buffer, ref size)
                ? new string(buffer, 0, size)
                : "";
        }
        finally
        {
            CloseHandle(process);
        }
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }

    // Win32 interop

    const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
    const int QUNS_PRESENTATION_MODE = 4;
    const uint GA_ROOT = 2;
    const uint MONITOR_DEFAULTTONULL = 0;
    const int GWL_STYLE = -16;
    const int GWL_EXSTYLE = -20;
    const long WS_EX_TOPMOST = 0x00000008;
    const long WS_EX_TOOLWINDOW = 0x00000080;
    const long WS_EX_NOACTIVATE = 0x08000000;
    const int DWMWA_CLOAKED = 14;
    const long WS_CAPTION = 0x00C00000;
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr parameter);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint tid, uint flags);

    [DllImport("user32.dll")]
    static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc each, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern IntPtr GetShellWindow();

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    static extern bool IsWindowEnabled(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, char[] name, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, char[] text, int max);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, char[] name, ref int size);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);
}
