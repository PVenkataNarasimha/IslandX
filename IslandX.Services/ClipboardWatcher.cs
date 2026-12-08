using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>
/// Clipboard history source. Windows posts WM_CLIPBOARDUPDATE to the window
/// after <see cref="Start"/>; no polling. Copies that ask not to be recorded
/// are skipped: password managers mark them with
/// "ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore"
/// or "CanIncludeInClipboardHistory" = 0 (the rule Windows' own history follows).
/// </summary>
public static class ClipboardWatcher
{
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    const uint CF_UNICODETEXT = 13;

    static readonly uint Exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    static readonly uint ViewerIgnore = RegisterClipboardFormat("Clipboard Viewer Ignore");
    static readonly uint CanIncludeInHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");

    public static bool Start(IntPtr hwnd) => AddClipboardFormatListener(hwnd);

    public static void Stop(IntPtr hwnd) => RemoveClipboardFormatListener(hwnd);

    /// <summary>The copied text, or null when there is none, it is private, or the clipboard is busy.</summary>
    public static string? ReadText(IntPtr hwnd)
    {
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT)
            || IsClipboardFormatAvailable(Exclude)
            || IsClipboardFormatAvailable(ViewerIgnore))
        {
            return null;
        }
        if (!OpenClipboard(hwnd))
        {
            return null; // Another app holds it; skip this copy rather than wait.
        }
        try
        {
            if (IsClipboardFormatAvailable(CanIncludeInHistory) && ReadDword(CanIncludeInHistory) == 0)
            {
                return null;
            }
            IntPtr data = GetClipboardData(CF_UNICODETEXT);
            IntPtr text = data == IntPtr.Zero ? IntPtr.Zero : GlobalLock(data);
            if (text == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                // Bounded by the allocation size: the data isn't guaranteed to end with a zero.
                int chars = (int)Math.Min((long)GlobalSize(data) / 2, 1_000_000);
                string s = Marshal.PtrToStringUni(text, chars);
                int end = s.IndexOf('\0');
                return end >= 0 ? s[..end] : s;
            }
            finally
            {
                GlobalUnlock(data);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// What was copied, by format only: "Files", "Image" or "Text" (text is not read here).
    /// Null when nothing usable or a private copy (password managers).
    /// </summary>
    public static string? Kind()
    {
        if (IsClipboardFormatAvailable(Exclude) || IsClipboardFormatAvailable(ViewerIgnore))
        {
            return null;
        }
        if (IsClipboardFormatAvailable(15)) // CF_HDROP
        {
            return "Files";
        }
        if (IsClipboardFormatAvailable(8) || IsClipboardFormatAvailable(17) || IsClipboardFormatAvailable(2)) // DIB, DIBV5, BITMAP
        {
            return "Image";
        }
        return IsClipboardFormatAvailable(CF_UNICODETEXT) ? "Text" : null;
    }

    static int? ReadDword(uint format)
    {
        IntPtr data = GetClipboardData(format);
        if (data == IntPtr.Zero || (long)GlobalSize(data) < 4)
        {
            return null;
        }
        IntPtr p = GlobalLock(data);
        if (p == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            return Marshal.ReadInt32(p);
        }
        finally
        {
            GlobalUnlock(data);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterClipboardFormat(string name);

    [DllImport("user32.dll")]
    static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll")]
    static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    static extern IntPtr GetClipboardData(uint format);

    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalLock(IntPtr mem);

    [DllImport("kernel32.dll")]
    static extern bool GlobalUnlock(IntPtr mem);

    [DllImport("kernel32.dll")]
    static extern UIntPtr GlobalSize(IntPtr mem);
}
