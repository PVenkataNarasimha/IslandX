using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// Keyboard shortcuts that work everywhere. Wayland lets no app listen to the keyboard, so they are GNOME's own
/// custom shortcuts, each running "islandx [action]"; GNOME's settings are where they are kept.
/// </summary>
static class DesktopShortcuts
{
    const string Schema = "org.gnome.settings-daemon.plugins.media-keys", Key = "custom-keybindings";
    const string Folder = "/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/islandx-";

    public static IReadOnlyList<ShortcutAction> Actions => IslandActions.All;

    public const string Hint = "Click one, then press the keys: Ctrl, Alt or Super with a letter, a digit, Space or F1 to F12. They are added to Ubuntu's own shortcuts; keys that Ubuntu uses already don't arrive here.";

    /// <summary>A shortcut's keys as the user knows them.</summary>
    public static string Shown(string keys) => keys.Replace("Win+", "Super+");

    /// <summary>GNOME runs "islandx [action]", which <see cref="Remote"/> passes on: nothing more to listen to.</summary>
    public static void Listen(Action<string> run) { }

    static string PathOf(string action) => $"{Folder}{action.Replace('.', '-')}/";

    static string At(string action) => $"{Schema}.custom-keybinding:{PathOf(action)}";

    /// <summary>The keys of each action that has some, as GNOME has them. Null when this desktop isn't GNOME.</summary>
    public static async Task<Dictionary<string, string>?> ReadAsync()
    {
        var list = await Command.RunAsync("gsettings", "get", Schema, Key);
        if (list.Error is not null)
        {
            return null;
        }
        var paths = GnomeKeys.Texts(list.Output);
        var keys = new Dictionary<string, string>();
        foreach (var action in Actions.Where(a => paths.Contains(PathOf(a.Id))))
        {
            string text = GnomeKeys.Texts((await Command.RunAsync("gsettings", "get", At(action.Id), "binding")).Output).FirstOrDefault("");
            if (text.Length > 0)
            {
                keys[action.Id] = GnomeKeys.ToHotkey(text)?.ToString() ?? text;
            }
        }
        return keys;
    }

    /// <summary>Gives an action its keys, or none. Null when it worked, else why not.</summary>
    public static async Task<string?> SetAsync(ShortcutAction action, Hotkey? keys)
    {
        var list = await Command.RunAsync("gsettings", "get", Schema, Key);
        if (list.Error is { } error)
        {
            return error;
        }
        string path = PathOf(action.Id);
        var others = GnomeKeys.Texts(list.Output).Where(p => p != path).ToList();
        if (keys is not { } hotkey)
        {
            string? failed = (await Command.RunAsync("gsettings", "set", Schema, Key, GnomeKeys.List(others))).Error;
            return failed ?? (await Command.RunAsync("gsettings", "reset-recursively", At(action.Id))).Error;
        }
        // The list last: GNOME reads a shortcut when it appears there.
        foreach (var (name, value) in new[]
        {
            ("name", $"IslandX: {action.Name}"), ("command", $"{Autostart.StartCommand} {action.Id}"), ("binding", GnomeKeys.FromHotkey(hotkey)),
        })
        {
            if ((await Command.RunAsync("gsettings", "set", At(action.Id), name, GnomeKeys.Quote(value))).Error is { } failed)
            {
                return failed;
            }
        }
        return (await Command.RunAsync("gsettings", "set", Schema, Key, GnomeKeys.List([.. others, path]))).Error;
    }
}
