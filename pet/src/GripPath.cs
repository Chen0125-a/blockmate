using Godot;

namespace DesktopPet.Physics;

/// <summary>Bridge repeated Windows pointer packets at the solver's fixed timestep.
/// Owns only the pin trajectory. Body and release velocities belong to Jolt.</summary>
internal sealed class GripPath
{
    private Vector3 _previous, _velocity;
    private float _age, _interval;

    public bool IsStill => _age > .04f;
    public float RecentLateralSpeed => IsStill ? 0 : MathF.Abs(_velocity.X);

    public void Reset(Vector3 point)
    {
        _previous = point;
        _velocity = Vector3.Zero;
        _age = 0;
        _interval = 1f / 120;
    }

    public Vector3 Advance(Vector3 point, float dt, float maxSpeed, float displayPeriod)
    {
        _age += dt;
        var delta = point - _previous;
        if (delta.LengthSquared() > 1e-10f)
        {
            _interval = Math.Clamp(_age, dt, .05f);
            var measured = (delta / _interval).LimitLength(maxSpeed);
            // A packet after a pause or reversal starts a new stroke.
            _velocity = IsStill || measured.Dot(_velocity) <= 0
                ? measured : _velocity.Lerp(measured, 1 - MathF.Exp(-_interval / .009f));
            _previous = point;
            _age = 0;
        }

        // Lead for at most one expected packet. Match both slope and position
        // where extrapolation changes to a critically damped return to the pin.
        float time = _age + dt;
        float horizon = Math.Max(dt, displayPeriod);
        // The solver exposes the pin on its following tick. When several
        // frames share a sparse input packet, don't hold the wrist back by
        // more than the remaining ticks of one display frame.
        float delay = Math.Min(.74f * _interval, Math.Max(0, displayPeriod - dt));
        float phase = time - delay;
        if (time > horizon)
        {
            float fade = Math.Max(dt, displayPeriod * .5f);
            float past = time - horizon, edge = horizon - delay;
            phase = (edge + (1 + edge / fade) * past) * MathF.Exp(-past / fade);
        }
        return point + _velocity * phase;
    }
}
