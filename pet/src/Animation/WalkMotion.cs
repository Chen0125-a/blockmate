namespace DesktopPet.Animation;

internal enum WalkState { Standing, Starting, Walking, Stopping }

internal sealed class WalkMotion
{
    internal const double ShiftSeconds = .18;
    internal const double AccelerationSeconds = .28;
    internal const double BrakeSeconds = .28;
    private enum Segment { None, ShiftIn, Accelerate, Cruise, Coast, Brake, ShiftOut }
    private Segment _segment;
    private double _elapsed;
    private double _duration;
    private double _phase;
    private double _segmentPhaseStart;
    private double _originPhaseForward;
    private double _originForward;
    private double _stopMidpoint;

    public WalkState State { get; private set; } = WalkState.Standing;
    public WalkPose Pose { get; private set; }
    public static double ForwardSpeed { get; } =
        StraightWalk.Sample(StraightWalk.HalfStepSeconds).Forward / StraightWalk.HalfStepSeconds;

    // A stop target is less than one half-step beyond the BrakeSeconds/2 phase-seconds
    // consumed by braking. Startup stops travel no farther than this bound.
    public static double MaximumStoppingDistance =>
        ForwardSpeed * (StraightWalk.HalfStepSeconds + BrakeSeconds / 2);

    public bool Start(bool leftFootFirst = false)
    {
        if (State != WalkState.Standing) return false;
        _originForward = Pose.Forward;
        // The first foot is the SWING foot, opposite the initial supporting side.
        _phase = StraightWalk.HalfStepSeconds * (leftFootFirst ? 1.5 : .5);
        _originPhaseForward = StraightWalk.Sample(_phase).Forward;
        State = WalkState.Starting;
        BeginSegment(Segment.ShiftIn, ShiftSeconds);
        Pose = StraightWalk.FlatPose(PhasePose(), 0);
        return true;
    }

    public void RequestStop()
    {
        if (State is WalkState.Standing or WalkState.Stopping) return;
        State = WalkState.Stopping;
        if (_segment == Segment.Cruise) ScheduleStop();
        // During weight shift, finish it then shift back without moving forward.
        // During acceleration, finish the same curve then schedule the next
        // midpoint. State changes immediately, but pose and velocity do not jump.
    }

    // Preview the existing stop schedule, including the last complete planted
    // step. The value-only copy avoids a second braking formula drifting away
    // from the actual segment transitions or moving the live character.
    public double PredictStoppingForward(double lookAhead)
    {
        if (!double.IsFinite(lookAhead) || lookAhead < 0 || lookAhead > 1.5)
            throw new ArgumentOutOfRangeException(nameof(lookAhead));
        var preview = (WalkMotion)MemberwiseClone();
        preview.Advance(lookAhead);
        preview.RequestStop();
        preview.Advance(3);
        if (preview.State != WalkState.Standing)
            throw new InvalidOperationException("Stop forecast exceeded the gait's bounded stopping time.");
        return preview.Pose.Forward;
    }

    public void Advance(double delta)
    {
        if (!double.IsFinite(delta) || delta < 0)
            throw new ArgumentOutOfRangeException(nameof(delta), "Delta must be finite and nonnegative.");
        var remaining = delta;
        while (remaining > 0 && State != WalkState.Standing)
        {
            if (_segment == Segment.Cruise)
            {
                _phase += remaining;
                Pose = PhasePose();
                return;
            }
            var available = _duration - _elapsed;
            var consumed = Math.Min(remaining, available);
            var finished = consumed >= available;
            _elapsed = finished ? _duration : _elapsed + consumed;
            remaining -= consumed;
            EvaluateSegment();
            if (finished) FinishSegment();
        }
    }

    public void Reset()
    {
        State = WalkState.Standing;
        Pose = default;
        _segment = Segment.None;
        _elapsed = _duration = _phase = _segmentPhaseStart = 0;
        _originPhaseForward = _originForward = _stopMidpoint = 0;
    }

    private void BeginSegment(Segment segment, double duration)
    {
        _segment = segment;
        _duration = duration;
        _elapsed = 0;
        _segmentPhaseStart = _phase;
    }

    private void ScheduleStop()
    {
        var half = StraightWalk.HalfStepSeconds;
        _stopMidpoint = (Math.Floor((_phase - half / 2) / half) + 1) * half + half / 2;
        if (_stopMidpoint - _phase < BrakeSeconds / 2 - 1e-12) _stopMidpoint += half;
        BeginSegment(Segment.Coast, Math.Max(0, _stopMidpoint - _phase - BrakeSeconds / 2));
    }

    private void EvaluateSegment()
    {
        var u = _duration == 0 ? 1 : _elapsed / _duration;
        switch (_segment)
        {
            case Segment.ShiftIn:
            case Segment.ShiftOut:
                var midpoint = PhasePose();
                var fraction = _segment == Segment.ShiftIn ? Smooth(u) : 1 - Smooth(u);
                var roll = (midpoint.LeftSupport ? -1 : 1) * StraightWalk.RollRadians * fraction;
                Pose = StraightWalk.FlatPose(midpoint, roll);
                break;
            case Segment.Accelerate:
                _phase = _segmentPhaseStart + _duration * IntegratedSmooth(u);
                Pose = PhasePose();
                break;
            case Segment.Coast:
                _phase = _segmentPhaseStart + _elapsed;
                Pose = PhasePose();
                break;
            case Segment.Brake:
                _phase = _segmentPhaseStart + _duration * (u - IntegratedSmooth(u));
                Pose = PhasePose();
                break;
        }
    }

    private void FinishSegment()
    {
        switch (_segment)
        {
            case Segment.ShiftIn:
                BeginSegment(State == WalkState.Stopping ? Segment.ShiftOut : Segment.Accelerate,
                    State == WalkState.Stopping ? ShiftSeconds : AccelerationSeconds);
                break;
            case Segment.Accelerate:
                if (State == WalkState.Stopping) ScheduleStop();
                else { State = WalkState.Walking; BeginSegment(Segment.Cruise, 0); }
                break;
            case Segment.Coast:
                BeginSegment(Segment.Brake, BrakeSeconds);
                break;
            case Segment.Brake:
                _phase = _stopMidpoint;
                Pose = PhasePose();
                BeginSegment(Segment.ShiftOut, ShiftSeconds);
                break;
            case Segment.ShiftOut:
                State = WalkState.Standing;
                _segment = Segment.None;
                break;
        }
    }

    private WalkPose PhasePose()
    {
        var pose = StraightWalk.Sample(_phase);
        return pose with { Forward = _originForward + pose.Forward - _originPhaseForward };
    }

    private static double Smooth(double u) => u * u * (3 - 2 * u);
    private static double IntegratedSmooth(double u) => u * u * u - .5 * u * u * u * u;
}
