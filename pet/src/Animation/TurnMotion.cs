namespace DesktopPet.Animation;

internal readonly record struct TurnPose(double X, double Y, double Z, double Yaw,
    double Roll, double Pitch, int StepIndex, bool LeftSupport, bool ForwardCorner, bool Finished);

internal static class TurnMotion
{
    private const double MaximumStepAngle = Math.PI / 2;
    private const double RollAngle = 0;
    private const double PitchAngle = Math.PI / 60;

    // Covers the horizontal envelope of the six rigid blocks for a turn of at
    // most pi radians. The host still accounts for its initial screen position.
    public const double ConservativeExcursion = 1.0;

    // Complete six-part mesh X envelope for +90 -> 0 -> -90 and its reverse,
    // measured relative to the intermediate front-idle root. Only the front-
    // facing patrol plan may use this; arbitrary/180-degree turns use the bound above.
    public const double FrontPatrolHalfWidth = .66;

    public static double Duration(double fromYaw, double toYaw)
    {
        var (_, delta, steps) = Arc(fromYaw, toYaw);
        return steps == 0 ? 0 : steps * PivotSeconds(delta / steps);
    }

    // Absolute time sampling: X/Z are displacement from the beginning of this
    // turn, in world axes. Preserve that displacement when the turn finishes.
    // Yaw follows an unwrapped shortest arc from a normalized starting angle.
    public static TurnPose Sample(double fromYaw, double toYaw, double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
            throw new ArgumentOutOfRangeException(nameof(seconds), "Time must be finite and nonnegative.");
        var (from, delta, steps) = Arc(fromYaw, toYaw);
        if (steps == 0) return new(0, 0, 0, from, 0, 0, 0, true, true, true);

        var angle = delta / steps;
        var stepSeconds = PivotSeconds(angle);
        var finished = seconds >= steps * stepSeconds;
        // Clamp before conversion so even double.MaxValue time is inexpensive
        // and cannot overflow a step index. The epsilon absorbs boundary-roundoff.
        var step = finished ? steps : Math.Min(steps - 1, (int)Math.Floor(seconds / stepSeconds + 1e-12));
        var x = 0.0;
        var z = 0.0;
        for (var i = 0; i < step; i++)
        {
            var side = i % 2 == 0 ? 1 : -1;
            var start = Rotate(side * .25, 0, side * .125, from + i * angle, 0, 0);
            var end = Rotate(side * .25, 0, side * .125, from + (i + 1) * angle, 0, 0);
            x += start.X - end.X;
            z += start.Z - end.Z;
        }
        if (finished)
        {
            var lastLeft = (steps - 1) % 2 == 0;
            return new(x, 0, z, from + delta, 0, 0, steps - 1, lastLeft, lastLeft, true);
        }

        var left = step % 2 == 0;
        var sign = left ? 1 : -1;
        var u = Math.Clamp((seconds - step * stepSeconds) / stepSeconds, 0, 1);
        // A normal quarter-turn is one continuous planted-corner pivot. Bank
        // and yaw overlap instead of completing three lift/rotate/settle cycles.
        // Both curves have zero first and second derivatives at flat endpoints,
        // so StepIndex still marks safe cancellation/contact-transfer boundaries.
        var bank = 64 * u * u * u * (1 - u) * (1 - u) * (1 - u);
        var yawFraction = Smooth(u);
        var yaw0 = from + step * angle;
        var yaw = yaw0 + angle * yawFraction;
        var roll = -sign * RollAngle * bank;
        var pitch = sign * PitchAngle * bank;
        var initialCorner = Rotate(sign * .25, 0, sign * .125, yaw0, 0, 0);
        var corner = Rotate(sign * .25, 0, sign * .125, yaw, roll, pitch);
        return new(x + initialCorner.X - corner.X, -corner.Y,
            z + initialCorner.Z - corner.Z, yaw, roll, pitch, step, left, left, false);
    }

    private static (double From, double Delta, int Steps) Arc(double fromYaw, double toYaw)
    {
        if (!double.IsFinite(fromYaw)) throw new ArgumentOutOfRangeException(nameof(fromYaw), "Yaw must be finite.");
        if (!double.IsFinite(toYaw)) throw new ArgumentOutOfRangeException(nameof(toYaw), "Yaw must be finite.");
        // Reduce each input before subtraction, which otherwise could overflow.
        var from = Math.IEEERemainder(fromYaw, Math.Tau);
        var to = Math.IEEERemainder(toYaw, Math.Tau);
        var delta = Math.IEEERemainder(to - from, Math.Tau);
        var steps = delta == 0 ? 0 : Math.Clamp((int)Math.Ceiling(Math.Abs(delta) / MaximumStepAngle - 1e-12), 1, 2);
        return (from, delta, steps);
    }

    // Short pivots retain a weight-transfer interval. A quarter-turn takes .9 s,
    // with a continuous quintic yaw curve (peak 187.5 degrees/s, zero end speed).
    private static double PivotSeconds(double angle) => .3 + .6 * Math.Abs(angle) / MaximumStepAngle;

    private static double Smooth(double u)
    {
        u = Math.Clamp(u, 0, 1);
        return Math.Clamp(u * u * u * (10 + u * (-15 + 6 * u)), 0, 1);
    }

    private static (double X, double Y, double Z) Rotate(double x, double y, double z, double yaw, double roll, double pitch)
    {
        // Godot basis order Ry * Rz * Rx: pitch first, then roll, then yaw.
        var py = Math.Cos(pitch) * y - Math.Sin(pitch) * z;
        var pz = Math.Sin(pitch) * y + Math.Cos(pitch) * z;
        var rx = Math.Cos(roll) * x - Math.Sin(roll) * py;
        var ry = Math.Sin(roll) * x + Math.Cos(roll) * py;
        return (Math.Cos(yaw) * rx + Math.Sin(yaw) * pz, ry,
            -Math.Sin(yaw) * rx + Math.Cos(yaw) * pz);
    }
}
