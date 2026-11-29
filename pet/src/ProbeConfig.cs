namespace DesktopPet;

internal static class ProbeConfig
{
    public const int FramesPerSecond = 60;
    public const float CubeSide = 0.95f;
    public const float CubeOffset = 0.9f;
    public const float CameraSize = 4.0f;
    public const float DegreesPerSecond = 25f;
    public const double SampleSeconds = 10;
    public const double ClickFlashSeconds = 0.15;
    public const int DragThresholdPixels = 4;
    public const double DesktopPollSeconds = 0.25;
    public const int HiddenFramesPerSecond = 5;
    // Physical client pixels on the current primary screen, based on the user's
    // screenshot. This is not a per-monitor-DPI promise.
    public const int CharacterHeightPixels = 256;
    public const int GroundInsetPixels = 1;
    public const int CharacterEdgePaddingPixels = 2;
    public const float PickMarkerRadiusPixels = 3;
    // Diagnostic defaults relative to the current 256px character. These are
    // not validated physical launch limits and never apply an impulse.
    public const double TrajectoryWindowSeconds = 0.12;
    public const double TrajectoryMinimumSpanSeconds = 0.025;
    public const double TrajectoryMaximumGapSeconds = 0.1;
    public const float TrajectoryMaximumInputPixelsPerSecond = CharacterHeightPixels * 40;
    public const float TrajectorySpeedLimitPixelsPerSecond = CharacterHeightPixels * 8;
    public const int TrajectorySampleCapacity = 64;
    // Stage 3.2a proxy only: not six-body mass, joints or launch tuning.
    public const float PhysicsPixelsPerUnit = 128;
    public const int PhysicsMinimumWorkAreaPixels = 384;
    public const float PhysicsBodyWidth = 1;
    public const float PhysicsBodyHeight = 2;
    public const float PhysicsBodyDepth = 0.5f;
    public const float PhysicsDepthHalfExtent = 1.25f;
    // A spatial six-part fall needs room to tip front/back without propping the
    // head against a depth wall. The planar single-box fixture keeps its field.
    public const float RagdollDepthHalfExtent = 2.5f;
    // One skin-model pixel (8 desktop pixels at the current scale). This is a
    // proximal slab allowance, not a general penetration/contact tolerance.
    public const float RagdollSeamBand = 1f / 16f;
    public const float RagdollSeamCollisionMargin = .005f;
    public const float PhysicsWallThickness = 0.5f;
    public const float PhysicsLinearDamp = 0.1f;
    public const float PhysicsAngularDamp = 0.6f;
    public const float PhysicsFriction = 0.8f;
    public const float PhysicsBounce = 0.05f;
    public const double PhysicsStallSeconds = 1;
    public const double PhysicsTraceIntervalSeconds = 0.1;
    public const int PhysicsTraceSampleCount = 50;
    // Mass=1 single box at 120Hz: faster target plus bounded point force.
    // These gains are not transferable to six bodies or a 60Hz solver.
    public const float PhysicsGrabStiffness = 1000;
    public const float PhysicsGrabDamping = 24;
    public const float PhysicsGrabMaximumForce = 300;
    public const float PhysicsGrabTargetSpeed = 18;
    public const float PhysicsGrabAngularDamping = 8;
    public const float PhysicsGrabMaximumTorque = 80;
    public const double PhysicsGrabMaximumStep = .1;
}
