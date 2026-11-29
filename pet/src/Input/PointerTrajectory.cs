using System.Numerics;

namespace DesktopPet.Input;

internal readonly record struct TrajectorySample(double Seconds, Vector2 Screen);
internal readonly record struct TrajectoryEstimate(bool Valid, string Reason, Vector2 RawVelocity, Vector2 Velocity,
    bool Clamped, int SampleCount, double SpanSeconds, int IgnoredAfterRelease, int RejectedSamples);

// Bounded observations, not a physical body controller. Times share one monotonic
// clock. Release can predate the last owner-thread poll; estimation is read-only.
internal sealed class PointerTrajectory
{
    private readonly double _window, _minimumSpan, _maximumGap;
    private readonly float _maximumInputSpeed, _speedLimit;
    private readonly int _capacity;
    private readonly List<TrajectorySample> _samples = new();
    private int _rejected;
    public int Count => _samples.Count;
    public IReadOnlyList<TrajectorySample> Samples => _samples;

    public PointerTrajectory(double window, double minimumSpan, double maximumGap,
        float maximumInputSpeed, float speedLimit, int capacity)
    {
        if (!double.IsFinite(window) || !double.IsFinite(minimumSpan) || !double.IsFinite(maximumGap)
            || !float.IsFinite(maximumInputSpeed) || !float.IsFinite(speedLimit)
            || minimumSpan <= 0 || window < minimumSpan || maximumGap < minimumSpan
            || speedLimit <= 0 || maximumInputSpeed < speedLimit || capacity < 3)
            throw new ArgumentOutOfRangeException(nameof(window), "Invalid trajectory time, speed or capacity bounds.");
        _window = window; _minimumSpan = minimumSpan; _maximumGap = maximumGap;
        _maximumInputSpeed = maximumInputSpeed; _speedLimit = speedLimit; _capacity = capacity;
    }

    public string Record(double seconds, Vector2 screen)
    {
        string? rejection = !double.IsFinite(seconds) || !Finite(screen) ? "non-finite"
            : _samples.Count > 0 && seconds <= _samples[^1].Seconds ? "duplicate-or-out-of-order" : null;
        if (rejection != null) { _rejected++; return rejection; }
        if (_samples.Count == _capacity) _samples.RemoveAt(0);
        _samples.Add(new(seconds, screen));
        return "accepted";
    }

    public TrajectoryEstimate Estimate(double releaseSeconds, Vector2 releaseScreen, bool trustedEndpoint)
    {
        var after = trustedEndpoint ? _samples.Count(p => p.Seconds > releaseSeconds) : 0;
        TrajectoryEstimate Invalid(string reason, int count = 0, double span = 0) =>
            new(false, reason, Vector2.Zero, Vector2.Zero, false, count, span, after, _rejected);
        if (!trustedEndpoint) return Invalid("untrusted-release-endpoint");
        if (!double.IsFinite(releaseSeconds) || !Finite(releaseScreen)) return Invalid("non-finite-release");
        var points = _samples.Where(p => p.Seconds <= releaseSeconds).ToList();
        if (points.Count == 0) return Invalid("insufficient-samples");
        if (points[^1].Seconds == releaseSeconds)
        {
            if (points[^1].Screen != releaseScreen) return Invalid("conflicting-release-time");
        }
        else points.Add(new(releaseSeconds, releaseScreen));

        // Retain the last continuous segment. A jump becomes a new seed, never
        // a high-speed link. Keeping raw history lets a delayed release discard
        // a post-release jump without destroying its valid preceding segment.
        var start = 0;
        var continuity = "insufficient-span";
        for (var i = points.Count - 1; i > 0; i--)
        {
            var dt = points[i].Seconds - points[i-1].Seconds;
            if (dt > _maximumGap + 1e-9) { start = i; continuity = "sampling-gap"; break; }
            var dx = (double)points[i].Screen.X - points[i-1].Screen.X;
            var dy = (double)points[i].Screen.Y - points[i-1].Screen.Y;
            if (Math.Sqrt(dx*dx + dy*dy) / dt > _maximumInputSpeed)
            { start = i; continuity = "pointer-jump"; break; }
            if (points[i-1].Seconds <= releaseSeconds - _window) { start = i-1; break; }
        }
        points = points.GetRange(start, points.Count - start);
        var cutoff = releaseSeconds - _window;
        if (points.Count > 1 && points[0].Seconds < cutoff)
        {
            var ratio = (float)((cutoff - points[0].Seconds) / (points[1].Seconds - points[0].Seconds));
            points[0] = new(cutoff, Vector2.Lerp(points[0].Screen, points[1].Screen, ratio));
        }
        var span = releaseSeconds - points[0].Seconds;
        if (points.Count < 2 || span + 1e-9 < _minimumSpan) return Invalid(continuity, points.Count, span);

        // Fit a line to the recent observations using their actual times. This
        // is a short-window estimate, not an instantaneous hardware velocity.
        var meanT = points.Average(p => p.Seconds - releaseSeconds);
        var meanX = points.Average(p => (double)p.Screen.X);
        var meanY = points.Average(p => (double)p.Screen.Y);
        double denominator = 0, numeratorX = 0, numeratorY = 0;
        foreach (var point in points)
        {
            var t = point.Seconds - releaseSeconds - meanT;
            denominator += t*t;
            numeratorX += t*(point.Screen.X - meanX);
            numeratorY += t*(point.Screen.Y - meanY);
        }
        var raw = new Vector2((float)(numeratorX / denominator), (float)(numeratorY / denominator));
        if (!Finite(raw)) return Invalid("non-finite-estimate", points.Count, span);
        var speed = raw.Length();
        var clamped = speed > _speedLimit;
        return new(true, clamped ? "speed-limited" : "valid", raw, clamped ? raw * (_speedLimit/speed) : raw,
            clamped, points.Count, span, after, _rejected);
    }

    private static bool Finite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);
}
