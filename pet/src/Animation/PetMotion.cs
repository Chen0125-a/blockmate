namespace DesktopPet.Animation;

internal enum PetState { Idle, Turning, Starting, Walking, Stopping }

internal readonly record struct PetPose(double X, double Y, double Z, double Yaw, double Roll,
    double Pitch, double LeftLegAngle, double RightLegAngle, double LeftArmAngle,
    double RightArmAngle, double HeadYaw, double HeadPitch);

internal sealed class PetMotion
{
    private const double TickSeconds = 1.0 / 240;
    private const double HeadReturnSeconds = .3;
    private static readonly double[] PatrolWaits = [3.4, 4.2, 3.7];
    private static readonly double[] GlanceYawDegrees = [10, -8, 6, -10];
    private static readonly double[] GlancePitchDegrees = [-2, 3, -1, 2];
    private readonly WalkMotion _gait = new();
    private double _accumulator;
    private double _strideTempo = 1;
    private bool _relaxedArms;
    private double _walkOriginX, _walkOriginZ, _walkStartForward;
    private double _turnOriginX, _turnOriginZ, _turnFrom, _turnTo, _turnElapsed, _turnDuration, _pivotSeconds;
    private double _cancelTurnAt = double.PositiveInfinity;
    private bool _walkAfterTurn, _reversePending, _nextLeftFootFirst;
    private double _idleElapsed, _idleDeadline;
    private int _waitIndex;
    private double _headStartYaw, _headStartPitch, _headReturnElapsed;

    public PetState State { get; private set; } = PetState.Idle;
    public PetPose Pose { get; private set; }
    public int Direction { get; private set; } = 1;
    public bool Patrol { get; private set; }
    public WalkState GaitState => _gait.State;

    // A head-only owner hands its visible pose back immediately before Start.
    // Start's existing bounded return then owns the transition; no body rewrite.
    public bool AdoptHeadPose(double yaw, double pitch)
    {
        if (!double.IsFinite(yaw) || !double.IsFinite(pitch) || Math.Abs(yaw) > Math.PI / 2 || Math.Abs(pitch) > Math.PI / 2)
            throw new ArgumentOutOfRangeException(nameof(yaw));
        if (State != PetState.Idle) return false;
        Pose = Pose with { HeadYaw = yaw, HeadPitch = pitch };
        _headStartYaw = yaw;
        _headStartPitch = pitch;
        _idleElapsed = 0;
        return true;
    }

    public bool Start(int direction, bool patrol = false, double tempo = 1)
    {
        if (direction is not (1 or -1)) throw new ArgumentOutOfRangeException(nameof(direction));
        if (State != PetState.Idle) return false;
        if (!double.IsFinite(tempo) || tempo is < .75 or > 1.5)
            throw new ArgumentOutOfRangeException(nameof(tempo));
        _strideTempo = tempo;
        _relaxedArms = tempo != 1;
        Direction = direction;
        Patrol = patrol;
        _reversePending = false;
        _headStartYaw = Pose.HeadYaw;
        _headStartPitch = Pose.HeadPitch;
        _headReturnElapsed = 0;
        BeginTurn(direction * Math.PI / 2, walkAfter: true);
        return true;
    }

    public void Stop()
    {
        // Cancel intent even while already Idle or returning to the front.
        Patrol = false;
        _reversePending = false;
        _walkAfterTurn = false;
        if (State is PetState.Starting or PetState.Walking)
        {
            _gait.RequestStop();
            State = PetState.Stopping;
        }
        else if (State == PetState.Turning && _turnTo != 0 && double.IsPositiveInfinity(_cancelTurnAt))
        {
            // Finish the current contact pivot before changing its target. A
            // sampled step boundary is flat; starting another turn there is safe.
            var sample = TurnMotion.Sample(_turnFrom, _turnTo, _turnElapsed);
            _cancelTurnAt = Math.Min(_turnDuration, (sample.StepIndex + 1) * _pivotSeconds);
        }
    }

