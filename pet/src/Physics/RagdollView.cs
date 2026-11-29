using Godot;
using DesktopPet.Rendering;
using Rect = System.Drawing.Rectangle;

namespace DesktopPet.Physics;

// Limits are Godot joint-frame angles in radians, not world Euler angles.
// Jolt uses twist-X / pyramid-swing-YZ internally. Keep local reference frames
// with the anchors so diagnostics remain meaningful after the whole rig turns.
internal sealed record RagdollLink(string Name, RigidBody3D Parent, RigidBody3D Child,
    Generic6DofJoint3D Joint, Vector3 ParentAnchor, Vector3 ChildAnchor,
    Basis ParentFrame, Basis ChildFrame, Vector3 Lower, Vector3 Upper);

// Stage 3.3a spatial extension: six intact boxes and five passive joints. Only the physics server
// writes body transforms after construction; this view has no grab controller.
internal sealed class RagdollView : PhysicsDesktopView
{
    private readonly List<RagdollLink> _links = [];
    public IReadOnlyList<RagdollLink> Links => _links;
    public bool LimitedSeams { get; }

    public RagdollView(Node parent, Rect workArea, bool limitedSeams = false, World3D? sharedWorld = null)
        : base(parent, workArea, "RagdollScene", ProbeConfig.RagdollDepthHalfExtent, sharedWorld)
    {
        LimitedSeams = limitedSeams;
        try { CreateBodiesAndJoints(workArea); }
        catch { Dispose(); throw; }
    }

    private void CreateBodiesAndJoints(Rect workArea)
    {
        var material = SteveGeometry.CreateMaterial();
        // A deterministic spatial release, not a scripted tumble. After release,
        // gravity, the joint limits and actual box contacts own every pose.
        var initialBasis = Basis.FromEuler(new Vector3(15, 30, -15) * (Mathf.Pi / 180));
        var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
        foreach (var part in SteveGeometry.Parts)
        {
            var half = part.Size / 2;
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                var corner = initialBasis * (part.RestCenter + new Vector3(x * half.X, y * half.Y, z * half.Z));
                min = min.Min(corner);
                max = max.Max(corner);
            }
        }
        // The lowest actual corner starts 0.08 units above the floor, including
        // the initial roll. Center the complete figure inside the fixed world.
        var origin = new Vector3(workArea.Width / ProbeConfig.PhysicsPixelsPerUnit / 2 - (min.X + max.X) / 2,
            .08f - min.Y, 0);
        var parts = new Dictionary<string, RigidBody3D>();
        foreach (var part in SteveGeometry.Parts)
        {
            // Engineering distribution, not human anthropometry. Total = 1 kg.
            var mass = part.Name switch { "Torso" => .4f, "Head" => .2f, _ => .1f };
            var body = new RigidBody3D
            {
                Name = part.Name, Freeze = true, FreezeMode = RigidBody3D.FreezeModeEnum.Static,
                Position = origin + initialBasis * part.RestCenter, Basis = initialBasis,
                Mass = mass,
                GravityScale = 1, ContinuousCd = true,
                LinearDamp = ProbeConfig.PhysicsLinearDamp, LinearDampMode = RigidBody3D.DampMode.Replace,
                AngularDamp = ProbeConfig.PhysicsAngularDamp, AngularDampMode = RigidBody3D.DampMode.Replace,
                ContactMonitor = true, MaxContactsReported = 16,
                CollisionLayer = 1, CollisionMask = 1,
                PhysicsMaterialOverride = new PhysicsMaterial
                    { Friction = ProbeConfig.PhysicsFriction, Bounce = ProbeConfig.PhysicsBounce }
            };
            var mesh = SteveGeometry.CreateMesh(part, material);
            body.AddChild(mesh);
            // Jolt rounds inward within the unchanged box bounds. Cap only
            // this preview's corner radius so visible sharp corners don't
            // pass through the floor while the rounded shape is supported.
            AttachBoxCollision(body,part.Size,LimitedSeams ? ProbeConfig.RagdollSeamCollisionMargin : null);
            Root.AddChild(body);
            BodyNodes.Add(body);
            MeshNodes.Add(mesh);
            parts.Add(part.Name, body);
        }

