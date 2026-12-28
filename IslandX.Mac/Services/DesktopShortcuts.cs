using System.Runtime.InteropServices;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>Keyboard shortcuts that work everywhere: macOS tells IslandX about just these keys. Kept in shortcuts.json.</summary>
static unsafe partial class DesktopShortcuts
{
    const uint Keyboard = 0x6B657962, Pressed = 5, DirectObject = 0x2D2D2D2D, HotKeyId = 0x686B6964, Mine = 0x49736C58; // 'keyb', '----', 'hkid', 'IslX'

    static readonly string FilePath = Path.Combine(SettingsStore.DefaultDirectory, "shortcuts.json");
    static readonly Dictionary<string, nint> Registered = [];
    static Dictionary<string, string> _keys = [];
    static Action<string>? _run;

    public static IReadOnlyList<ShortcutAction> Actions => IslandActions.All;

    public const string Hint = "Click one, then press the keys: Ctrl, Option or Cmd with a letter, a digit, Space or F1 to F12. To start a note with the text you selected in another app, allow IslandX in System Settings > Privacy & Security > Accessibility.";

    /// <summary>A shortcut's keys as the user knows them.</summary>
    public static string Shown(string keys) => keys.Replace("Win+", "Cmd+").Replace("Alt+", "Option+");

    /// <summary>From now on, a shortcut runs its action. On the UI thread.</summary>
    public static void Listen(Action<string> run)
    {
        _run = run;
        var kind = new EventType { Class = Keyboard, Kind = Pressed };
        InstallEventHandler(GetApplicationEventTarget(), &OnPressed, 1, kind, 0, out _);
        _keys = SafeFile.Read<Dictionary<string, string>>(FilePath) ?? [];
        foreach (var (action, keys) in _keys)
        {
            if (Hotkey.TryParse(keys, out var hotkey) && Register(action, hotkey) is { } error)
            {
                Console.Error.WriteLine($"IslandX: no shortcut for {action} ({error}).");
            }
        }
    }

    /// <summary>The keys of each action that has some.</summary>
    public static Task<Dictionary<string, string>?> ReadAsync() => Task.FromResult<Dictionary<string, string>?>(new(_keys));

    /// <summary>Gives an action its keys, or none. Null when it worked, else why not.</summary>
    public static Task<string?> SetAsync(ShortcutAction action, Hotkey? keys)
    {
        if (Registered.Remove(action.Id, out nint old))
        {
            UnregisterEventHotKey(old);
        }
        string? error = null;
        if (keys is { } hotkey)
        {
            error = Register(action.Id, hotkey);
        }
        if (error is null)
        {
            _keys.Remove(action.Id);
            if (keys is not null)
            {
                _keys[action.Id] = keys.Value.ToString();
            }
            SafeFile.Write(FilePath, _keys);
        }
        else if (Hotkey.TryParse(_keys.GetValueOrDefault(action.Id), out var before))
        {
            Register(action.Id, before); // As it was.
        }
        return Task.FromResult(error);
    }

    static string? Register(string action, Hotkey keys)
    {
        const uint Command = 0x100, Shift = 0x200, Option = 0x800, Control = 0x1000;
        int number = Actions.ToList().FindIndex(a => a.Id == action);
        if (number < 0 || MacStatus.KeyCode(keys.VirtualKey) is not { } code)
        {
            return "a Mac has no such key.";
        }
        var m = keys.Modifiers;
        uint modifiers = (m.HasFlag(HotkeyModifiers.Win) ? Command : 0) | (m.HasFlag(HotkeyModifiers.Shift) ? Shift : 0)
            | (m.HasFlag(HotkeyModifiers.Alt) ? Option : 0) | (m.HasFlag(HotkeyModifiers.Control) ? Control : 0);
        int error = RegisterEventHotKey(code, modifiers, new KeyId { Signature = Mine, Number = (uint)number }, GetApplicationEventTarget(), 0, out nint registered);
        if (error != 0)
        {
            return "another app uses these keys.";
        }
        Registered[action] = registered;
        return null;
    }

    [UnmanagedCallersOnly]
    static int OnPressed(nint next, nint e, nint data)
    {
        const int NotHandled = -9874;
        if (GetEventParameter(e, DirectObject, HotKeyId, 0, sizeof(KeyId), 0, out var id) != 0 || id.Signature != Mine || id.Number >= Actions.Count)
        {
            return NotHandled;
        }
        string action = Actions[(int)id.Number].Id;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _run?.Invoke(action));
        return 0;
    }

    struct EventType
    {
        public uint Class, Kind;
    }

    struct KeyId
    {
        public uint Signature, Number;
    }

    const string Library = "/System/Library/Frameworks/Carbon.framework/Carbon";

    [LibraryImport(Library)]
    private static partial nint GetApplicationEventTarget();

    [LibraryImport(Library)]
    private static partial int InstallEventHandler(nint target, delegate* unmanaged<nint, nint, nint, int> handler, nint count, in EventType types, nint data, out nint installed);

    [LibraryImport(Library)]
    private static partial int RegisterEventHotKey(uint key, uint modifiers, KeyId id, nint target, uint options, out nint registered);

    [LibraryImport(Library)]
    private static partial int UnregisterEventHotKey(nint registered);

    [LibraryImport(Library)]
    private static partial int GetEventParameter(nint e, uint name, uint type, nint actualType, nint size, nint actualSize, out KeyId value);
}