    public void BoundaryStop()
    {
        if (State is not (PetState.Starting or PetState.Walking)) return;
        _reversePending = Patrol;
        _gait.RequestStop();
        State = PetState.Stopping;
    }

    public double PredictFrontStopX(double lookAhead)
    {
        if (!double.IsFinite(lookAhead) || lookAhead < 0 || lookAhead > 1)
            throw new ArgumentOutOfRangeException(nameof(lookAhead));
        if (State is not (PetState.Starting or PetState.Walking or PetState.Stopping))
            throw new InvalidOperationException("A front-stop forecast requires an active gait.");
        var ticks = Math.Floor((_accumulator + lookAhead + 1e-12) / TickSeconds);
        var forward = _gait.PredictStoppingForward(Math.Min(1, ticks * TickSeconds) * _strideTempo);
        var yaw = Direction * Math.PI / 2;
        var turn = TurnMotion.Sample(yaw, 0, TurnMotion.Duration(yaw, 0));
        return _walkOriginX + Direction * (forward - _walkStartForward) + turn.X;
    }

    public void Reset()
    {
        _gait.Reset();
        State = PetState.Idle;
        Pose = default;
        Direction = 1;
        Patrol = false;
        _accumulator = _walkOriginX = _walkOriginZ = _walkStartForward = 0;
        _turnOriginX = _turnOriginZ = _turnFrom = _turnTo = _turnElapsed = _turnDuration = _pivotSeconds = 0;
        _cancelTurnAt = double.PositiveInfinity;
        _walkAfterTurn = _reversePending = _nextLeftFootFirst = false;
        _idleElapsed = _idleDeadline = 0;
        _waitIndex = 0;
        _headStartYaw = _headStartPitch = _headReturnElapsed = 0;
    }

    public void Advance(double delta)
    {
        if (!double.IsFinite(delta) || delta < 0 || delta > 1)
            throw new ArgumentOutOfRangeException(nameof(delta), "Delta must be finite and between zero and one second.");
        _accumulator += delta;
        // Bounded by 241 iterations per call. The small tolerance only absorbs
        // summation roundoff so 30/60/144 Hz partitions consume the same ticks.
        while (_accumulator + 1e-12 >= TickSeconds)
        {
            _accumulator = Math.Max(0, _accumulator - TickSeconds);
            Tick();
        }
    }

    private void Tick()
    {
        switch (State)
        {
            case PetState.Idle:
                TickIdle();
                break;
            case PetState.Turning:
                TickTurn();
                break;
            default:
                _gait.Advance(TickSeconds * _strideTempo);
                ApplyGait();
                State = _gait.State switch
                {
                    WalkState.Starting => PetState.Starting,
                    WalkState.Walking => PetState.Walking,
                    WalkState.Stopping => PetState.Stopping,
                    _ => PetState.Stopping
                };
                if (_gait.State == WalkState.Standing) BeginTurn(0, walkAfter: false);
                break;
        }
        if (State != PetState.Idle)
        {
            _headReturnElapsed = Math.Min(HeadReturnSeconds, _headReturnElapsed + TickSeconds);
            var remaining = 1 - Smooth(_headReturnElapsed / HeadReturnSeconds);
            Pose = Pose with { HeadYaw = _headStartYaw * remaining, HeadPitch = _headStartPitch * remaining };
        }
    }

    private void BeginTurn(double targetYaw, bool walkAfter)
    {
        _turnOriginX = Pose.X;
        _turnOriginZ = Pose.Z;
        _turnFrom = Pose.Yaw;
        _turnTo = targetYaw;
        _turnElapsed = 0;
        _turnDuration = TurnMotion.Duration(_turnFrom, _turnTo);
        var end = TurnMotion.Sample(_turnFrom, _turnTo, _turnDuration);
        _pivotSeconds = _turnDuration / (end.StepIndex + 1);
        _cancelTurnAt = double.PositiveInfinity;
        _walkAfterTurn = walkAfter;
        State = PetState.Turning;
        if (_turnDuration == 0) EnterIdle();
    }

