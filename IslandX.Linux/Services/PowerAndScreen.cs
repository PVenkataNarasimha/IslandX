using IslandX.Core;
using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>Ubuntu's power modes (Power Saver, Balanced, Performance), through power-profiles-daemon.</summary>
/// <param name="bus">The system bus.</param>
sealed class PowerModes(Bus bus)
{
    // The service has a new name since 2024; Ubuntu 22.04 knows only the second.
    static readonly (string Service, string Path)[] Names =
        [("org.freedesktop.UPower.PowerProfiles", "/org/freedesktop/UPower/PowerProfiles"), ("net.hadess.PowerProfiles", "/net/hadess/PowerProfiles")];

    (string Service, string Path) _at = Names[0];

    /// <summary>Another mode was chosen, here or elsewhere.</summary>
    public event Action? Changed;

    public async Task WatchAsync()
    {
        foreach (var (_, path) in Names)
        {
            await bus.WatchAsync(Bus.Changes(path), () => Changed?.Invoke());
        }
    }

    /// <summary>The current mode and those this PC has, as the service names them. Null without the service.</summary>
    public async Task<(string Current, IReadOnlyList<string> All)?> ReadAsync()
    {
        foreach (var at in Names)
        {
            try
            {
                string current = (await bus.GetAsync(at.Service, at.Path, at.Service, "ActiveProfile")).GetString();
                var all = await bus.GetAsync(at.Service, at.Path, at.Service, "Profiles");
                _at = at;
                return (current, [.. Enumerable.Range(0, all.Count).Select(i => all.GetItem(i).GetDictionary<string, VariantValue>()["Profile"].GetString())]);
            }
            catch (Exception e) when (Bus.IsRefusal(e))
            {
                // The other name, or none.
            }
        }
        return null;
    }

    /// <summary>Null when it worked, else why not.</summary>
    public Task<string?> SetAsync(string mode) => bus.SetAsync(_at.Service, _at.Path, _at.Service, "ActiveProfile", mode);
}

/// <summary>The built-in screen's brightness. Reading it is a file; setting it goes through systemd, which lets the signed-in user.</summary>
/// <param name="bus">The system bus.</param>
sealed class Backlight(Bus bus) : IDisposable
{
    FileSystemWatcher? _watcher;
    int? _wanted;
    bool _setting;
    DateTime _setAt;

    /// <summary>Null on a PC without a built-in screen.</summary>
    public int? Percent { get; private set; } = LinuxBacklight.Read(LinuxBacklight.Folder)?.Percent;

    /// <summary>Something else changed it: the keys, or Ubuntu's own slider.</summary>
    public event Action? Changed;

    /// <summary>Linux tells about a new level as a change of its file.</summary>
    public void Watch()
    {
        if (LinuxBacklight.Read(LinuxBacklight.Folder) is not { } screen)
        {
            return;
        }
        var ui = SynchronizationContext.Current!;
        var link = new DirectoryInfo(Path.Combine(LinuxBacklight.Folder, screen.Name));
        _watcher = new FileSystemWatcher((link.ResolveLinkTarget(returnFinalTarget: true) ?? link).FullName, "*brightness") { NotifyFilter = NotifyFilters.LastWrite };
        _watcher.Changed += (_, _) => ui.Post(_ => Read(), null);
        _watcher.EnableRaisingEvents = true;
    }

    void Read()
    {
        bool ours = _setting || DateTime.UtcNow - _setAt < TimeSpan.FromMilliseconds(700);
        if (!ours && LinuxBacklight.Read(LinuxBacklight.Folder)?.Percent is { } now && now != Percent)
        {
            Percent = now;
            Changed?.Invoke();
        }
    }

    /// <summary>Dragging asks for many levels in a row: only the latest is set, one at a time.</summary>
    public async void Set(int percent)
    {
        Percent = percent;
        _wanted = percent;
        if (_setting || LinuxBacklight.Read(LinuxBacklight.Folder) is not { } screen)
        {
            return;
        }
        _setting = true;
        while (_wanted is { } wanted)
        {
            _wanted = null;
            try
            {
                await bus.CallAsync("org.freedesktop.login1", "/org/freedesktop/login1/session/auto", "org.freedesktop.login1.Session", "SetBrightness", "ssu", (ref MessageWriter w) =>
                {
                    w.WriteString("backlight");
                    w.WriteString(screen.Name);
                    w.WriteUInt32((uint)screen.LevelFor(wanted));
                });
            }
            catch (Exception e) when (Bus.IsRefusal(e))
            {
                Console.Error.WriteLine($"IslandX: brightness not set ({e.Message}).");
            }
        }
        _setting = false;
        _setAt = DateTime.UtcNow;
    }

    public void Dispose() => _watcher?.Dispose();
}
