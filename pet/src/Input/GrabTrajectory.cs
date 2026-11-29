using System.Diagnostics;
using Point = System.Drawing.Point;
using Vec2 = Godot.Vector2;
using Vec3 = Godot.Vector3;
using SampleVector = System.Numerics.Vector2;

namespace DesktopPet.Input;

internal readonly record struct GrabTrajectoryResult(TrajectoryEstimate Estimate, Vec3 FrozenSceneVelocity, object LogData);

// One bounded diagnostic per owned gesture. It observes the cursor; it never
// writes a character transform or applies force. All timestamps use Stopwatch.
internal sealed class GrabTrajectory(GrabAnchor anchor, ScreenSceneMap map)
{
    private readonly PointerTrajectory _samples = new(ProbeConfig.TrajectoryWindowSeconds,
        ProbeConfig.TrajectoryMinimumSpanSeconds, ProbeConfig.TrajectoryMaximumGapSeconds,
        ProbeConfig.TrajectoryMaximumInputPixelsPerSecond, ProbeConfig.TrajectorySpeedLimitPixelsPerSecond,
        ProbeConfig.TrajectorySampleCapacity);

    public void Record(Point point, long timestamp) =>
        _samples.Record(Seconds(timestamp), new SampleVector(point.X, point.Y));

    public GrabTrajectoryResult Finish(string terminationReason, Point? releasePoint, long timestamp)
    {
        // Polling up/cancellation has no trustworthy terminal position/time pair.
        // Do not relabel the last held sample as the actual release endpoint.
        var trusted = releasePoint.HasValue && timestamp > 0;
        var end = releasePoint.GetValueOrDefault();
        var estimate = _samples.Estimate(Seconds(timestamp), new SampleVector(end.X, end.Y), trusted);
        var sceneVelocity = map.MapVelocity(new Vec2(estimate.Velocity.X, estimate.Velocity.Y));
        object data = new {
            sessionId = anchor.Id, partId = anchor.Hit.PartId, terminationReason,
            valid = estimate.Valid, reason = estimate.Reason, physicalBinding = "none",
            clock = "Stopwatch observation time; not hardware event time", timestampFrequency = Stopwatch.Frequency,
            coordinateFrame = "screen pixels and frozen start-of-gesture camera-parallel scene plane",
            rawVelocityPixelsPerSecond = V2(estimate.RawVelocity), velocityPixelsPerSecond = V2(estimate.Velocity),
            frozenSceneVelocity = V3(sceneVelocity), clamped = estimate.Clamped,
            samplesUsed = estimate.SampleCount, spanSeconds = estimate.SpanSeconds,
            ignoredAfterRelease = estimate.IgnoredAfterRelease, rejectedSamples = estimate.RejectedSamples,
            windowSeconds = ProbeConfig.TrajectoryWindowSeconds,
            minimumSpanSeconds = ProbeConfig.TrajectoryMinimumSpanSeconds,
            maximumGapSeconds = ProbeConfig.TrajectoryMaximumGapSeconds,
            maximumInputPixelsPerSecond = ProbeConfig.TrajectoryMaximumInputPixelsPerSecond,
            speedLimitPixelsPerSecond = ProbeConfig.TrajectorySpeedLimitPixelsPerSecond,
            releaseSample = trusted ? new { screenPixels = new[] { end.X, end.Y }, timestampSeconds = Seconds(timestamp) } : null,
            samples = _samples.Samples.Select(p => new { screenPixels = V2(p.Screen), timestampSeconds = p.Seconds,
                frozenSceneTarget = V3(map.MapScreen(new Vec2(p.Screen.X, p.Screen.Y))) }).ToArray()
        };
        return new(estimate, sceneVelocity, data);
    }

    private static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;
    private static float[] V2(SampleVector p) => [p.X, p.Y];
    private static float[] V3(Vec3 p) => [p.X, p.Y, p.Z];
}