        var torso = parts["Torso"];
        foreach (var part in SteveGeometry.Parts.Where(part => part.Name != "Torso"))
        {
            var child = parts[part.Name];
            var (lower, upper) = JointLimits(part.Name, LimitedSeams);
            var anchor = origin + initialBasis * part.Pivot;
            var joint = new Generic6DofJoint3D
            {
                Name = part.Name + "Joint", Position = anchor, Basis = initialBasis,
                // The preview excludes exactly three entire body pairs, NOT
                // contacts selected by depth. Narrow angular limits and the
                // measured seam envelope bound the permitted root overlap.
                // All complete boxes still collide with the world/other parts.
                ExcludeNodesFromCollision = LimitedSeams && IsSeamPart(part.Name)
            };
            ConfigureAxis(joint.SetFlagX, joint.SetParamX, lower.X, upper.X);
            ConfigureAxis(joint.SetFlagY, joint.SetParamY, lower.Y, upper.Y);
            ConfigureAxis(joint.SetFlagZ, joint.SetParamZ, lower.Z, upper.Z);
            Root.AddChild(joint);
            joint.NodeA = joint.GetPathTo(torso);
            joint.NodeB = joint.GetPathTo(child);
            _links.Add(new RagdollLink(part.Name + "Joint", torso, child, joint,
                torso.ToLocal(anchor), child.ToLocal(anchor),
                torso.GlobalBasis.Inverse() * joint.GlobalBasis, child.GlobalBasis.Inverse() * joint.GlobalBasis,
                lower, upper));
        }
    }

    private static bool IsSeamPart(string part) => part is "Head" or "LeftLeg" or "RightLeg";

    private static (Vector3 Lower, Vector3 Upper) JointLimits(string part, bool limitedSeams)
    {
        // Engineering ranges for intact blocks, not human anatomical claims.
        // X: forward/backward; Y: twist; Z: sideways. Godot's API sign is
        // opposite the geometric child-relative rotation in isolated-axis tests.
        var degrees = (limitedSeams, part) switch
        {
            (true, "Head") => (new Vector3(-6, -10, -1), new Vector3(6, 10, 1)),
            (true, "LeftLeg" or "RightLeg") => (new Vector3(-16, -10, -3), new Vector3(16, 10, 3)),
            (_, "Head") => (new Vector3(-20, -45, -20), new Vector3(20, 45, 20)),
            (_, "LeftArm") => (new Vector3(-100, -50, -90), new Vector3(100, 50, 10)),
            (_, "RightArm") => (new Vector3(-100, -50, -10), new Vector3(100, 50, 90)),
            (_, "LeftLeg") => (new Vector3(-65, -25, -35), new Vector3(65, 25, 10)),
            (_, "RightLeg") => (new Vector3(-65, -25, -10), new Vector3(65, 25, 35)),
            _ => throw new InvalidOperationException("Unexpected Steve part.")
        };
        return (degrees.Item1 * (Mathf.Pi / 180), degrees.Item2 * (Mathf.Pi / 180));
    }

    public float MaximumSeamEnvelope()
    {
        if (!LimitedSeams) return 0;
        var maximum = 0f;
        foreach (var link in _links.Where(link => IsSeamPart(link.Child.Name)))
        {
            var relative = link.Parent.GlobalBasis.Inverse() * link.Child.GlobalBasis;
            // Each seam cross-section is square. Relative +Y still points
            // along the child's length inside this small angular domain.
            // This half-space bound encloses the actual box intersection in
            // BOTH proximal slabs; SAT's smallest separating depth does not.
            var radius = link.Child.Name == "Head" ? SteveGeometry.Unit * 4 : SteveGeometry.Unit * 2;
            var envelope = (radius * (Mathf.Abs(relative.X.Y) + Mathf.Abs(relative.Z.Y))
                + AnchorError(link)) / relative.Y.Y;
            if (relative.Y.Y <= 0 || !float.IsFinite(envelope)) return float.PositiveInfinity;
            maximum = Math.Max(maximum, envelope);
        }
        return maximum;
    }

    private static void ConfigureAxis(Action<Generic6DofJoint3D.Flag, bool> flag,
        Action<Generic6DofJoint3D.Param, float> param, float lower, float upper)
    {
        flag(Generic6DofJoint3D.Flag.EnableLinearLimit, true);
        param(Generic6DofJoint3D.Param.LinearLowerLimit, 0);
        param(Generic6DofJoint3D.Param.LinearUpperLimit, 0);
        flag(Generic6DofJoint3D.Flag.EnableAngularLimit, true);
        param(Generic6DofJoint3D.Param.AngularLowerLimit, lower);
        param(Generic6DofJoint3D.Param.AngularUpperLimit, upper);
        flag(Generic6DofJoint3D.Flag.EnableLinearMotor, false);
        flag(Generic6DofJoint3D.Flag.EnableMotor, false);
        // Jolt does not implement the generic joint's soft-limit/ERP/damping
        // knobs. Leave them at defaults instead of claiming they tune this rig.
    }

    public override object Snapshot() => new
    {
        mode = "ragdoll", stage = LimitedSeams ? "3.3b-seams-preview" : "3.3a-spatial", backend = BackendName,
        limitedSeams = LimitedSeams,
        seamPolicy = LimitedSeams ? "three excluded pairs; narrow limits; monitored proximal-slab envelope" : "all 15 pairs collide",
        seamBand = LimitedSeams ? ProbeConfig.RagdollSeamBand : 0,
        maxSeamEnvelope = SeamEnvelopeForLog(),
        configuredBackend = ProjectSettings.GetSetting("physics/3d/physics_engine").AsString(),
        space = PhysicsWorld.Space.ToString(),
        ticks = Engine.PhysicsTicksPerSecond, maxPhysicsStepsPerFrame = Engine.MaxPhysicsStepsPerFrame,
        poseOwner = "physics", rotationDomain = "bounded-3D", interaction = "no grabbing",
        paused = Paused, invalidated = Invalidated, workArea = WorkArea,
        pixelsPerUnit = ProbeConfig.PhysicsPixelsPerUnit, totalMass = Finite(BodyNodes.Sum(body => body.Mass)),
        massDistribution = "engineering candidate; total 1 kg; torso 0.4, head 0.2, each limb 0.1",
        gravity = Finite(ProjectSettings.GetSetting("physics/3d/default_gravity").AsDouble()),
        friction = ProbeConfig.PhysicsFriction, bounce = ProbeConfig.PhysicsBounce,
        parts = BodyNodes.Select((body, index) => new
        {
            name = body.Name.ToString(), position = V(body.GlobalPosition), rotation = V(body.GlobalRotation),
            size = V(SteveGeometry.Parts[index].Size), mass = Finite(body.Mass),
            velocity = V(body.LinearVelocity), angularVelocity = V(body.AngularVelocity),
            sleeping = body.Sleeping, frozen = body.Freeze, contacts = body.GetContactCount(),
            continuousCd = body.ContinuousCd, linearDamp = Finite(body.LinearDamp), angularDamp = Finite(body.AngularDamp),
            collisionMargin = body.GetChildren().OfType<CollisionShape3D>().Single().Shape.Margin,
            collisionLayer = body.CollisionLayer, collisionMask = body.CollisionMask,
            collisionExceptions = body.GetCollisionExceptions().Select(other => other.Name.ToString()).ToArray(),
            axisLocks = new { linearZ = body.AxisLockLinearZ, angularX = body.AxisLockAngularX, angularY = body.AxisLockAngularY }
        }).ToArray(),
        angleConvention = "Godot joint-frame limits in radians; Jolt twist-X / pyramid-swing-YZ; quaternion is geometric child-relative",
        links = _links.Select(link => new
        {
            name = link.Name, parent = link.Parent.Name.ToString(), child = link.Child.Name.ToString(),
            lower = V(link.Lower), upper = V(link.Upper),
            relativeRotation = Q(RelativeRotation(link)),
            parentAnchor = V(link.Parent.ToGlobal(link.ParentAnchor)), childAnchor = V(link.Child.ToGlobal(link.ChildAnchor)),
            anchorError = Finite(AnchorError(link)), excludedAdjacentCollision = link.Joint.ExcludeNodesFromCollision,
            limitsEnabled = new[] { link.Joint.GetFlagX(Generic6DofJoint3D.Flag.EnableAngularLimit),
                link.Joint.GetFlagY(Generic6DofJoint3D.Flag.EnableAngularLimit), link.Joint.GetFlagZ(Generic6DofJoint3D.Flag.EnableAngularLimit) },
            motorsEnabled = new[] { link.Joint.GetFlagX(Generic6DofJoint3D.Flag.EnableMotor),
                link.Joint.GetFlagY(Generic6DofJoint3D.Flag.EnableMotor), link.Joint.GetFlagZ(Generic6DofJoint3D.Flag.EnableMotor) }
        }).ToArray(),
        maxAnchorError = Finite(_links.Max(AnchorError)),
        container = new
        {
            xMin = 0, xMax = WorkArea.Width / ProbeConfig.PhysicsPixelsPerUnit, yMin = 0,
            yMax = (WorkArea.Height - ProbeConfig.GroundInsetPixels) / ProbeConfig.PhysicsPixelsPerUnit,
            zMin = -DepthHalfExtent, zMax = DepthHalfExtent
        }
    };

    private static Quaternion RelativeRotation(RagdollLink link) =>
        ((link.Parent.GlobalBasis * link.ParentFrame).Inverse() * (link.Child.GlobalBasis * link.ChildFrame)).GetRotationQuaternion();
    private float? SeamEnvelopeForLog()
    {
        var envelope = MaximumSeamEnvelope();
        return float.IsFinite(envelope) ? envelope : null;
    }
    private static float AnchorError(RagdollLink link) =>
        link.Parent.ToGlobal(link.ParentAnchor).DistanceTo(link.Child.ToGlobal(link.ChildAnchor));
    // Invalid physics data must still be loggable on the freeze/replay path.
    // Null preserves the fact that a component was invalid; it is never zeroed.
    private static double? Finite(double value) => double.IsFinite(value) ? value : null;
    private static double?[] V(Vector3 vector) => [Finite(vector.X), Finite(vector.Y), Finite(vector.Z)];
    private static double?[] Q(Quaternion value) => [Finite(value.X), Finite(value.Y), Finite(value.Z), Finite(value.W)];
}
