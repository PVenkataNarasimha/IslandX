using IslandX.Core;
using Tmds.DBus.Protocol;

namespace IslandX.Linux.Services;

/// <summary>
/// The screens' refresh rate and arrangement, through GNOME's own display service (Mutter's DisplayConfig),
/// the one Ubuntu's Settings > Displays uses. Changes are kept, as there.
/// </summary>
/// <param name="bus">The session bus.</param>
sealed class Displays(Bus bus)
{
    const string Service = "org.gnome.Mutter.DisplayConfig", Path = "/org/gnome/Mutter/DisplayConfig";
    const uint Persistent = 2;

    /// <summary>A screen was plugged in or out, or another mode was chosen, here or elsewhere.</summary>
    public event Action? Changed;

    public Task WatchAsync() =>
        bus.WatchAsync(new MatchRule { Type = MessageType.Signal, Interface = Service, Member = "MonitorsChanged", Path = Path }, () => Changed?.Invoke());

    /// <summary>Null without GNOME.</summary>
    public async Task<DisplayState?> ReadAsync()
    {
        try
        {
            return await bus.CallAsync(Service, Path, Service, "GetCurrentState", ReadState);
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            return null;
        }
    }

    /// <summary>Null when it worked, else why not.</summary>
    public async Task<string?> ApplyAsync(DisplayState state, IReadOnlyList<DisplayPlacement> places)
    {
        try
        {
            await bus.CallAsync(Service, Path, Service, "ApplyMonitorsConfig", "uua(iiduba(ssa{sv}))a{sv}", (ref MessageWriter w) =>
            {
                w.WriteUInt32(state.Serial);
                w.WriteUInt32(Persistent);
                var all = w.WriteArrayStart(DBusType.Struct);
                foreach (var p in places)
                {
                    w.WriteStructureStart();
                    w.WriteInt32(p.X);
                    w.WriteInt32(p.Y);
                    w.WriteDouble(p.Scale);
                    w.WriteUInt32(p.Transform);
                    w.WriteBool(p.Primary);
                    var screens = w.WriteArrayStart(DBusType.Struct);
                    foreach (var (connector, mode) in p.Outputs)
                    {
                        w.WriteStructureStart();
                        w.WriteString(connector);
                        w.WriteString(mode);
                        w.WriteDictionaryEnd(w.WriteDictionaryStart());
                    }
                    w.WriteArrayEnd(screens);
                }
                w.WriteArrayEnd(all);
                w.WriteDictionaryEnd(w.WriteDictionaryStart());
            }, TimeSpan.FromSeconds(10));
            return null;
        }
        catch (Exception e) when (Bus.IsRefusal(e))
        {
            return e.Message;
        }
    }

    static DisplayState ReadState(Reader r)
    {
        uint serial = r.ReadUInt32();
        List<DisplayOutput> outputs = [];
        var monitorsEnd = r.ReadArrayStart(DBusType.Struct);
        while (r.HasNext(monitorsEnd))
        {
            r.AlignStruct();
            r.AlignStruct();
            string connector = r.ReadString(), vendor = r.ReadString(), product = r.ReadString();
            r.ReadString(); // The serial number.
            List<DisplayMode> modes = [];
            var modesEnd = r.ReadArrayStart(DBusType.Struct);
            while (r.HasNext(modesEnd))
            {
                r.AlignStruct();
                string id = r.ReadString();
                int width = r.ReadInt32(), height = r.ReadInt32();
                double refresh = r.ReadDouble(), preferred = r.ReadDouble();
                double[] scales = r.ReadArrayOfDouble();
                var flags = r.ReadDictionaryOfStringToVariantValue();
                modes.Add(new DisplayMode(id, width, height, refresh, preferred, scales, Flag(flags, "is-current"), Flag(flags, "is-preferred")));
            }
            var props = r.ReadDictionaryOfStringToVariantValue();
            bool builtIn = Flag(props, "is-builtin");
            string name = props.TryGetValue("display-name", out var n) && n.Type == VariantValueType.String ? n.GetString() : $"{vendor} {product}".Trim();
            outputs.Add(new DisplayOutput(connector, name, builtIn, modes));
        }
        List<LogicalDisplay> logical = [];
        var logicalEnd = r.ReadArrayStart(DBusType.Struct);
        while (r.HasNext(logicalEnd))
        {
            r.AlignStruct();
            int x = r.ReadInt32(), y = r.ReadInt32();
            double scale = r.ReadDouble();
            uint transform = r.ReadUInt32();
            bool primary = r.ReadBool();
            List<string> connectors = [];
            var shownEnd = r.ReadArrayStart(DBusType.Struct);
            while (r.HasNext(shownEnd))
            {
                r.AlignStruct();
                connectors.Add(r.ReadString());
                r.ReadString();
                r.ReadString();
                r.ReadString();
            }
            r.ReadDictionaryOfStringToVariantValue();
            logical.Add(new LogicalDisplay(x, y, scale, transform, primary, connectors));
        }
        var state = r.ReadDictionaryOfStringToVariantValue();
        bool physical = state.TryGetValue("layout-mode", out var mode) && mode.Type == VariantValueType.UInt32 && mode.GetUInt32() == 2;
        return new DisplayState(serial, outputs, logical, physical);
    }

    static bool Flag(Dictionary<string, VariantValue> d, string key) => d.TryGetValue(key, out var v) && v.Type == VariantValueType.Bool && v.GetBool();
}

/// <summary>GNOME's Night Light: warmer colours after sunset, a switch in Ubuntu's quick settings that apps may turn too.</summary>
static class NightLight
{
    const string Schema = "org.gnome.settings-daemon.plugins.color", Key = "night-light-enabled";

    /// <summary>Null without GNOME.</summary>
    public static async Task<bool?> IsOnAsync()
    {
        var r = await Command.RunAsync("gsettings", "get", Schema, Key);
        return r.Error is null ? r.Output.Trim() == "true" : null;
    }

    /// <summary>Null when it worked, else why not.</summary>
    public static async Task<string?> SetAsync(bool on) => (await Command.RunAsync("gsettings", "set", Schema, Key, on ? "true" : "false")).Error;
}
