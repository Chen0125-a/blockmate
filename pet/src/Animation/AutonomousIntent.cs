namespace DesktopPet.Animation;

internal sealed partial class AutonomousActivity
{
    private const double LeadSeconds = 1.05;
    private const double Rad = Math.PI / 180;
    private double _waitDuration, _lookSide, _tripScale = 128;
    private int _lastDirection;
    private bool _crossing;

    // An observation can acknowledge the mouse once. Later in the pause the
    // next destination takes priority, even with a stationary pointer nearby.
    public bool WatchingPointer => Activity == AutonomousActivityState.Observe &&
        _remaining > LeadSeconds && _waitDuration - _remaining < 1.1;

    private int ChooseDirection(double leftRoom, double rightRoom, double minimumRoom)
    {
        if (leftRoom < minimumRoom || rightRoom < minimumRoom)
            return leftRoom >= minimumRoom ? -1 : rightRoom >= minimumRoom ? 1 : 0;
        if (leftRoom < MinimumWalkPixels && rightRoom >= MaximumWalkPixels) return 1;
        if (rightRoom < MinimumWalkPixels && leftRoom >= MaximumWalkPixels) return -1;
        if (_lastDirection != 0 && _random.NextDouble() < .36) return _lastDirection;
        return _random.Next(2) == 0 ? -1 : 1;
    }

    public (double Yaw, double Pitch) Look(PetMotion motion)
    {
        if (!Enabled) return default;
        if (Activity is AutonomousActivityState.Observe or AutonomousActivityState.Rest)
        {
            if (_tripDirection != 0)
                return (_tripDirection * 20 * Rad, -2 * Rad);
            // Look down briefly on arrival, then lift the head again. The
            // direction stays stable for this entire rest.
            var t = _waitDuration - _remaining;
            var glance = Pulse(t, .35, 1.15, 2.2, 3.1);
            return (_lookSide * 11 * Rad * glance, 6 * Rad * glance);
        }
        if (Activity == AutonomousActivityState.Walking)
        {
            if (motion.State == PetState.Turning)
                return (_tripDirection * Math.Max(0, 20 * Rad - Math.Abs(motion.Pose.Yaw)), -2 * Rad);
            if (_crossing)
            {
                var travel = Math.Abs(motion.Pose.X - _tripStartX) * _tripScale / _tripDistancePixels;
                var glance = Pulse(travel, .22, .42, .60, .82);
                return (-_tripDirection * 16 * Rad * glance, -3 * Rad * glance);
            }
        }
        return default;
    }

    private static double Pulse(double t, double enter, double full, double release, double end)
    {
        var ramp = Math.Clamp(Math.Min((t - enter) / (full - enter), (end - t) / (end - release)), 0, 1);
        return ramp * ramp * (3 - 2 * ramp);
    }
}
