namespace IslandX.Core;

/// <summary>One way a screen can run: its size and how often it redraws, as GNOME names it ("1920x1080@60.003").</summary>
public sealed record DisplayMode(string Id, int Width, int Height, double Refresh, double PreferredScale, IReadOnlyList<double> Scales, bool IsCurrent, bool IsPreferred);

/// <summary>A connected screen: its plug ("eDP-1"), its name, and the modes it has.</summary>
public sealed record DisplayOutput(string Connector, string Name, bool BuiltIn, IReadOnlyList<DisplayMode> Modes)
{
    public DisplayMode? Current => Modes.FirstOrDefault(m => m.IsCurrent);
}

/// <summary>A place on the desktop, shown by one screen, or by several that mirror each other.</summary>
public sealed record LogicalDisplay(int X, int Y, double Scale, uint Transform, bool Primary, IReadOnlyList<string> Connectors);

/// <summary>What GNOME's GetCurrentState tells. Serial is handed back when applying, so a stale change is refused.</summary>
/// <param name="Physical">True when places are in screen pixels, not divided by the scale (layout-mode 2).</param>
public sealed record DisplayState(uint Serial, IReadOnlyList<DisplayOutput> Outputs, IReadOnlyList<LogicalDisplay> Logical, bool Physical = false);

/// <summary>A place to apply: where, at which scale, and the screens with the mode each runs.</summary>
public sealed record DisplayPlacement(int X, int Y, double Scale, uint Transform, bool Primary, IReadOnlyList<(string Connector, string ModeId)> Outputs);

/// <summary>Windows' four projection modes (Win+P), as GNOME can arrange them.</summary>
public enum DisplayArrangement { Extend, Mirror, BuiltInOnly, ExternalOnly }

/// <summary>A refresh rate to offer, in whole hertz, with the mode that gives it.</summary>
public sealed record RefreshChoice(int Hertz, string ModeId, bool IsCurrent);

/// <summary>Refresh rates and arrangements of GNOME's screens, worked out from its state. No D-Bus here, so it is testable.</summary>
public static class LinuxDisplays
{
    /// <summary>The rates the screen has at its current size: one per whole hertz, the current one where it is among them.</summary>
    public static IReadOnlyList<RefreshChoice> RefreshRates(DisplayOutput output)
    {
        if (output.Current is not { } current)
        {
            return [];
        }
        return [.. output.Modes
            .Where(m => m.Width == current.Width && m.Height == current.Height)
            .GroupBy(m => (int)Math.Round(m.Refresh))
            .Select(g => g.FirstOrDefault(m => m.IsCurrent) ?? g.FirstOrDefault(m => m.IsPreferred) ?? g.MaxBy(m => m.Refresh)!)
            .OrderByDescending(m => m.Refresh)
            .Select(m => new RefreshChoice((int)Math.Round(m.Refresh), m.Id, m.IsCurrent))];
    }

    /// <summary>How the screens are arranged now; null with a single screen, or one GNOME arranged otherwise.</summary>
    public static DisplayArrangement? ArrangementOf(DisplayState state)
    {
        if (state.Outputs.Count < 2)
        {
            return null;
        }
        var shown = state.Logical.SelectMany(l => l.Connectors).ToHashSet();
        if (state.Logical.Count == 1 && shown.Count > 1)
        {
            return DisplayArrangement.Mirror;
        }
        if (shown.Count == state.Outputs.Count)
        {
            return DisplayArrangement.Extend;
        }
        var lit = state.Outputs.Where(o => shown.Contains(o.Connector)).ToList();
        return lit.Count == 1 && lit[0].BuiltIn ? DisplayArrangement.BuiltInOnly
            : lit.Count > 0 && lit.All(o => !o.BuiltIn) ? DisplayArrangement.ExternalOnly
            : null;
    }

    /// <summary>The arrangements this PC can have now: none with one screen; the one-screen choices need a built-in one.</summary>
    public static IReadOnlyList<DisplayArrangement> Arrangements(DisplayState state)
    {
        if (state.Outputs.Count < 2)
        {
            return [];
        }
        List<DisplayArrangement> all = [DisplayArrangement.Extend];
        if (CommonSize(state.Outputs) is not null)
        {
            all.Add(DisplayArrangement.Mirror);
        }
        if (state.Outputs.Any(o => o.BuiltIn) && state.Outputs.Any(o => !o.BuiltIn))
        {
            all.AddRange([DisplayArrangement.BuiltInOnly, DisplayArrangement.ExternalOnly]);
        }
        return all;
    }

    /// <summary>The same places as now, with one screen at another mode of the same size (another refresh rate).</summary>
    public static IReadOnlyList<DisplayPlacement> WithMode(DisplayState state, string connector, string modeId) =>
        [.. state.Logical.Select(l => new DisplayPlacement(l.X, l.Y, l.Scale, l.Transform, l.Primary,
            [.. l.Connectors.Select(c => (c, c == connector ? modeId : ModeOf(state, c)))]))];

