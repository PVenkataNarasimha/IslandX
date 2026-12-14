using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Services;

/// <summary>
/// The power mode, or why none can be set here. Mode is null for a mode Windows 11 doesn't list
/// (an OEM's own). <paramref name="Failed"/> marks an error worth logging, not just a PC without power modes.
/// </summary>
public sealed record PowerModeReading(PowerMode? Mode, string? Unavailable, bool Failed = false)
{
    public bool Available => Unavailable is null;
}

/// <summary>
/// Windows 11's power mode (Best power efficiency, Balanced, Best performance), read and set the way
/// Windows Settings does: PowerGetActualOverlayScheme and PowerSetActiveOverlayScheme in powrprof.dll.
/// Microsoft doesn't document these; a Windows without them reads as unavailable. They need no
/// administrator rights. Windows applies a mode only on top of the Balanced plan, and on laptops it
/// keeps one mode for plugged in and one for battery: setting changes the one in use now.
/// Changes are read back before they are reported as done.
/// </summary>
public static class PowerModeControl
{
    public static PowerModeReading Read()
    {
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr plan) != 0)
            {
                return new(null, "Windows didn't report its power plan.", Failed: true);
            }
            Guid active;
            try
            {
                active = Marshal.PtrToStructure<Guid>(plan);
            }
            finally
            {
                LocalFree(plan);
            }
            if (active != PowerModeOverlays.BalancedPlan)
            {
                return new(null, "Power modes work only with the Balanced power plan, and this PC uses another plan.");
            }
            uint error = PowerGetActualOverlayScheme(out Guid overlay);
            return error == 0
                ? new(PowerModeOverlays.FromOverlay(overlay), null)
                : new(null, $"Windows didn't report the power mode (error {error}).", Failed: true);
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
        {
            return new(null, "This version of Windows doesn't offer power modes to apps.", Failed: true);
        }
    }

    /// <summary>Sets the mode and reads it back. Returns null when done, or why not.</summary>
    public static string? Set(PowerMode mode)
    {
        try
        {
            uint error = PowerSetActiveOverlayScheme(PowerModeOverlays.ToOverlay(mode));
            if (error != 0)
            {
                return $"Windows refused the power mode (error {error}).";
            }
            return Read().Mode == mode ? null : "Windows kept the previous power mode.";
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
        {
            return "This version of Windows doesn't offer power modes to apps.";
        }
    }

    [DllImport("powrprof.dll")]
    static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    static extern uint PowerGetActualOverlayScheme(out Guid overlay);

    // Takes the GUID by value, unlike the getters.
    [DllImport("powrprof.dll")]
    static extern uint PowerSetActiveOverlayScheme(Guid overlay);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);
}
