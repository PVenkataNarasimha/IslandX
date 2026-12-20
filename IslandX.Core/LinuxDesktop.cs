using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IslandX.Core;

/// <summary>Keyboard shortcuts as GNOME keeps them: text such as "&lt;Control&gt;&lt;Alt&gt;i", in lists that gsettings prints.</summary>
public static partial class GnomeKeys
{
    static readonly (HotkeyModifiers Modifier, string Name)[] Modifiers =
        [(HotkeyModifiers.Control, "Control"), (HotkeyModifiers.Alt, "Alt"), (HotkeyModifiers.Shift, "Shift"), (HotkeyModifiers.Win, "Super")];

    public static string FromHotkey(Hotkey h)
    {
        string key = Hotkey.KeyName(h.VirtualKey) ?? "";
        return string.Concat(Modifiers.Where(m => h.Modifiers.HasFlag(m.Modifier)).Select(m => $"<{m.Name}>"))
            + (key.Length == 1 || key == "Space" ? key.ToLowerInvariant() : key);
    }

    /// <summary>Null for keys IslandX has no name for (the user can set any in Ubuntu's own settings).</summary>
    public static Hotkey? ToHotkey(string text)
    {
        string plain = text.Replace("<Primary>", "Ctrl+", StringComparison.OrdinalIgnoreCase).Replace("<Control>", "Ctrl+", StringComparison.OrdinalIgnoreCase)
            .Replace("<Ctrl>", "Ctrl+", StringComparison.OrdinalIgnoreCase).Replace("<Alt>", "Alt+", StringComparison.OrdinalIgnoreCase)
            .Replace("<Shift>", "Shift+", StringComparison.OrdinalIgnoreCase).Replace("<Super>", "Win+", StringComparison.OrdinalIgnoreCase);
        return Hotkey.TryParse(plain, out var h) ? h : null;
    }

    /// <summary>The texts in what gsettings prints for one or a list: "'a'", "['a', 'b']" or "@as []".</summary>
    public static IReadOnlyList<string> Texts(string output) => [.. Quoted().Matches(output).Select(m => Escaped().Replace(m.Groups[1].Value + m.Groups[2].Value, "$1"))];

    /// <summary>One text as gsettings takes it.</summary>
    public static string Quote(string text) => $"'{text.Replace("\\", "\\\\").Replace("'", "\\'")}'";

    public static string List(IEnumerable<string> texts) => $"[{string.Join(", ", texts.Select(Quote))}]";

    [GeneratedRegex(@"'((?:[^'\\]|\\.)*)'|""((?:[^""\\]|\\.)*)""")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\\(.)")]
    private static partial Regex Escaped();
}

/// <summary>Which apps record from a microphone, from what pactl prints.</summary>
public static class Recorders
{
    /// <summary>A line of "pactl subscribe" that can mean another recorder, or another microphone volume or mute.</summary>
    public static bool IsEvent(string? line) =>
        line is not null && (line.Contains(" on source-output #", StringComparison.Ordinal) || line.Contains(" on source #", StringComparison.Ordinal));

    /// <param name="outputs">"pactl -f json list source-outputs"</param>
    /// <param name="sources">"pactl list short sources"</param>
    public static IReadOnlySet<string> Read(string outputs, string sources)
    {
        // A ".monitor" source is what the speakers play: a screen recorder or level bars, not a call.
        var speakers = sources.Split('\n').Select(l => l.Split('\t')).Where(f => f.Length > 1 && f[1].EndsWith(".monitor", StringComparison.Ordinal)).Select(f => f[0]).ToHashSet();
        var apps = new HashSet<string>();
        try
        {
            using var json = JsonDocument.Parse(outputs);
            foreach (var o in json.RootElement.EnumerateArray())
            {
                if (Text(o, "corked") == "True" || speakers.Contains(Text(o, "source")) || !o.TryGetProperty("properties", out var p))
                {
                    continue;
                }
                // Volume settings show how loud the microphone is, which records too.
                if (!Text(p, "media.name").Contains("peak detect", StringComparison.OrdinalIgnoreCase) && NameOf(Text(p, "application.name"), Text(p, "application.process.binary")) is { Length: > 0 } name)
                {
                    apps.Add(name);
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // No sound server, or a pactl without JSON (before Ubuntu 22.04).
        }
        return apps;
    }

    static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ToString() : "";

    /// <summary>"Firefox", "Google Chrome" (from "Google Chrome input"), and "Discord" for one that only says "WEBRTC VoiceEngine".</summary>
    static string NameOf(string name, string program)
    {
        if (name.EndsWith(" input", StringComparison.Ordinal))
        {
            name = name[..^" input".Length];
        }
        if (program.Length > 0 && (name.Length == 0 || name.Contains("VoiceEngine", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ALSA plug-in", StringComparison.Ordinal)))
        {
            name = program;
        }
        return name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : "";
    }
}

/// <summary>Who uses a camera, from the programs that have its device open.</summary>
public static class CameraUsers
{
    /// <summary>Opens cameras only to list them, or for another app.</summary>
    static readonly HashSet<string> Helpers = ["wireplumber", "xdg-desktop-portal", "xdg-desktop-portal-gnome", "gst-plugin-scanner", "v4l_id", "udevadm", "systemd-udevd"];

    /// <summary>
    /// Null: nobody uses it. "": an app uses it through PipeWire, which doesn't say which. Otherwise the apps: "Firefox, Zoom".
    /// </summary>
    /// <param name="programs">The programs' names, as /proc/&lt;id&gt;/comm gives them.</param>
    public static string? Name(IEnumerable<string> programs)
    {
        var names = programs.Select(p => p.Trim()).Where(p => p.Length > 0 && !Helpers.Contains(p)).ToList();
        if (names.Count == 0)
        {
            return null;
        }
        var apps = names.Where(p => p != "pipewire").Select(Pretty).Distinct().Order(StringComparer.Ordinal).ToList();
        return string.Join(", ", apps);
    }

    /// <summary>"firefox-bin" to "Firefox".</summary>
    static string Pretty(string program)
    {
        foreach (string end in (string[])["-bin", ".bin", "-wrapped"])
        {
            if (program.EndsWith(end, StringComparison.Ordinal) && program.Length > end.Length)
            {
                program = program[..^end.Length];
            }
        }
        return char.ToUpperInvariant(program[0]) + program[1..];
    }
}

/// <summary>The text of a notification: apps may send it with a little HTML.</summary>
public static partial class NotificationText
{
    public static string Plain(string text) => WebUtility.HtmlDecode(Tags().Replace(text, "")).Trim();

    [GeneratedRegex(@"</?(?:b|i|u|a|img)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Tags();
}
