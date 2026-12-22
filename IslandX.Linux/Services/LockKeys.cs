using Avalonia.Threading;

namespace IslandX.Linux.Services;

/// <summary>
/// Caps Lock and Num Lock, read from the keyboard's lights in /sys/class/leds: Wayland tells no app about them.
/// Those files can't be watched, so they are read four times a second while this runs; only those two lights.
/// </summary>
sealed class LockKeys : IDisposable
{
    const string Folder = "/sys/class/leds";
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly Dictionary<string, bool> _on = [];

    /// <summary>"Caps Lock" or "Num Lock", and whether it is on now.</summary>
    public event Action<string, bool>? Changed;

    public LockKeys() => _timer.Tick += (_, _) => Read(tell: true);

    public void Start()
    {
        if (!_timer.IsEnabled)
        {
            Read(tell: false); // The starting point.
            _timer.Start();
        }
    }

    public void Stop() => _timer.Stop();

    void Read(bool tell)
    {
        foreach (var (light, name) in new[] { ("capslock", "Caps Lock"), ("numlock", "Num Lock") })
        {
            bool? now = IsLit(light);
            if (now is not { } on)
            {
                continue;
            }
            if (tell && _on.TryGetValue(name, out bool before) && before != on)
            {
                Changed?.Invoke(name, on);
            }
            _on[name] = on;
        }
    }

    /// <summary>Lit on any keyboard; null when there is no such light.</summary>
    static bool? IsLit(string light)
    {
        try
        {
            bool any = false, lit = false;
            foreach (string dir in Directory.EnumerateDirectories(Folder, $"*::{light}"))
            {
                any = true;
                lit |= File.ReadAllText(Path.Combine(dir, "brightness")).Trim() is not ("0" or "");
            }
            return any ? lit : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Dispose() => _timer.Stop();
}
