using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>
/// Volume and mute of the default speakers or headphones, or of the default microphone (Core Audio
/// IAudioEndpointVolume). Windows reports changes made anywhere (keyboard
/// keys, the taskbar flyout) through <see cref="Changed"/>, raised on a
/// Windows thread: post it to the UI thread. Open it while the controls are
/// shown and dispose it after; reopening picks up a new default device.
/// </summary>
public sealed class AudioVolume : IDisposable
{
    IAudioEndpointVolume? _volume;
    Callback? _callback;
    Guid _context = Guid.NewGuid();

    /// <summary>(volume 0..1, muted), from any thread.</summary>
    public event Action<float, bool>? Changed;

    public bool IsAvailable => _volume is not null;

    public AudioVolume(bool microphone = false)
    {
        _volume = CoreAudio.ActivateDefault<IAudioEndpointVolume>(microphone);
        if (_volume is not null)
        {
            _callback = new Callback(this);
            if (_volume.RegisterControlChangeNotify(_callback) != 0)
            {
                _callback = null;
            }
        }
    }

    public float Volume => _volume is not null && _volume.GetMasterVolumeLevelScalar(out float v) == 0 ? Math.Clamp(v, 0, 1) : 0;

    public bool Muted => _volume is not null && _volume.GetMute(out bool m) == 0 && m;

    public void SetVolume(float level)
    {
        if (_volume is null)
        {
            return;
        }
        _volume.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 1), ref _context);
        if (level > 0 && Muted)
        {
            _volume.SetMute(false, ref _context); // Raising the volume unmutes, as in Windows.
        }
    }

    public void SetMuted(bool muted) => _volume?.SetMute(muted, ref _context);

    /// <summary>The default device's name as Windows shows it, or null (none, or Windows refused).</summary>
    public static async Task<string?> DefaultNameAsync(bool microphone)
    {
        try
        {
            string id = microphone
                ? Windows.Media.Devices.MediaDevice.GetDefaultAudioCaptureId(Windows.Media.Devices.AudioDeviceRole.Default)
                : Windows.Media.Devices.MediaDevice.GetDefaultAudioRenderId(Windows.Media.Devices.AudioDeviceRole.Default);
            return string.IsNullOrEmpty(id) ? null : (await Windows.Devices.Enumeration.DeviceInformation.CreateFromIdAsync(id)).Name;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_volume is not null)
        {
            if (_callback is not null)
            {
                _volume.UnregisterControlChangeNotify(_callback);
                _callback = null;
            }
            Marshal.ReleaseComObject(_volume);
            _volume = null;
        }
    }

    sealed class Callback(AudioVolume owner) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr data)
        {
            // AUDIO_VOLUME_NOTIFICATION_DATA: GUID context, BOOL muted, float master volume, ...
            // Our own changes (same context) are skipped: the slider already shows them.
            if (data != IntPtr.Zero && Marshal.PtrToStructure<Guid>(data) != owner._context)
            {
                bool muted = Marshal.ReadInt32(data, 16) != 0;
                float volume = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20));
                owner.Changed?.Invoke(Math.Clamp(volume, 0, 1), muted);
            }
            return 0;
        }
    }
}
