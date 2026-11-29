namespace DesktopPet.Animation;

internal enum AutonomousActivityState { Observe, Rest, Walking, Stopping, Cooldown, Disabled }

internal sealed partial class AutonomousActivity
{
    private const double MinimumWalkPixels = 100;
    private const double MaximumWalkPixels = 280;
    private const double BriefPauseChance = .45;
    private const int MaximumBriefPausesInRow = 2;
    private const double EdgeMarginPixels = 2;
    private const double TripTimeoutSeconds = 15;
    private readonly Random _random;
    private double _remaining;
    private double _tripStartX, _tripDistancePixels, _tripMinimumPixels, _tripElapsed;
    private int _tripDirection;
    private int _briefPausesInRow;

    public AutonomousActivity(int seed) => _random = new Random(seed);

    public bool Enabled { get; private set; }
    public AutonomousActivityState Activity { get; private set; } = AutonomousActivityState.Disabled;
    public long DecisionSerial { get; private set; }

    public void SetEnabled(bool enabled, PetMotion motion)
    {
        ArgumentNullException.ThrowIfNull(motion);
        if (Enabled == enabled) return;
        Enabled = enabled;
        CancelTrip();
        _briefPausesInRow = 0;
        if (!enabled)
        {
            motion.Stop();
            Activity = AutonomousActivityState.Disabled;
            _remaining = 0;
        }
        else
        {
            // The host explicitly hands control over. Finish an existing manual
            // step smoothly before allowing the first observation to elapse.
            motion.Stop();
            BeginWait(AutonomousActivityState.Observe, 2, 5);
        }
    }

    public void Suspend(PetMotion motion)
    {
        ArgumentNullException.ThrowIfNull(motion);
        motion.Stop();
        CancelTrip();
        _briefPausesInRow = 0;
        if (Enabled) BeginWait(AutonomousActivityState.Cooldown, 3, 5);
    }

    // Call before motion.Advance. Room is measured from the current root to the
    // host's already-inset safe front-facing limits, in screen pixels. The host
    // remains responsible for its final edge guard and freezes BOTH updates
    // during drag, an open menu, and fullscreen hiding.
    public void Advance(double delta, PetMotion motion, double leftRoomPixels,
        double rightRoomPixels, double pixelsPerUnit = 128)
    {
        ArgumentNullException.ThrowIfNull(motion);
        if (!double.IsFinite(delta) || delta < 0 || delta > 1)
            throw new ArgumentOutOfRangeException(nameof(delta), "Delta must be finite and between zero and one second.");
        if (!double.IsFinite(pixelsPerUnit) || pixelsPerUnit <= 0)
            throw new ArgumentOutOfRangeException(nameof(pixelsPerUnit));
        if (!double.IsFinite(leftRoomPixels)) throw new ArgumentOutOfRangeException(nameof(leftRoomPixels));
        if (!double.IsFinite(rightRoomPixels)) throw new ArgumentOutOfRangeException(nameof(rightRoomPixels));
        if (!Enabled || delta == 0) return;
        leftRoomPixels = Math.Max(0, leftRoomPixels);
        rightRoomPixels = Math.Max(0, rightRoomPixels);

        if (Activity == AutonomousActivityState.Walking)
        {
            AdvanceTrip(delta, motion, leftRoomPixels, rightRoomPixels, pixelsPerUnit);
            return;
        }
        if (Activity == AutonomousActivityState.Stopping)
        {
            if (motion.State == PetState.Idle) FinishTrip();
            return;
        }

        // Timed still activities begin only once the existing contact-preserving
        // stop and return-to-front have completed. No pose is authored here.
        if (motion.State != PetState.Idle) return;
        _remaining -= delta;
        if (Activity is AutonomousActivityState.Observe or AutonomousActivityState.Rest &&
            _remaining <= LeadSeconds && _tripDirection == 0)
            _tripDirection = ChooseDirection(leftRoomPixels, rightRoomPixels,
                WalkMotion.MaximumStoppingDistance * pixelsPerUnit + EdgeMarginPixels);
        if (_remaining > 1e-12) return;
        switch (Activity)
        {
            case AutonomousActivityState.Observe:
            case AutonomousActivityState.Rest:
                BeginTrip(motion, leftRoomPixels, rightRoomPixels, pixelsPerUnit);
                break;
            case AutonomousActivityState.Cooldown:
                BeginWait(AutonomousActivityState.Observe, 2, 5);
                break;
        }
    }