    private void TickTurn()
    {
        var finishAt = Math.Min(_turnDuration, _cancelTurnAt);
        _turnElapsed = Math.Min(finishAt, _turnElapsed + TickSeconds);
        if (_turnElapsed >= finishAt - 1e-12) _turnElapsed = finishAt;
        var turn = TurnMotion.Sample(_turnFrom, _turnTo, _turnElapsed);
        Pose = new PetPose(_turnOriginX + turn.X, turn.Y, _turnOriginZ + turn.Z,
            turn.Yaw, turn.Roll, turn.Pitch, 0, 0, 0, 0, Pose.HeadYaw, Pose.HeadPitch);
        if (_turnElapsed < finishAt) return;
        if (!double.IsPositiveInfinity(_cancelTurnAt))
        {
            BeginTurn(0, walkAfter: false);
        }
        else if (_walkAfterTurn)
        {
            _walkOriginX = Pose.X;
            _walkOriginZ = Pose.Z;
            _walkStartForward = _gait.Pose.Forward;
            _gait.Start(_nextLeftFootFirst);
            _nextLeftFootFirst = !_nextLeftFootFirst;
            State = PetState.Starting;
            ApplyGait();
        }
        else EnterIdle();
    }

    private void ApplyGait()
    {
        var gait = _gait.Pose;
        // Feet, pelvis and native movement still use the same planted gait.
        // Shoulders follow a fraction later and carry slightly further on brisk trips.
        var armGain = .91 + (_strideTempo - 1) * .45;
        var follow = 1 - Math.Exp(-TickSeconds / .055);
        var leftArm = _relaxedArms ? Pose.LeftArmAngle + (-armGain * gait.LeftLegAngle - Pose.LeftArmAngle) * follow : gait.LeftArmAngle;
        var rightArm = _relaxedArms ? Pose.RightArmAngle + (-armGain * gait.RightLegAngle - Pose.RightArmAngle) * follow : gait.RightArmAngle;
        Pose = new PetPose(_walkOriginX + Direction * (gait.Forward - _walkStartForward),
            gait.RootHeight, _walkOriginZ - Direction * gait.SideOffset,
            Direction * Math.PI / 2, gait.BodyRoll, 0,
            gait.LeftLegAngle, gait.RightLegAngle, leftArm, rightArm,
            Pose.HeadYaw, Pose.HeadPitch);
    }

    private void EnterIdle()
    {
        State = PetState.Idle;
        _idleElapsed = 0;
        _headStartYaw = Pose.HeadYaw;
        _headStartPitch = Pose.HeadPitch;
        if (_reversePending && Patrol)
        {
            _idleDeadline = PatrolWaits[_waitIndex];
            _waitIndex = (_waitIndex + 1) % PatrolWaits.Length;
        }
    }

    private void TickIdle()
    {
        _idleElapsed += TickSeconds;
        var sequence = (int)(Math.Floor(_idleElapsed / 4.4) % GlanceYawDegrees.Length);
        var time = _idleElapsed % 4.4;
        var amount = time < .8 ? 0 : time < 1.4 ? Smooth((time - .8) / .6)
            : time < 2 ? 1 : time < 2.8 ? 1 - Smooth((time - 2) / .8) : 0;
        var oldHead = 1 - Smooth(_idleElapsed / HeadReturnSeconds);
        Pose = Pose with
        {
            HeadYaw = oldHead * _headStartYaw + GlanceYawDegrees[sequence] * Math.PI / 180 * amount,
            HeadPitch = oldHead * _headStartPitch + GlancePitchDegrees[sequence] * Math.PI / 180 * amount
        };
        if (_reversePending && Patrol && _idleElapsed >= _idleDeadline - 1e-12)
            Start(-Direction, patrol: true);
    }

    private static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
