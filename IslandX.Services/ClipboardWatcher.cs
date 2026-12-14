using System.Runtime.InteropServices;
using IslandX.Core;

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
    const uint CF_UNICODETEXT = 13, CF_DIB = 8, CF_HDROP = 15;

    static readonly uint Exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    static readonly uint ViewerIgnore = RegisterClipboardFormat("Clipboard Viewer Ignore");
    static readonly uint CanIncludeInHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");

    public static bool Start(IntPtr hwnd) => AddClipboardFormatListener(hwnd);

    public static void Stop(IntPtr hwnd) => RemoveClipboardFormatListener(hwnd);

    /// <summary>
    /// What was copied, for clipboard history: files first, then text, then a picture (an app that
    /// copies text and a picture of it, such as Excel, gives text, as before pictures were kept).
    /// Null when there is nothing of these, the copy is private, or the clipboard is busy.
    /// </summary>
    public static ClipboardCopy? Read(IntPtr hwnd)
    {
        bool files = IsClipboardFormatAvailable(CF_HDROP);
        bool text = IsClipboardFormatAvailable(CF_UNICODETEXT);
        bool picture = IsClipboardFormatAvailable(CF_DIB);
        if (!(files || text || picture)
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
            if (files && ReadFiles() is { Count: > 0 } paths)
            {
                return new ClipboardCopy(null, paths, null);
            }
            if (text && ReadText() is { } s && !string.IsNullOrWhiteSpace(s))
            {
                return new ClipboardCopy(s, null, null);
            }
            return picture && ReadDib() is { } pixels ? new ClipboardCopy(null, null, pixels) : null;
        }
        finally
        {
            CloseClipboard();
        }
    }

    static string? ReadText()
    {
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

    /// <summary>The paths of copied files (Explorer's copy), at most <see cref="ClipboardHistory.MaxFiles"/>.</summary>
    static List<string>? ReadFiles()
    {
        IntPtr drop = GetClipboardData(CF_HDROP);
        if (drop == IntPtr.Zero)
        {
            return null;
        }
        uint count = Math.Min(DragQueryFile(drop, uint.MaxValue, null, 0), ClipboardHistory.MaxFiles);
        var paths = new List<string>((int)count);
        for (uint i = 0; i < count; i++)
        {
            uint length = DragQueryFile(drop, i, null, 0);
            if (length == 0 || length > 32_767)
            {
                continue;
            }
            var buffer = new char[length + 1];
            if (DragQueryFile(drop, i, buffer, (uint)buffer.Length) > 0)
            {
                paths.Add(new string(buffer, 0, (int)length));
            }
        }
        return paths;
    }

    /// <summary>A copied picture's pixels, or null for a kind IslandX doesn't read (see <see cref="ClipboardDib"/>).</summary>
    static BgraPixels? ReadDib()
    {
        IntPtr data = GetClipboardData(CF_DIB);
        long size = data == IntPtr.Zero ? 0 : (long)GlobalSize(data);
        if (size < 40 || size > ClipboardDib.MaxPixels * 4 + 4096)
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
            var bytes = new byte[size];
            Marshal.Copy(p, bytes, 0, bytes.Length);
            return ClipboardDib.ToBgra(bytes);
        }
        finally
        {
            GlobalUnlock(data);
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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint DragQueryFile(IntPtr drop, uint index, [Out] char[]? file, uint length);
}

/// <summary>A copy read for clipboard history: one of <see cref="Text"/>, <see cref="Files"/> or <see cref="Picture"/>.</summary>
public sealed record ClipboardCopy(string? Text, IReadOnlyList<string>? Files, BgraPixels? Picture);
