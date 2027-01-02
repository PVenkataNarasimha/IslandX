using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace IslandX.App;

/// <summary>
/// Notification-area icon and the menu shared with the island's right-click. Calls Windows
/// directly (Shell_NotifyIcon and a Windows popup menu): WinForms' NotifyIcon was the main
/// reason to ship and load WinForms, about 23 MB of the package.
/// </summary>
sealed class TrayIcon : IDisposable
{
    public enum MessageKind { Info = 1, Warning = 2 } // NIIF_INFO, NIIF_WARNING

    const int CallbackMessage = 0x8000 + 1; // WM_APP + 1
    const int WM_CONTEXTMENU = 0x007B;
    const int NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401;
    static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    enum Command { None, Toggle, Hide, Reset, Settings, Folder, Exit }

    readonly IslandWindow _island;
    readonly Action _openSettings, _openSettingsFolder, _exit;
    // A hidden window: it receives the icon's clicks and owns the menu.
    readonly HwndSource _window = new(new HwndSourceParameters("IslandX tray") { Width = 0, Height = 0, WindowStyle = 0 });
    readonly IntPtr _icon;
    long _lastKeySelect;

    public TrayIcon(IslandWindow island, Action openSettings, Action openSettingsFolder, Action exit)
    {
        _island = island;
        _openSettings = openSettings;
        _openSettingsFolder = openSettingsFolder;
        _exit = exit;
        _icon = LoadSmallIcon();
        _window.AddHook(WndProc);
        Add();
        _island.ContextMenuRequested += () =>
        {
            NativeMethods.GetCursorPos(out var p);
            ShowMenu(p.X, p.Y);
        };
    }

    public void ShowMessage(string title, string text, MessageKind kind = MessageKind.Info)
    {
        var data = Data(NIF_INFO);
        data.szInfoTitle = Limit(title, 63);
        data.szInfo = Limit(text, 255);
        data.dwInfoFlags = (uint)kind;
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    public void Dispose()
    {
        var data = Data(0);
        Shell_NotifyIcon(NIM_DELETE, ref data); // Otherwise a dead icon lingers until the mouse passes over it.
        DestroyIcon(_icon);
        _window.Dispose();
    }

    void Add()
    {
        var data = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        data.szTip = "IslandX";
        if (Shell_NotifyIcon(NIM_ADD, ref data))
        {
            data.uTimeoutOrVersion = 4; // NOTIFYICON_VERSION_4: selections, keyboard included, and WM_CONTEXTMENU.
            Shell_NotifyIcon(NIM_SETVERSION, ref data);
        }
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            switch ((int)(lParam.ToInt64() & 0xFFFF))
            {
                case NIN_SELECT:
                    Select();
                    break;
                case NIN_KEYSELECT:
                    // Enter sends it twice: one press, one action.
                    if (Environment.TickCount64 - _lastKeySelect > 300)
                    {
                        Select();
                    }
                    _lastKeySelect = Environment.TickCount64;
                    break;
                case WM_CONTEXTMENU:
                    long anchor = wParam.ToInt64();
                    ShowMenu((short)(anchor & 0xFFFF), (short)((anchor >> 16) & 0xFFFF));
                    break;
            }
            handled = true;
        }
        else if (msg == TaskbarCreated)
        {
            Add(); // Explorer restarted: the notification area starts empty.
        }
        return IntPtr.Zero;
    }

    void Select()
    {
        if (_island.IsUserHidden)
        {
            _island.SetUserHidden(false);
        }
        else
        {
            _island.ToggleExpanded();
        }
    }

    static void AppendMenu(IntPtr menu, uint flags, Command id, string? text) => AppendMenu(menu, flags, (nuint)id, text);

