using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Services;

/// <summary>
/// What is copied, for clipboard history and for the phone. Windows posts WM_CLIPBOARDUPDATE to the window
/// after <see cref="Start"/>; no polling. Copies that ask not to be recorded
/// are skipped: password managers mark them with
/// "ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore"
/// or "CanIncludeInClipboardHistory" = 0 (the rule Windows' own history follows).
/// </summary>
public static class ClipboardWatcher
{
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    const uint CF_UNICODETEXT = 13, CF_DIB = 8, CF_HDROP = 15;
    const uint GMEM_MOVEABLE = 0x0002, GMEM_ZEROINIT = 0x0040;

    static readonly uint Exclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    static readonly uint ViewerIgnore = RegisterClipboardFormat("Clipboard Viewer Ignore");
    static readonly uint CanIncludeInHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    static readonly uint CanGoToOtherDevices = RegisterClipboardFormat("CanUploadToCloudClipboard");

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
        if (!(files || text || picture) || !OpenUnlessPrivate(hwnd, out _))
        {
            return null; // Busy: skip this copy rather than wait.
        }
        try
        {
            if (files && ReadFiles() is { Count: > 0 } paths)
            {
                return new ClipboardCopy(null, paths, null);
            }
            if (text && ReadText() is { } s && !string.IsNullOrWhiteSpace(s))
            {
                return new ClipboardCopy(s, null, null, OnlyHere: IsOff(CanGoToOtherDevices));
            }
            return picture && ReadDib() is { } pixels ? new ClipboardCopy(null, null, pixels) : null;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// The copied text, for the phone. Null when files or something else was copied, or the copy is private:
    /// besides the marks above, "CanUploadToCloudClipboard" = 0 keeps a copy from the user's other devices.
    /// </summary>
    /// <param name="busy">Another app holds the clipboard: ask again in a moment.</param>
    public static string? ReadTextForPhone(IntPtr hwnd, out bool busy)
    {
        busy = false;
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT) || !OpenUnlessPrivate(hwnd, out busy))
        {
            return null;
        }
        try
        {
            return IsClipboardFormatAvailable(CF_HDROP) || IsOff(CanGoToOtherDevices)
                ? null
                : ReadText(2 * PhoneLink.MaxText); // All that can go: its line ends get half as long on the way.
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// Puts a text on the clipboard; false while another app holds it. In one step: WPF's Clipboard takes two, and when
    /// a clipboard manager or Windows' own history reads in between, both wait for each other and the copy can fail.
    /// </summary>
    /// <param name="secret">Marked as private, as password managers do: no clipboard history keeps it, and it stays on this PC.</param>
    public static bool WriteText(IntPtr hwnd, string text, bool secret = false)
    {
        if (!OpenClipboard(hwnd))
        {
            return false;
        }
        IntPtr data = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (nuint)(text.Length + 1) * sizeof(char)); // It ends with a zero.
        try
        {
            IntPtr p = GlobalLock(data);
            if (p == IntPtr.Zero)
            {
                return false;
            }
            Marshal.Copy(text.ToCharArray(), 0, p, text.Length);
            GlobalUnlock(data);
            if (!EmptyClipboard() || SetClipboardData(CF_UNICODETEXT, data) == IntPtr.Zero)
            {
                return false;
            }
            data = IntPtr.Zero; // Windows' own now.
            if (secret)
            {
                foreach (uint mark in (uint[])[Exclude, CanIncludeInHistory, CanGoToOtherDevices])
                {
                    IntPtr zero = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, sizeof(uint)); // The last two say no with a 0.
                    if (SetClipboardData(mark, zero) == IntPtr.Zero)
                    {
                        GlobalFree(zero);
                    }
                }
            }
            return true;
        }
        finally
        {
            CloseClipboard();
            GlobalFree(data);
        }
    }

    /// <summary>Opens the clipboard to read it (close it after), unless the copy asks not to be recorded or another app holds it.</summary>
    static bool OpenUnlessPrivate(IntPtr hwnd, out bool busy)
    {
        busy = !OpenClipboard(hwnd);
        if (busy)
        {
            return false;
        }
        // Not before it is open: until then another app can still put a password there.
        if (IsClipboardFormatAvailable(Exclude) || IsClipboardFormatAvailable(ViewerIgnore) || IsOff(CanIncludeInHistory))
        {
            CloseClipboard();
            return false;
        }
        return true;
    }

    /// <summary>With the clipboard open: the copy has this mark, and it says 0.</summary>
    static bool IsOff(uint mark) => IsClipboardFormatAvailable(mark) && ReadDword(mark) == 0;

    static string? ReadText(int max = 1_000_000)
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
            int chars = (int)Math.Min((long)GlobalSize(data) / 2, max);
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

    [DllImport("user32.dll")]
    static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    static extern IntPtr SetClipboardData(uint format, IntPtr mem);

    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalFree(IntPtr mem);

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
/// <param name="OnlyHere">The app it was copied in keeps it from the user's other devices.</param>
public sealed record ClipboardCopy(string? Text, IReadOnlyList<string>? Files, BgraPixels? Picture, bool OnlyHere = false);
