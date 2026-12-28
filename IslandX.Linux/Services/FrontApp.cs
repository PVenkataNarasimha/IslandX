using System.Text.RegularExpressions;
using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>The app in front: its desktop id ("firefox_firefox.desktop"), its name and its window's title. Empty: none.</summary>
readonly record struct Front(string Id, string Name, string Title);

/// <summary>
/// Which app is in front, from IslandX's small GNOME Shell extension (packaging/linux/gnome-extension): Wayland
/// lets only the shell see that. The extension says only that, on this PC's session bus; window titles only
/// while <see cref="Titles"/> asks for them.
/// </summary>
sealed partial class FrontApp(Machine machine)
{
    readonly Bus _bus = machine.Session;
    public const string Uuid = "front-app@islandx";
    const string Shell = "org.gnome.Shell", Path = "/io/github/IslandX/FrontApp", Interface = "io.github.IslandX.FrontApp";
    const string Installed = "/usr/share/gnome-shell/extensions/" + Uuid;
    const string ShellSettings = "org.gnome.shell", EnabledKey = "enabled-extensions";

    /// <summary>What the extension is doing, for the Screen time page.</summary>
    public enum State { Working, Off, NeedsLogin, OldGnome, NotGnome }

    bool _watching;

    /// <summary>Another app came to the front, or its title changed.</summary>
    public event Action<Front>? Changed;

    public Front Current { get; private set; }

    /// <summary>Window titles, to tell websites apart: off unless asked for. Applied at the next <see cref="StartAsync"/>.</summary>
    public bool Titles { get; set; }

    /// <summary>True when the extension answered; then <see cref="Changed"/> follows from now on.</summary>
    public async Task<bool> StartAsync()
    {
        try
        {
            if (!_watching)
            {
                // Only from the shell: another program can't tell IslandX that something else is in front.
                await _bus.WatchAsync(new MatchRule { Type = MessageType.Signal, Sender = Shell, Interface = Interface, Member = "Changed", Path = Path }, ReadFront, front =>
                {
                    Current = front;
                    Changed?.Invoke(front);
                });
                _watching = true;
            }
            await _bus.CallAsync(Shell, Path, Interface, "WatchTitles", "b", (ref MessageWriter w) => w.WriteBool(Titles));
            Current = await _bus.CallAsync(Shell, Path, Interface, "Get", ReadFront);
            Changed?.Invoke(Current);
            return true;
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            return false;
        }
    }

    static Front ReadFront(Reader r) => new(r.ReadString(), r.ReadString(), r.ReadString());

    /// <summary>Whether the extension answers, and if not, why.</summary>
    public async Task<State> ReadStateAsync()
    {
        if (await StartAsync())
        {
            return State.Working;
        }
        var version = await Command.RunAsync("gnome-shell", "--version");
        if (version.Error is not null)
        {
            return State.NotGnome;
        }
        // The extension is written as GNOME 45 and later load them (Ubuntu 23.10 and later).
        if (VersionNumber().Match(version.Output) is { Success: true } m && int.Parse(m.Groups[1].Value) < 45)
        {
            return State.OldGnome;
        }
        // On, but not running: GNOME finds a newly installed extension only at the next login.
        return (await EnabledAsync())?.Contains(Uuid) == true ? State.NeedsLogin : State.Off;
    }

    /// <summary>
    /// Turns the extension on. The .deb installs it for everyone; a build run from its folder copies it into
    /// the user's own extensions first. One GNOME doesn't know yet is put in its list, so it starts at the next
    /// login. Null when it worked, else why not.
    /// </summary>
    public async Task<string?> EnableAsync()
    {
        string user = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "gnome-shell", "extensions", Uuid);
        if (!Directory.Exists(Installed) && !Directory.Exists(user))
        {
            string source = System.IO.Path.Combine(AppContext.BaseDirectory, "gnome-extension", Uuid);
            if (!Directory.Exists(source))
            {
                return "The extension isn't installed. Install IslandX's .deb again.";
            }
            try
            {
                Directory.CreateDirectory(user);
                foreach (string file in Directory.GetFiles(source))
                {
                    File.Copy(file, System.IO.Path.Combine(user, System.IO.Path.GetFileName(file)), overwrite: true);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return e.Message;
            }
        }
        if ((await Command.RunAsync("gnome-extensions", "enable", Uuid)).Error is null)
        {
            return null;
        }
        if (await EnabledAsync() is not { } on)
        {
            return "GNOME's list of extensions can't be read.";
        }
        if (on.Contains(Uuid))
        {
            return null;
        }
        string list = $"[{string.Join(", ", on.Append(Uuid).Select(u => $"'{u}'"))}]";
        return (await Command.RunAsync("gsettings", "set", ShellSettings, EnabledKey, list)).Error;
    }

    /// <summary>The extensions GNOME starts at login; null when its settings can't be read.</summary>
    static async Task<List<string>?> EnabledAsync()
    {
        var r = await Command.RunAsync("gsettings", "get", ShellSettings, EnabledKey);
        return r.Error is null ? [.. Quoted().Matches(r.Output).Select(m => m.Groups[1].Value)] : null; // "['a@b', 'c@d']", or "@as []".
    }

    [GeneratedRegex(@"GNOME Shell (\d+)")]
    private static partial Regex VersionNumber();

    [GeneratedRegex("'([^']*)'")]
    private static partial Regex Quoted();
}