    private void BeginTrip(PetMotion motion, double leftRoom, double rightRoom, double pixelsPerUnit)
    {
        var minimumRoom = WalkMotion.MaximumStoppingDistance * pixelsPerUnit + EdgeMarginPixels;
        var canLeft = leftRoom >= minimumRoom;
        var canRight = rightRoom >= minimumRoom;
        if (!canLeft && !canRight)
        {
            BeginRest();
            return;
        }

        if (_tripDirection == 0 || (_tripDirection < 0 ? !canLeft : !canRight))
            _tripDirection = ChooseDirection(leftRoom, rightRoom, minimumRoom);
        var room = _tripDirection < 0 ? leftRoom : rightRoom;
        _crossing = room >= 205 && _random.NextDouble() < .52;
        _tripScale = pixelsPerUnit;
        var distance = _crossing ? Between(205, MaximumWalkPixels) : Between(MinimumWalkPixels, 152);
        _tripDistancePixels = Math.Min(distance, room - EdgeMarginPixels);
        _tripMinimumPixels = Math.Min(MinimumWalkPixels, _tripDistancePixels);
        _tripStartX = motion.Pose.X;
        _tripElapsed = 0;
        var tempo = _crossing ? Between(1.31, 1.48) : Between(1.02, 1.13);
        if (motion.Start(_tripDirection, patrol: false, tempo: tempo))
        {
            _lastDirection = _tripDirection;
            Activity = AutonomousActivityState.Walking;
            DecisionSerial++;
        }
        else BeginWait(AutonomousActivityState.Cooldown, 3, 5);
    }

    private void AdvanceTrip(double delta, PetMotion motion, double leftRoom, double rightRoom, double pixelsPerUnit)
    {
        if (motion.State == PetState.Idle)
        {
            CancelTrip();
            BeginRest();
            return;
        }
        if (motion.State == PetState.Stopping)
        {
            Activity = AutonomousActivityState.Stopping;
            return;
        }

        _tripElapsed += delta;
        var stop = _tripElapsed >= TripTimeoutSeconds;
        if (motion.State is PetState.Starting or PetState.Walking)
        {
            // Forecast through the coming host frame so a new planted stop
            // endpoint cannot silently advance beyond the selected destination.
            var nextStopX = motion.PredictFrontStopX(delta);
            var nextTravel = _tripDirection * (nextStopX - _tripStartX) * pixelsPerUnit;
            var currentStopX = motion.PredictFrontStopX(0);
            var currentTravel = _tripDirection * (currentStopX - _tripStartX) * pixelsPerUnit;
            var room = _tripDirection < 0 ? leftRoom : rightRoom;
            var stopRoom = _tripDirection * (nextStopX - motion.Pose.X) * pixelsPerUnit;

            // Planted stopping positions are discrete. In open space keep the
            // first complete minimum-length trip, then stop before crossing the random
            // target. Near an edge the available room always takes precedence.
            stop |= nextTravel >= _tripDistancePixels - 1e-9 && currentTravel >= _tripMinimumPixels - 1e-9;
            stop |= stopRoom >= room - EdgeMarginPixels - 1e-9;
        }
        if (!stop) return;
        motion.Stop();
        Activity = AutonomousActivityState.Stopping;
        CancelTrip();
    }

    private void FinishTrip()
    {
        // Sometimes continue exploring after a brief look around. Bound the
        // sequence so random choices cannot create endless back-and-forth pacing.
        if (_briefPausesInRow < MaximumBriefPausesInRow && _random.NextDouble() < BriefPauseChance)
        {
            _briefPausesInRow++;
            BeginWait(AutonomousActivityState.Observe, 2, 5);
        }
        else BeginRest();
    }

    private void BeginRest()
    {
        _briefPausesInRow = 0;
        BeginWait(AutonomousActivityState.Rest, 8, 16);
    }

    private void BeginWait(AutonomousActivityState activity, double minimum, double maximum)
    {
        Activity = activity;
        _waitDuration = _remaining = Between(minimum, maximum);
        _tripDirection = 0;
        _lookSide = _random.Next(2) == 0 ? -1 : 1;
        DecisionSerial++;
    }

    private double Between(double minimum, double maximum) => minimum + _random.NextDouble() * (maximum - minimum);

    private void CancelTrip()
    {
        _tripStartX = _tripDistancePixels = _tripMinimumPixels = _tripElapsed = 0;
        _tripDirection = 0;
    }
}
