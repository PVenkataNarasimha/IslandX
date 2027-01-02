using System.Runtime.InteropServices;
using System.Windows;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Reads the text selected in the app in front, for the quick-note shortcut. First through accessibility
/// (UI Automation): no keys are sent and the clipboard isn't touched. If that finds nothing, by copying
/// (Ctrl+C) and putting the clipboard back, except in terminals, where Ctrl+C stops the running program,
/// and in code editors, which copy the whole line when nothing is selected. A password field is neither
/// read nor copied.
/// </summary>
static class SelectedText
{
    public const int MaxLength = 10_000;

    static readonly HashSet<string> NoCopy = new(StringComparer.OrdinalIgnoreCase)
    {
        // Terminals: Ctrl+C interrupts.
        "windowsterminal.exe", "wt.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe", "openconsole.exe",
        "mintty.exe", "alacritty.exe", "wezterm-gui.exe", "putty.exe", "kitty.exe", "hyper.exe", "tabby.exe", "warp.exe",
        "wsl.exe", "bash.exe", "ubuntu.exe",
        // Editors that copy the line under the caret when nothing is selected.
        "code.exe", "code - insiders.exe", "cursor.exe", "windsurf.exe", "devenv.exe", "sublime_text.exe", "idea64.exe",
        "pycharm64.exe", "rider64.exe", "webstorm64.exe", "clion64.exe", "goland64.exe", "phpstorm64.exe", "rubymine64.exe",
        "datagrip64.exe", "studio64.exe",
    };

    /// <summary>
    /// Clipboard formats that can be read and put back exactly: text, formatted text and the browser's own
    /// notes. With anything else there (a picture, files, a spreadsheet's cells) the copy isn't tried, since
    /// putting the clipboard back would lose it.
    /// </summary>
    static readonly HashSet<string> Restorable = new(StringComparer.Ordinal)
    {
        DataFormats.UnicodeText, DataFormats.Text, DataFormats.OemText, DataFormats.Locale, DataFormats.Html, DataFormats.Rtf,
        "Chromium internal source URL", "Chromium internal source RFH token", "Chromium Web Custom MIME Data Format",
    };

    static bool _warm;

    /// <summary>
    /// Loads UI Automation in the background once: its first use in a process takes about a second,
    /// which would otherwise delay the first quick note (or run past the wait and miss the selection).
    /// </summary>
    public static void WarmUp()
    {
        if (_warm)
        {
            return;
        }
        _warm = true;
        Task.Run(() =>
        {
            try
            {
                _ = UiAutomation.Start().GetRootElement()?.GetCurrentPropertyValue(UiAutomation.ClassName);
            }
            catch (Exception e) when (e is InvalidOperationException or InvalidCastException or COMException)
            {
                // It loads again on first use.
            }
        });
    }

