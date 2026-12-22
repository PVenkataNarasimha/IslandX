using System.Diagnostics;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// The volume of the speakers or the microphone, through pactl: it works with PipeWire (Ubuntu 22.10 and later)
/// and PulseAudio. "pactl subscribe" tells about changes, so nothing polls. Use it on the UI thread.
/// </summary>
/// <param name="kind">"sink" for the speakers, "source" for the microphone: pactl's words.</param>
sealed class VolumeControl(string kind) : IDisposable
{
    readonly string _device = $"@DEFAULT_{kind.ToUpperInvariant()}@";

    Process? _listener;
    bool _disposed, _reading, _again, _setting;
    int? _wanted;
    DateTime _setAt;

    /// <summary>0 to 100 (more when boosted elsewhere); null when there are no speakers or no pactl.</summary>
    public int? Level { get; private set; }

    public bool Muted { get; private set; }

    /// <summary>The argument is true when something else changed the volume (the keyboard, Ubuntu's own menu).</summary>
    public event Action<bool>? Changed;

    /// <summary>An app started or stopped recording, or the microphone changed. Once at the start too.</summary>
    public event Action? RecordersChanged;

    public async void Start()
    {
        await ReadAsync();
        while (!_disposed)
        {
            try
            {
                using var p = Process.Start(Command.Info("pactl", "subscribe"))!;
                _listener = p;
                RecordersChanged?.Invoke();
                while (await p.StandardOutput.ReadLineAsync() is { } line)
                {
                    if (Pactl.IsSpeakerEvent(line))
                    {
                        await ReadAsync();
                    }
                    else if (Recorders.IsEvent(line))
                    {
                        RecordersChanged?.Invoke();
                    }
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception)
            {
                Console.Error.WriteLine("IslandX: no volume control (install pulseaudio-utils).");
                return;
            }
            _listener = null;
            await Task.Delay(TimeSpan.FromSeconds(5)); // The sound server restarted.
        }
    }

    /// <summary>Dragging asks for many levels in a row: only the latest is set, one at a time.</summary>
    public async void Set(int percent)
    {
        _wanted = Math.Clamp(percent, 0, 100);
        Level = _wanted;
        _setAt = DateTime.UtcNow;
        Changed?.Invoke(false);
        if (_setting)
        {
            return;
        }
        _setting = true;
        while (_wanted is { } level)
        {
            _wanted = null;
            await RunAsync($"set-{kind}-volume", _device, $"{level}%");
            if (Muted && level > 0)
            {
                await RunAsync($"set-{kind}-mute", _device, "0");
                Muted = false;
            }
        }
        _setting = false;
        _setAt = DateTime.UtcNow;
    }

    public async void ToggleMute()
    {
        Muted = !Muted;
        _setAt = DateTime.UtcNow;
        Changed?.Invoke(false);
        await RunAsync($"set-{kind}-mute", _device, Muted ? "1" : "0");
    }

    /// <summary>Reads it now: for the microphone, which nothing listens to while the page with its slider is closed.</summary>
    public async Task ReadAsync()
    {
        if (_reading)
        {
            _again = true;
            return;
        }
        _reading = true;
        do
        {
            _again = false;
            // Without a microphone, the default one to record from is the speakers' own sound.
            bool none = kind == "source" && (await RunAsync("get-default-source")).TrimEnd().EndsWith(".monitor", StringComparison.Ordinal);
            int? level = none ? null : Pactl.Volume(await RunAsync($"get-{kind}-volume", _device));
            bool muted = Pactl.Muted(await RunAsync($"get-{kind}-mute", _device));
            bool ours = _setting || DateTime.UtcNow - _setAt < TimeSpan.FromMilliseconds(700);
            if (!ours && (level != Level || muted != Muted))
            {
                bool first = Level is null;
                (Level, Muted) = (level, muted);
                Changed?.Invoke(!first);
            }
        } while (_again);
        _reading = false;
    }

    /// <summary>The apps that record from a microphone now, by name.</summary>
    public static async Task<IReadOnlySet<string>> RecordingAppsAsync() =>
        Recorders.Read(await RunAsync("-f", "json", "list", "source-outputs"), await RunAsync("list", "short", "sources"));

    static async Task<string> RunAsync(params string[] args) => (await Command.RunAsync("pactl", args)).Output; // Without pactl, Start says so once.

    public void Dispose()
    {
        _disposed = true;
        try
        {
            _listener?.Kill();
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }
}
