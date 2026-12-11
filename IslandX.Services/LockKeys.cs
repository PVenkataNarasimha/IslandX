using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>
/// Caps Lock and Num Lock presses, from raw keyboard input: Windows sends the window a
/// WM_INPUT for each key even while another app is in front. Only the key's code is
/// looked at, and only Caps Lock and Num Lock are acted on; no key is stored or logged.
/// Raw input doesn't sit in the keyboard's path the way a keyboard hook does, so it can't slow typing.
/// </summary>
public static class LockKeys
{
    public const int WM_INPUT = 0x00FF;
    public const int VK_CAPITAL = 0x14, VK_NUMLOCK = 0x90;

    const uint RIDEV_REMOVE = 0x1, RIDEV_INPUTSINK = 0x100;
    const uint RID_INPUT = 0x10000003, RIM_TYPEKEYBOARD = 1;
    const ushort RI_KEY_BREAK = 1;

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICE
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTHEADER
    {
        public uint Type, Size;
        public IntPtr Device, WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWKEYBOARD
    {
        public ushort MakeCode, Flags, Reserved, VKey;
        public uint Message, ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUT
    {
        public RAWINPUTHEADER Header;
        public RAWKEYBOARD Keyboard;
    }

    /// <summary>Asks for the keyboard's raw input at <paramref name="hwnd"/>, also while other apps are in front.</summary>
    public static bool Start(IntPtr hwnd) => Register(hwnd, RIDEV_INPUTSINK);

    public static void Stop() => Register(IntPtr.Zero, RIDEV_REMOVE);

    static bool Register(IntPtr hwnd, uint flags)
    {
        var device = new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x06, Flags = flags, Target = hwnd }; // Generic desktop: keyboard.
        return RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    /// <summary>From a WM_INPUT: <see cref="VK_CAPITAL"/> or <see cref="VK_NUMLOCK"/> when that key was released, else 0.</summary>
    public static int ReleasedLockKey(IntPtr lParam)
    {
        uint size = (uint)Marshal.SizeOf<RAWINPUT>();
        if (GetRawInputData(lParam, RID_INPUT, out RAWINPUT input, ref size, (uint)Marshal.SizeOf<RAWINPUTHEADER>()) == uint.MaxValue
            || input.Header.Type != RIM_TYPEKEYBOARD
            || (input.Keyboard.Flags & RI_KEY_BREAK) == 0)
        {
            return 0;
        }
        return input.Keyboard.VKey is VK_CAPITAL or VK_NUMLOCK ? input.Keyboard.VKey : 0;
    }

    /// <summary>Whether the lock is on (the key's toggle state).</summary>
    public static bool IsOn(int vk) => (GetKeyState(vk) & 1) != 0;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr rawInput, uint command, out RAWINPUT data, ref uint size, uint headerSize);

    [DllImport("user32.dll")]
    static extern short GetKeyState(int vk);
}
