using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Services;

/// <summary>
/// The battery, read with GetSystemPowerStatus. Changes arrive as
/// WM_POWERBROADCAST: PBT_APMPOWERSTATUSCHANGE for the charger and battery
/// saver, and PBT_POWERSETTINGCHANGE for the percentage once
/// <see cref="RegisterPercentageNotification"/> was called. No polling.
/// </summary>
public static class PowerStatus
{
    public const int WM_POWERBROADCAST = 0x0218;
    public const int PBT_APMPOWERSTATUSCHANGE = 0x000A;
    public const int PBT_POWERSETTINGCHANGE = 0x8013;

    static Guid _batteryPercentageRemaining = new("A7AD8041-B45A-4CAE-87A3-EECBB468A9E1");

    public static BatteryState Read()
    {
        if (!GetSystemPowerStatus(out var s))
        {
            return BatteryState.None;
        }
        // 128 = no system battery, 255 = unknown.
        bool hasBattery = s.BatteryFlag != 128 && s.BatteryFlag != 255;
        return new BatteryState(
            HasBattery: hasBattery,
            AcOnline: s.ACLineStatus == 1,
            Charging: hasBattery && (s.BatteryFlag & 8) != 0,
            Saver: s.SystemStatusFlag != 0,
            Percent: s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : -1,
            SecondsLeft: s.BatteryLifeTime == uint.MaxValue ? -1 : (int)Math.Min(s.BatteryLifeTime, int.MaxValue));
    }

    /// <summary>Asks Windows to tell <paramref name="hwnd"/> when the percentage changes. Returns a handle for <see cref="Unregister"/>.</summary>
    public static IntPtr RegisterPercentageNotification(IntPtr hwnd) =>
        RegisterPowerSettingNotification(hwnd, ref _batteryPercentageRemaining, 0 /* DEVICE_NOTIFY_WINDOW_HANDLE */);

    public static void Unregister(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            UnregisterPowerSettingNotification(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [DllImport("user32.dll")]
    static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid powerSetting, int flags);

    [DllImport("user32.dll")]
    static extern bool UnregisterPowerSettingNotification(IntPtr handle);
}
