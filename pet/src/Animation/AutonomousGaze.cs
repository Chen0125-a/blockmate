using System;

namespace DesktopPet.Animation;

/// <summary>
/// Bounded, frame-rate-independent head attention in physical screen pixels.
/// The host supplies offsets from the head center and pauses calls while suspended.
/// </summary>
public sealed class AutonomousGaze
{
    private const double AttentionRadius = 600;
    public static bool InRange(double x, double y) =>
        Math.Abs(x) <= AttentionRadius && Math.Abs(y) <= AttentionRadius && x * x + y * y <= AttentionRadius * AttentionRadius;
    private const double ResponseSeconds = .25;
    private const double MaximumYaw = 20 * Math.PI / 180;
    private const double MaximumPitch = 12 * Math.PI / 180;

    /// <summary>Radians; positive turns the model's +Z-facing head toward screen right.</summary>
    public double Yaw { get; private set; }

    /// <summary>Radians; positive tilts the model's +Z-facing head toward screen down.</summary>
    public double Pitch { get; private set; }

    /// <summary>
    /// Smoothly follows an in-range pointer, otherwise eases back to neutral.
    /// Unknown pointer positions should use finite zero offsets with attending=false.
    /// Invalid time or coordinates throw before either angle changes.
    /// </summary>
    public void Advance(double dt, double pointerOffsetX, double pointerOffsetY, bool attending)
    {
        if (!double.IsFinite(dt) || dt < 0 || dt > 1)
            throw new ArgumentOutOfRangeException(nameof(dt), "Elapsed time must be finite and between zero and one second.");
        if (!double.IsFinite(pointerOffsetX))
            throw new ArgumentOutOfRangeException(nameof(pointerOffsetX), "Pointer offsets must be finite physical screen pixels.");
        if (!double.IsFinite(pointerOffsetY))
            throw new ArgumentOutOfRangeException(nameof(pointerOffsetY), "Pointer offsets must be finite physical screen pixels.");
        if (dt == 0) return;

        // Reject each component before squaring, so even huge finite inputs cannot overflow.
        var inRange = attending && InRange(pointerOffsetX, pointerOffsetY);
        var targetYaw = inRange ? pointerOffsetX / AttentionRadius * MaximumYaw : 0;
        var targetPitch = inRange ? pointerOffsetY / AttentionRadius * MaximumPitch : 0;
        LookAt(dt, targetYaw, targetPitch);
    }

    public void LookAt(double dt, double targetYaw, double targetPitch)
    {
        if (!double.IsFinite(dt) || dt is < 0 or > 1 || !double.IsFinite(targetYaw) || !double.IsFinite(targetPitch))
            throw new ArgumentOutOfRangeException(nameof(dt));
        targetYaw = Math.Clamp(targetYaw, -MaximumYaw, MaximumYaw);
        targetPitch = Math.Clamp(targetPitch, -MaximumPitch, MaximumPitch);
        var blend = 1 - Math.Exp(-dt / ResponseSeconds);
        Yaw += (targetYaw - Yaw) * blend;
        Pitch += (targetPitch - Pitch) * blend;
    }

    public void Reset()
    {
        Yaw = 0;
        Pitch = 0;
    }
}
