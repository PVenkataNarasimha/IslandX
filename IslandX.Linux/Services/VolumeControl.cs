using System.Diagnostics;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>
/// The speakers' volume, through pactl: it works with PipeWire (Ubuntu 22.10 and later) and PulseAudio.
/// "pactl subscribe" tells about changes, so nothing polls. Use it on the UI thread.
/// </summary>
sealed class VolumeControl : IDisposable
{
    const string Speakers = "@DEFAULT_SINK@";

    Process? _listener;
    bool _disposed, _reading, _again, _setting;
    int? _wanted;
    DateTime _setAt;

    /// <summary>0 to 100 (more when boosted elsewhere); null when there are no speakers or no pactl.</summary>
    public int? Level { get; private set; }

    public bool Muted { get; private set; }

    /// <summary>The argument is true when something else changed the volume (the keyboard, Ubuntu's own menu).</summary>
    public event Action<bool>? Changed;

    public async void Start()
    {
        await ReadAsync();
        while (!_disposed)
        {
            try
            {
                using var p = Process.Start(Info(redirect: true, "subscribe"))!;
                _listener = p;
                while (await p.StandardOutput.ReadLineAsync() is { } line)
                {
                    if (Pactl.IsSpeakerEvent(line))
                    {
                        await ReadAsync();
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
            await RunAsync("set-sink-volume", Speakers, $"{level}%");
            if (Muted && level > 0)
            {
                await RunAsync("set-sink-mute", Speakers, "0");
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
        await RunAsync("set-sink-mute", Speakers, Muted ? "1" : "0");
    }

    async Task ReadAsync()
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
            int? level = Pactl.Volume(await RunAsync("get-sink-volume", Speakers));
            bool muted = Pactl.Muted(await RunAsync("get-sink-mute", Speakers));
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

    static async Task<string> RunAsync(params string[] args)
    {
        try
        {
            using var p = Process.Start(Info(redirect: true, args))!;
            string output = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            return output;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return ""; // No pactl; Start says so once.
        }
    }

    static ProcessStartInfo Info(bool redirect, params string[] args)
    {
        var info = new ProcessStartInfo("pactl", args) { RedirectStandardOutput = redirect, UseShellExecute = false };
        info.Environment["LC_ALL"] = "C"; // Its output is translated otherwise.
        return info;
    }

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