    public static async Task<string> ReadAsync(IslandWindow owner)
    {
        IntPtr fg = ForegroundWatcher.Foreground();
        if (fg == IntPtr.Zero || ForegroundWatcher.IsOwnWindow(fg) || ForegroundWatcher.IsShellWindow(fg))
        {
            return "";
        }
        (string text, bool skipCopy) = ("", false);
        try
        {
            (text, skipCopy) = await Task.Run(FromAutomation).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (TimeoutException)
        {
            skipCopy = true; // An app that doesn't answer: don't send it keys either.
        }
        text = Clean(text);
        if (text.Length > 0 || skipCopy || NoCopy.Contains(ForegroundWatcher.ProcessName(fg))
            || ForegroundWatcher.ClassName(fg) is "ConsoleWindowClass" or "CASCADIA_HOSTING_WINDOW_CLASS" or "PseudoConsoleWindow")
        {
            return text;
        }
        return Clean(await ByCopyAsync(owner, fg));
    }

    /// <summary>The focused element's selected text, and whether Ctrl+C must not be sent to it (a terminal or a password field).</summary>
    static (string Text, bool SkipCopy) FromAutomation()
    {
        try
        {
            if (UiAutomation.Start().GetFocusedElement() is not { } element)
            {
                return ("", false);
            }
            if (element.GetCurrentPropertyValue(UiAutomation.IsPassword) is true)
            {
                return ("", true);
            }
            string cls = element.GetCurrentPropertyValue(UiAutomation.ClassName) as string ?? "";
            bool terminal = cls.Contains("xterm", StringComparison.OrdinalIgnoreCase) || cls.Contains("Terminal", StringComparison.OrdinalIgnoreCase);
            if (element.GetCurrentPattern(UiAutomation.TextPattern) is UiAutomation.ITextPattern text && text.GetSelection() is { } ranges)
            {
                var parts = Enumerable.Range(0, ranges.GetLength()).Select(i => ranges.GetElement(i).GetText(MaxLength) ?? "").Where(t => t.Length > 0);
                return (string.Join("\n", parts), terminal);
            }
            return ("", terminal);
        }
        catch (Exception)
        {
            // UI Automation runs code of the app in front, whatever it is. A failure there, of any type (a provider
            // answering E_NOTIMPL arrives as NotImplementedException), means no text, never a closed IslandX.
            return ("", false);
        }
    }

    static async Task<string> ByCopyAsync(IslandWindow owner, IntPtr fg)
    {
        // Wait until the shortcut's keys are let go, or Ctrl+C would arrive as Ctrl+Alt+C.
        for (int i = 0; i < 50 && AnyKeyDown(); i++)
        {
            await Task.Delay(15);
        }
        if (AnyKeyDown() || ForegroundWatcher.Foreground() != fg)
        {
            return "";
        }
        DataObject? previous;
        try
        {
            previous = Snapshot();
            if (previous is null)
            {
                return ""; // Something that couldn't be put back.
            }
        }
        catch (Exception)
        {
            // The clipboard is busy, or the app that filled it failed to hand its data over. Its data object is that
            // app's code and can fail in any way (E_NOTIMPL arrives as NotImplementedException). What can't be read
            // can't be put back: no copy.
            return "";
        }

        uint before = NativeMethods.GetClipboardSequenceNumber();
        owner.IgnoreClipboardFor(TimeSpan.FromSeconds(2));
        var keys = new[]
        {
            NativeMethods.KeyInput(NativeMethods.VK_CONTROL, up: false), NativeMethods.KeyInput(NativeMethods.VK_C, up: false),
            NativeMethods.KeyInput(NativeMethods.VK_C, up: true), NativeMethods.KeyInput(NativeMethods.VK_CONTROL, up: true),
        };
        NativeMethods.SendInput((uint)keys.Length, keys, Marshal.SizeOf<NativeMethods.INPUT>());
        for (int i = 0; i < 25 && NativeMethods.GetClipboardSequenceNumber() == before; i++)
        {
            await Task.Delay(20);
        }
        if (NativeMethods.GetClipboardSequenceNumber() == before)
        {
            return ""; // Nothing was selected.
        }
        await Task.Delay(40); // Some apps add their formats one after another.
        string copied = "";
        try
        {
            copied = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        }
        catch (Exception)
        {
            // Busy, or the copying app's own failure, of any type as above: no text. The clipboard still goes back.
        }
        try
        {
            owner.IgnoreClipboardFor(TimeSpan.FromSeconds(2));
            if (previous.GetFormats(autoConvert: false).Length == 0)
            {
                Clipboard.Clear(); // It was empty.
            }
            else
            {
                Clipboard.SetDataObject(previous, copy: true); // As it was, every format.
            }
        }
        catch (ExternalException)
        {
            // The clipboard is busy: keep what was read.
        }
        return copied;
    }

    /// <summary>A copy of what the clipboard holds (empty if nothing), or null if it holds something that can't be put back.</summary>
    static DataObject? Snapshot()
    {
        var saved = new DataObject();
        if (NativeMethods.CountClipboardFormats() == 0 || Clipboard.GetDataObject() is not { } data)
        {
            return saved;
        }
        string[] formats = data.GetFormats(autoConvert: false);
        if (formats.Length == 0 || !formats.All(Restorable.Contains))
        {
            return null;
        }
        foreach (string format in formats)
        {
            if (data.GetData(format, autoConvert: false) is { } value)
            {
                saved.SetData(format, value, autoConvert: false);
            }
        }
        return saved;
    }

    static bool AnyKeyDown()
    {
        for (int vk = 0x08; vk <= 0xFE; vk++)
        {
            if ((NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                return true;
            }
        }
        return false;
    }

    static string Clean(string text)
    {
        text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return text.Length > MaxLength ? text[..MaxLength] : text;
    }
}
