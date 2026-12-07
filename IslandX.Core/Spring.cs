namespace IslandX.Core;

/// <summary>
/// A damped spring that animates one value toward a target. Ported from the
/// C++ island (src/island.cpp), whose tuning it keeps.
/// </summary>
public sealed class Spring
{
    /// <summary>Largest simulated step; fixed substeps keep the spring
    /// stable and identical at 60 Hz and 144 Hz.</summary>
    public const double MaxStep = 1.0 / 240.0;

    /// <summary>Longest frame we simulate, so a stall doesn't cause a jump.</summary>
    public const double MaxFrame = 1.0 / 30.0;

    public double Value;
    public double Velocity;
    public double Target;

    /// <summary>Seconds per oscillation; smaller is faster.</summary>
    public double Response = 0.42;

    /// <summary>Damping fraction: 1 = critically damped (no overshoot).</summary>
    public double Damping = 0.8;

    /// <summary>Settles once within this distance (in the value's units).</summary>
    public double Epsilon = 0.3;

    public bool IsSettled => Value == Target && Velocity == 0;

    public void Snap(double target)
    {
        Value = Target = target;
        Velocity = 0;
    }

    /// <summary>Advances by <paramref name="dt"/> seconds. Returns true while still moving.</summary>
    public bool Step(double dt)
    {
        if (IsSettled)
        {
            return false;
        }
        double omega = 2 * Math.PI / Response;
        double accel = -omega * omega * (Value - Target) - 2 * Damping * omega * Velocity;
        Velocity += accel * dt;
        Value += Velocity * dt;
        if (Math.Abs(Value - Target) < Epsilon && Math.Abs(Velocity) < Epsilon * 10)
        {
            Snap(Target);
            return false;
        }
        return true;
    }

    /// <summary>
    /// Advances all springs by one frame of <paramref name="dt"/> seconds in
    /// fixed substeps. Returns true while any of them is still moving.
    /// </summary>
    public static bool Advance(double dt, params ReadOnlySpan<Spring> springs)
    {
        dt = Math.Clamp(dt, 0, MaxFrame);
        bool moving;
        do
        {
            double step = Math.Min(dt, MaxStep);
            dt -= step;
            moving = false;
            foreach (Spring s in springs)
            {
                moving |= s.Step(step);
            }
        } while (dt > 0);
        return moving;
    }
}
