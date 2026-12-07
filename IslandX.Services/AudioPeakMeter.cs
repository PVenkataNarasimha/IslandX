using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>
/// The current peak level of the default speakers or headphones (0..1),
/// from Windows' Core Audio peak meter (IAudioMeterInformation): the level
/// meter the Sound settings show. Nothing is recorded or captured. It is the
/// level of everything playing, not of one app: Windows' media sessions give
/// no audio levels. Use on one thread.
/// </summary>
public sealed class AudioPeakMeter : IDisposable
{
    // Reopen the default device now and then: headphones may have been plugged in.
    const long ReopenAfterMs = 3000;

    IAudioMeterInformation? _meter;
    long _openedAt;

    public float Read()
    {
        if (_meter is null || Environment.TickCount64 - _openedAt > ReopenAfterMs)
        {
            Release();
            _meter = Open();
            _openedAt = Environment.TickCount64;
        }
        if (_meter is null || _meter.GetPeakValue(out float peak) != 0)
        {
            Release(); // Device gone (unplugged, or no speakers): try again later.
            return 0;
        }
        return Math.Clamp(peak, 0, 1);
    }

    static IAudioMeterInformation? Open() => CoreAudio.ActivateDefault<IAudioMeterInformation>();

    void Release()
    {
        if (_meter is not null)
        {
            Marshal.ReleaseComObject(_meter);
            _meter = null;
        }
    }

    public void Dispose() => Release();
}
