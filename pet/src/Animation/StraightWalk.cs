namespace DesktopPet.Animation;

internal readonly record struct WalkPose(double Forward, double SideOffset, double RootHeight,
    double BodyRoll, double LeftLegAngle, double RightLegAngle, double LeftArmAngle,
    double RightArmAngle, bool LeftSupport, long HalfStep, double Phase);

internal static class StraightWalk
{
    private const double OutsideSupportX = .25;
    // 40.62 screen pixels per planted step at the normal 128 px/u scale.
    // Cadence changes the root AND limb phase together; contact geometry stays fixed.
    public const double HalfStepSeconds = .46;
    public const double LegLength = .75;
    public const double FootHalfDepth = .125;
    public const double StrideAngleRadians = 12 * Math.PI / 180;
    public const double RollRadians = 0;

    // Sample absolute time: no integrated position or phase state, and no frame-rate dependency.
    public static WalkPose Sample(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0 || seconds / HalfStepSeconds >= long.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(seconds), "Elapsed time must be finite, nonnegative and fit the half-step counter.");
        var halfSteps = seconds / HalfStepSeconds;
        var halfStep = (long)Math.Floor(halfSteps);
        var u = halfSteps - halfStep;
        var leftSupport = (halfStep & 1) == 0;
        var side = leftSupport ? 1 : -1;
        var extent = Travel(StrideAngleRadians);
        var stance = InverseTravel((2 * u - 1) * extent);

        // Match the adjoining stance angular velocity at BOTH swing endpoints.
        // The small overshoot above 12 degrees is deliberate; an immediate -stance
        // reversal would make the leg's angular velocity jump at each handoff.
        var endpointSlope = 2 * extent / (LegLength * Math.Cos(StrideAngleRadians)
            + FootHalfDepth * Math.Sin(StrideAngleRadians));
        var swing = StrideAngleRadians * (4 * u * u * u - 6 * u * u + 1)
            + endpointSlope * (2 * u * u * u - 3 * u * u + u);
        var roll = -side * RollRadians * Math.Sin(Math.PI * u);

        // The support leg's lowest pre-roll bottom edge is at this Y. For the
        // six-block model its outside X is +/- .25 (hip .125 + half-width .125).
        // Roll the WHOLE body; translating the whole root preserves the hip joins.
        var footY = LegLength * (1 - Math.Cos(stance)) - FootHalfDepth * Math.Abs(Math.Sin(stance));
        var swingY=LegLength*(1-Math.Cos(swing))-FootHalfDepth*Math.Abs(Math.Sin(swing));
        var rootHeight=-Math.Min(footY,swingY);
        var sideOffset = side * OutsideSupportX * (1 - Math.Cos(roll)) + footY * Math.Sin(roll);
        var leftLeg = leftSupport ? stance : swing;
        var rightLeg = leftSupport ? swing : stance;
        return new WalkPose(halfSteps * (2 * extent), sideOffset, rootHeight, roll,
            leftLeg, rightLeg, -.65 * leftLeg, -.65 * rightLeg, leftSupport, halfStep, u);
    }

    // At a gait midpoint both legs are straight. Shifting the complete body
    // around the support's outside bottom edge keeps that edge on the floor.
    internal static WalkPose FlatPose(WalkPose midpoint, double bodyRoll)
    {
        var side = midpoint.LeftSupport ? 1 : -1;
        return midpoint with
        {
            SideOffset = side * OutsideSupportX * (1 - Math.Cos(bodyRoll)),
            RootHeight = -side * OutsideSupportX * Math.Sin(bodyRoll),
            BodyRoll = bodyRoll,
            LeftLegAngle = 0, RightLegAngle = 0, LeftArmAngle = 0, RightArmAngle = 0
        };
    }

    // Within each heel/toe half, root travel cancels the support corner's Z.
    // At angle zero the entire outer bottom edge touches: the chosen contact
    // label switches by the .25 foot depth, while every mesh vertex is continuous.
    private static double Travel(double angle) => LegLength * Math.Sin(angle)
        + Math.Sign(angle) * FootHalfDepth * (1 - Math.Cos(angle));

    private static double InverseTravel(double distance)
    {
        if (distance == 0) return 0;
        var sign = Math.Sign(distance);
        var target = Math.Abs(distance);
        var lo = 0.0;
        var hi = StrideAngleRadians;
        // Travel' = L*cos(theta) + a*abs(sin(theta)) > 0 throughout this range.
        // Bisection has a bounded cost and a sub-picoradian error, including theta=0.
        for (var i = 0; i < 44; i++)
        {
            var mid = (lo + hi) / 2;
            if (Travel(mid) < target) lo = mid;
            else hi = mid;
        }
        return sign * (lo + hi) / 2;
    }
}