    /// <summary>The places for an arrangement; null when the screens can't have it.</summary>
    public static IReadOnlyList<DisplayPlacement>? Arrange(DisplayState state, DisplayArrangement arrangement)
    {
        if (!Arrangements(state).Contains(arrangement))
        {
            return null;
        }
        switch (arrangement)
        {
            case DisplayArrangement.Mirror:
            {
                var (w, h) = CommonSize(state.Outputs)!.Value;
                var modes = state.Outputs.Select(o => (o.Connector, Mode: Biggest(o.Modes.Where(m => m.Width == w && m.Height == h))!)).ToList();
                double scale = ScaleFor(modes.Select(m => m.Mode), PrimaryScale(state));
                return [new DisplayPlacement(0, 0, scale, 0, true, [.. modes.Select(m => (m.Connector, m.Mode.Id))])];
            }
            case DisplayArrangement.BuiltInOnly or DisplayArrangement.ExternalOnly:
            {
                bool builtIn = arrangement == DisplayArrangement.BuiltInOnly;
                var screen = state.Outputs.Where(o => o.BuiltIn == builtIn).OrderByDescending(o => Pixels(Wanted(o))).First();
                var mode = Wanted(screen);
                return [new DisplayPlacement(0, 0, ScaleFor([mode], ScaleOf(state, screen.Connector) ?? mode.PreferredScale), 0, true, [(screen.Connector, mode.Id)])];
            }
            default:
            {
                // Side by side in the order they stand now; a screen that was off goes at the right end.
                var order = state.Outputs.OrderBy(o => state.Logical.FirstOrDefault(l => l.Connectors.Contains(o.Connector))?.X ?? int.MaxValue).ToList();
                string primary = state.Logical.FirstOrDefault(l => l.Primary)?.Connectors.FirstOrDefault(c => order.Any(o => o.Connector == c))
                    ?? order.FirstOrDefault(o => o.BuiltIn)?.Connector ?? order[0].Connector;
                List<DisplayPlacement> places = [];
                int x = 0;
                foreach (var o in order)
                {
                    var mode = Wanted(o);
                    double scale = ScaleFor([mode], ScaleOf(state, o.Connector) ?? mode.PreferredScale);
                    places.Add(new DisplayPlacement(x, 0, scale, 0, o.Connector == primary, [(o.Connector, mode.Id)]));
                    x += state.Physical ? mode.Width : (int)Math.Round(mode.Width / scale);
                }
                return places;
            }
        }
    }

    /// <summary>A short name for a choice, as on the dashboard.</summary>
    public static string Name(DisplayArrangement arrangement) => arrangement switch
    {
        DisplayArrangement.Extend => "Extend",
        DisplayArrangement.Mirror => "Mirror",
        DisplayArrangement.BuiltInOnly => "Built-in only",
        _ => "External only",
    };

    /// <summary>The mode a screen runs, else the one it likes best, else its biggest.</summary>
    static DisplayMode Wanted(DisplayOutput o) => o.Current ?? o.Modes.FirstOrDefault(m => m.IsPreferred) ?? Biggest(o.Modes)!;

    static DisplayMode? Biggest(IEnumerable<DisplayMode> modes) => modes.OrderByDescending(Pixels).ThenByDescending(m => m.Refresh).FirstOrDefault();

    static long Pixels(DisplayMode m) => (long)m.Width * m.Height;

    static string ModeOf(DisplayState state, string connector) => Wanted(state.Outputs.First(o => o.Connector == connector)).Id;

    static double? ScaleOf(DisplayState state, string connector) => state.Logical.FirstOrDefault(l => l.Connectors.Contains(connector))?.Scale;

    static double PrimaryScale(DisplayState state) => state.Logical.FirstOrDefault(l => l.Primary)?.Scale ?? 1;

    /// <summary>The scale wanted, if every mode has it; else 1, which every mode has.</summary>
    static double ScaleFor(IEnumerable<DisplayMode> modes, double wanted) =>
        modes.All(m => m.Scales.Count == 0 || m.Scales.Any(s => Math.Abs(s - wanted) < 0.001)) ? wanted : 1;

    /// <summary>The biggest size every screen has, for mirroring; null when they share none.</summary>
    static (int Width, int Height)? CommonSize(IReadOnlyList<DisplayOutput> outputs)
    {
        var sizes = outputs.Select(o => o.Modes.Select(m => (m.Width, m.Height)).ToHashSet()).ToList();
        var common = sizes.Skip(1).Aggregate(sizes[0], (all, s) => [.. all.Where(s.Contains)]);
        return common.Count == 0 ? null : common.MaxBy(s => (long)s.Width * s.Height);
    }
}