    void ShowMenu(int x, int y)
    {
        IntPtr menu = CreatePopupMenu();
        Command chosen;
        try
        {
            AppendMenu(menu, MF_STRING | (_island.IsVisible ? 0 : MF_GRAYED), Command.Toggle, _island.IsExpanded ? "Close island" : "Open island");
            AppendMenu(menu, MF_STRING, Command.Hide, _island.IsUserHidden ? "Show island" : "Hide island");
            if (_island.IsMoved)
            {
                AppendMenu(menu, MF_STRING, Command.Reset, "Reset position");
            }
            AppendMenu(menu, MF_SEPARATOR, Command.None, null);
            AppendMenu(menu, MF_STRING, Command.Settings, "Settings…");
            AppendMenu(menu, MF_STRING, Command.Folder, "Open settings folder");
            AppendMenu(menu, MF_SEPARATOR, Command.None, null);
            AppendMenu(menu, MF_STRING, Command.Exit, "Exit IslandX");

            // Windows closes a popup menu on a click elsewhere only while its owner is in front.
            IntPtr before = NativeMethods.GetForegroundWindow();
            NativeMethods.SetForegroundWindow(_window.Handle);
            chosen = (Command)TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON, x, y, _window.Handle, IntPtr.Zero);
            PostMessage(_window.Handle, 0, IntPtr.Zero, IntPtr.Zero); // WM_NULL, as Windows asks after TrackPopupMenu.
            // Give the keyboard back to the app that had it, unless a click elsewhere gave it to
            // another app; a command that opens a window takes it after.
            if (before != IntPtr.Zero && before != _window.Handle && NativeMethods.IsWindow(before)
                && IsOurs(NativeMethods.GetForegroundWindow()))
            {
                NativeMethods.SetForegroundWindow(before);
            }
        }
        finally
        {
            DestroyMenu(menu);
        }

        switch (chosen)
        {
            case Command.Toggle: _island.ToggleExpanded(); break;
            case Command.Hide: _island.SetUserHidden(!_island.IsUserHidden); break;
            case Command.Reset: _island.ResetPlace(); break;
            case Command.Settings: _openSettings(); break;
            case Command.Folder: _openSettingsFolder(); break;
            case Command.Exit: _exit(); break;
        }
    }

    static bool IsOurs(IntPtr hwnd) =>
        hwnd == IntPtr.Zero || (GetWindowThreadProcessId(hwnd, out uint pid) != 0 && pid == Environment.ProcessId);

    /// <summary>The icon file's image nearest the notification area's size (the smallest at least as big), as Windows' icon.</summary>
    static IntPtr LoadSmallIcon()
    {
        byte[] ico;
        using (var stream = Application.GetResourceStream(new Uri("pack://application:,,,/islandx.ico")).Stream)
        using (var memory = new MemoryStream())
        {
            stream.CopyTo(memory);
            ico = memory.ToArray();
        }
        int want = GetSystemMetrics(SM_CXSMICON);
        int count = BitConverter.ToUInt16(ico, 4);
        int best = -1, bestSize = 0;
        for (int i = 0; i < count; i++)
        {
            int entry = 6 + 16 * i;
            int size = ico[entry] == 0 ? 256 : ico[entry];
            if (best < 0 || (size >= want ? bestSize < want || size < bestSize : size > bestSize))
            {
                best = entry;
                bestSize = size;
            }
        }
        int length = BitConverter.ToInt32(ico, best + 8);
        int offset = BitConverter.ToInt32(ico, best + 12);
        return CreateIconFromResourceEx(ref ico[offset], (uint)length, true, 0x00030000, want, want, 0);
    }

    NOTIFYICONDATA Data(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = 1,
        uFlags = flags,
    };

    static string Limit(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    const uint NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    const uint MF_STRING = 0x0000, MF_GRAYED = 0x0001, MF_SEPARATOR = 0x0800;
    const uint TPM_RIGHTBUTTON = 0x0002, TPM_NONOTIFY = 0x0080, TPM_RETURNCMD = 0x0100;
    const int SM_CXSMICON = 49;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool AppendMenu(IntPtr menu, uint flags, nuint id, string? text);

    [DllImport("user32.dll")]
    static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr parameters);

    [DllImport("user32.dll")]
    static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll")]
    static extern IntPtr CreateIconFromResourceEx(ref byte bits, uint size, bool icon, uint version, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);
}
