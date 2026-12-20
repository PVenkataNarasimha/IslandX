using System.IO.Pipes;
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

    /// <summary>The shared actions, with the two that Windows keeps apart; not those the Ubuntu app has nothing for.</summary>
    public static readonly IReadOnlyList<ShortcutAction> Actions =
    [
        new("open", "Open or close the island", "Island"),
        new("capture", "New note, with the selected text", "Island"),
        new("hide", "Hide or show the island", "Island"),
        .. Shortcuts.All.Where(a => a.Id is not ("page.screentime" or "message.flash"))
            .Select(a => a.Id.StartsWith(Shortcuts.PagePrefix, StringComparison.Ordinal) ? a with { Name = $"{a.Name} page" } : a),
    ];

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

/// <summary>"islandx [action]" tells the running IslandX what to do, through a pipe only this user can open.</summary>
static class Remote
{
    static string PipeName => $"islandx-{Environment.UserName}";

    /// <summary>False when the running one didn't listen.</summary>
    public static bool Send(string action)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe);
            writer.Write(action);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Runs <paramref name="act"/> with every action sent, until cancelled. On the thread it is called from.</summary>
    public static async Task ListenAsync(Action<string> act, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                var text = new byte[64]; // No action is longer.
                int length = await pipe.ReadAtLeastAsync(text, text.Length, throwOnEndOfStream: false, stop).AsTask().WaitAsync(TimeSpan.FromSeconds(2), stop);
                act(System.Text.Encoding.UTF8.GetString(text, 0, length));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"IslandX: a shortcut didn't arrive ({e.Message}).");
                await Task.Delay(1000, CancellationToken.None);
            }
        }
    }
}
