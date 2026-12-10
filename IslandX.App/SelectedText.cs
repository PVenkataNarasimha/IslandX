using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using IslandX.Services;

namespace IslandX.App;

/// <summary>
/// Reads the text selected in the app in front, for the quick-note shortcut. First through accessibility
/// (UI Automation): no keys are sent and the clipboard isn't touched. If that finds nothing, by copying
/// (Ctrl+C) and putting the clipboard back, except in terminals, where Ctrl+C stops the running program,
/// and in code editors, which copy the whole line when nothing is selected.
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
                _ = AutomationElement.RootElement.Current.ClassName;
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException)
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
        (string text, bool terminal) = ("", false);
        try
        {
            (text, terminal) = await Task.Run(FromAutomation).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (TimeoutException)
        {
            terminal = true; // An app that doesn't answer: don't send it keys either.
        }
        text = Clean(text);
        if (text.Length > 0 || terminal || NoCopy.Contains(ForegroundWatcher.ProcessName(fg))
            || ForegroundWatcher.ClassName(fg) is "ConsoleWindowClass" or "CASCADIA_HOSTING_WINDOW_CLASS" or "PseudoConsoleWindow")
        {
            return text;
        }
        return Clean(await ByCopyAsync(owner, fg));
    }

    static (string Text, bool Terminal) FromAutomation()
    {
        try
        {
            var element = AutomationElement.FocusedElement;
            if (element is null)
            {
                return ("", false);
            }
            string cls = element.Current.ClassName ?? "";
            bool terminal = cls.Contains("xterm", StringComparison.OrdinalIgnoreCase) || cls.Contains("Terminal", StringComparison.OrdinalIgnoreCase);
            if (element.TryGetCurrentPattern(TextPattern.Pattern, out object pattern) && pattern is TextPattern text)
            {
                var parts = text.GetSelection().Select(r => r.GetText(MaxLength)).Where(t => t.Length > 0);
                return (string.Join("\n", parts), terminal);
            }
            return ("", terminal);
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException or ArgumentException or UnauthorizedAccessException)
        {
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
        string? previous;
        try
        {
            if (Clipboard.ContainsText())
            {
                previous = Clipboard.GetText();
            }
            else if (NativeMethods.CountClipboardFormats() == 0)
            {
                previous = null;
            }
            else
            {
                return ""; // A picture or files: copying over them couldn't be undone.
            }
        }
        catch (ExternalException)
        {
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
            owner.IgnoreClipboardFor(TimeSpan.FromSeconds(2));
            if (previous is null)
            {
                Clipboard.Clear();
            }
            else
            {
                Clipboard.SetText(previous); // As it was.
            }
        }
        catch (ExternalException)
        {
            // The clipboard is busy: keep what was read.
        }
        return copied;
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
