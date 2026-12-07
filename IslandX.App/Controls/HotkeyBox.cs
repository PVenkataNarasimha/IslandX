using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using IslandX.Core;

namespace IslandX.App.Controls;

/// <summary>
/// Records a keyboard shortcut: focus it and press the keys. Backspace or
/// Delete turns the shortcut off. Only shortcuts Windows can register as
/// global hotkeys are accepted (a modifier plus a letter, digit, Space or F-key).
/// </summary>
public sealed class HotkeyBox : TextBox
{
    public HotkeyBox()
    {
        // Implicit styles apply only to the exact type: borrow TextBox's (Fluent) style.
        SetResourceReference(StyleProperty, typeof(TextBox));
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsUndoEnabled = false;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key; // Alt combinations arrive as Key.System.
        if (key == Key.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            return; // Keep keyboard navigation working.
        }
        e.Handled = true;
        if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
        {
            Text = "";
            return;
        }
        int vk = KeyInterop.VirtualKeyFromKey(key);
        var mods = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;
        if (mods != HotkeyModifiers.None && Hotkey.KeyName(vk) is not null)
        {
            Text = new Hotkey(mods, vk).ToString();
        }
        // Otherwise: a modifier on its own (still being held) or an unsupported key; wait.
    }
}

/// <summary>Shows a list of names one per line, and reads it back.</summary>
public sealed class LinesConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is IEnumerable<string> lines ? string.Join(Environment.NewLine, lines) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        ((value as string) ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
