namespace DesktopPet.Animation;

internal enum PoseSegment
{
    Head = 0, Torso = 1, LeftUpperArm = 2, LeftLowerArm = 3, RightUpperArm = 4, RightLowerArm = 5,
    LeftUpperLeg = 6, LeftLowerLeg = 7, RightUpperLeg = 8, RightLowerLeg = 9
}

// Angles are radians around local X (pitch), Y (yaw) and Z (roll).
// This is a fixed ten-segment contract, not a list of Godot node or pick IDs.
internal readonly record struct PoseRotation(double Pitch, double Yaw, double Roll);

// The rest root is at the feet. Translation uses world units (1 unit = 16 skin
// pixels), not desktop pixels or the fixture's hip-origin coordinate system.
// Root rotation composes Yaw(Y) * Roll(Z) * Pitch(X), matching the contact sampler.
internal readonly record struct RootPose(double X, double Y, double Z, PoseRotation Rotation);

// Segment rotations are relative to their rest frames; lower-arm/leg rotations
// are relative to the corresponding upper segment. Rest geometry stays in the
// renderer; these fields do not split its current 12-pixel limb boxes or create bones.
internal readonly record struct CharacterPose(RootPose Root, PoseRotation Head, PoseRotation Torso,
    PoseRotation LeftUpperArm, PoseRotation LeftLowerArm, PoseRotation RightUpperArm, PoseRotation RightLowerArm,
    PoseRotation LeftUpperLeg, PoseRotation LeftLowerLeg, PoseRotation RightUpperLeg, PoseRotation RightLowerLeg)
{
    public static CharacterPose FromLegacy(PetPose pose) => new(
        new(pose.X, pose.Y, pose.Z, new(pose.Pitch, pose.Yaw, pose.Roll)),
        new(pose.HeadPitch, pose.HeadYaw, 0), default,
        new(pose.LeftArmAngle, 0, 0), default, new(pose.RightArmAngle, 0, 0), default,
        new(pose.LeftLegAngle, 0, 0), default, new(pose.RightLegAngle, 0, 0), default);

    public PoseRotation GetRotation(PoseSegment segment) => segment switch
    {
        PoseSegment.Head => Head,
        PoseSegment.Torso => Torso,
        PoseSegment.LeftUpperArm => LeftUpperArm,
        PoseSegment.LeftLowerArm => LeftLowerArm,
        PoseSegment.RightUpperArm => RightUpperArm,
        PoseSegment.RightLowerArm => RightLowerArm,
        PoseSegment.LeftUpperLeg => LeftUpperLeg,
        PoseSegment.LeftLowerLeg => LeftLowerLeg,
        PoseSegment.RightUpperLeg => RightUpperLeg,
        PoseSegment.RightLowerLeg => RightLowerLeg,
        _ => throw new ArgumentOutOfRangeException(nameof(segment), segment, "Unknown character pose segment.")
    };

    // The current six-box view cannot display the complete ten-segment domain.
    // Reject unsupported input before it can silently lose a joint rotation.
    public void ValidateSixBoxCompatibility()
    {
        RequireFinite(Root.X, "Root.X");
        RequireFinite(Root.Y, "Root.Y");
        RequireFinite(Root.Z, "Root.Z");
        RequireFinite(Root.Rotation, "Root.Rotation");
        RequireFinite(Head, nameof(Head));
        RequireFinite(Torso, nameof(Torso));
        RequireFinite(LeftUpperArm, nameof(LeftUpperArm));
        RequireFinite(LeftLowerArm, nameof(LeftLowerArm));
        RequireFinite(RightUpperArm, nameof(RightUpperArm));
        RequireFinite(RightLowerArm, nameof(RightLowerArm));
        RequireFinite(LeftUpperLeg, nameof(LeftUpperLeg));
        RequireFinite(LeftLowerLeg, nameof(LeftLowerLeg));
        RequireFinite(RightUpperLeg, nameof(RightUpperLeg));
        RequireFinite(RightLowerLeg, nameof(RightLowerLeg));

        if (Torso != default || LeftLowerArm != default || RightLowerArm != default ||
            LeftLowerLeg != default || RightLowerLeg != default)
            throw new NotSupportedException("The six-box view requires neutral torso, elbow and knee rotations.");
        if (Head.Roll != 0 || LeftUpperArm.Yaw != 0 || LeftUpperArm.Roll != 0 ||
            RightUpperArm.Yaw != 0 || RightUpperArm.Roll != 0 ||
            LeftUpperLeg.Yaw != 0 || LeftUpperLeg.Roll != 0 ||
            RightUpperLeg.Yaw != 0 || RightUpperLeg.Roll != 0)
            throw new NotSupportedException("The six-box view supports head pitch/yaw and upper-limb pitch only.");
    }

    private static void RequireFinite(PoseRotation rotation, string name)
    {
        RequireFinite(rotation.Pitch, name, nameof(PoseRotation.Pitch));
        RequireFinite(rotation.Yaw, name, nameof(PoseRotation.Yaw));
        RequireFinite(rotation.Roll, name, nameof(PoseRotation.Roll));
    }

    private static void RequireFinite(double value, string name, string? component = null)
    {
        if (!double.IsFinite(value) || value < -float.MaxValue || value > float.MaxValue)
            throw new ArgumentOutOfRangeException(component == null ? name : name + "." + component, value,
                "Pose values must be finite and within the finite float range.");
    }
}
