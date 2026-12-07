namespace IslandX.Core;

/// <summary>Values match the Win32 MOD_ flags used by RegisterHotKey.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// A global keyboard shortcut such as "Ctrl+Alt+I": at least one modifier
/// plus a letter, digit, Space or F1-F24. Ported from the C++ version.
/// </summary>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, int VirtualKey)
{
    const int VkSpace = 0x20, VkF1 = 0x70;

    /// <summary>Empty or invalid text gives false (the shortcut is off).</summary>
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        var mods = HotkeyModifiers.None;
        int vk = 0;
        foreach (string raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string t = raw.ToLowerInvariant();
            switch (t)
            {
                case "ctrl" or "control": mods |= HotkeyModifiers.Control; break;
                case "alt": mods |= HotkeyModifiers.Alt; break;
                case "shift": mods |= HotkeyModifiers.Shift; break;
                case "win" or "windows": mods |= HotkeyModifiers.Win; break;
                default:
                    int key = KeyFromName(t);
                    if (key == 0 || vk != 0)
                    {
                        return false; // Unknown key, or two keys.
                    }
                    vk = key;
                    break;
            }
        }
        if (vk == 0 || mods == HotkeyModifiers.None)
        {
            return false;
        }
        hotkey = new Hotkey(mods, vk);
        return true;
    }

    /// <summary>The key's name for a supported virtual-key code, or null.</summary>
    public static string? KeyName(int vk) => vk switch
    {
        VkSpace => "Space",
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)vk).ToString(),
        >= VkF1 and < VkF1 + 24 => $"F{vk - VkF1 + 1}",
        _ => null,
    };

    /// <summary>Canonical text: "Ctrl+Alt+Shift+Win+Key".</summary>
    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(KeyName(VirtualKey) ?? "?");
        return string.Join('+', parts);
    }

    static int KeyFromName(string t)
    {
        if (t == "space") return VkSpace;
        if (t.Length == 1 && char.IsAsciiLetterOrDigit(t[0])) return char.ToUpperInvariant(t[0]);
        if (t.Length >= 2 && t[0] == 'f' && int.TryParse(t.AsSpan(1), out int n) && n is >= 1 and <= 24) return VkF1 + n - 1;
        return 0;
    }
}
