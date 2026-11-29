using Godot;
using Rect = System.Drawing.Rectangle;

namespace DesktopPet.Physics;

// Single-body diagnostic; the shared host tracks the solver without writing poses.
internal sealed class PhysicsView : PhysicsDesktopView
{
    public RigidBody3D Body { get; }
    public MeshInstance3D Mesh { get; }

    public PhysicsView(Node parent, Rect workArea, World3D? sharedWorld = null)
        : base(parent, workArea, "PhysicsScene", sharedWorld: sharedWorld)
    {
        try
        {
            var width=workArea.Width/ProbeConfig.PhysicsPixelsPerUnit;
            var height=(workArea.Height-ProbeConfig.GroundInsetPixels)/ProbeConfig.PhysicsPixelsPerUnit;
            var size=new Vector3(ProbeConfig.PhysicsBodyWidth,ProbeConfig.PhysicsBodyHeight,ProbeConfig.PhysicsBodyDepth);
            var radius=size.Length()/2;
            Body = new RigidBody3D { Name="ProxyBody", Freeze=true, FreezeMode=RigidBody3D.FreezeModeEnum.Static,
                Position=new Vector3(Math.Clamp(width*.8f,radius,width-radius),Math.Clamp(6,radius,height-radius),0), RotationDegrees=new(0,0,-12),
                // World-axis DOFs: dynamic falls roll left/right on screen. Locking
                // only center depth still lets the long axis tip into the screen.
                Mass=1, AxisLockLinearZ=true, AxisLockAngularX=true, AxisLockAngularY=true, GravityScale=1, ContinuousCd=true,
                LinearDamp=ProbeConfig.PhysicsLinearDamp, LinearDampMode=RigidBody3D.DampMode.Replace,
                AngularDamp=ProbeConfig.PhysicsAngularDamp, AngularDampMode=RigidBody3D.DampMode.Replace,
                ContactMonitor=true, MaxContactsReported=8,
                PhysicsMaterialOverride=new PhysicsMaterial { Friction=ProbeConfig.PhysicsFriction, Bounce=ProbeConfig.PhysicsBounce } };
            Mesh = new MeshInstance3D { Name="ProxyMesh", Mesh=new BoxMesh { Size=size },
                MaterialOverride=new StandardMaterial3D { AlbedoColor=new Color("df8750"), Roughness=1 } };
            Body.AddChild(Mesh);
            AttachBoxCollision(Body,size);
            Root.AddChild(Body);
            BodyNodes.Add(Body); MeshNodes.Add(Mesh);
        }
        catch { Dispose(); throw; }
    }

    public override object Snapshot() => new { backend=BackendName, configuredBackend=ProjectSettings.GetSetting("physics/3d/physics_engine").AsString(),
        space=PhysicsWorld.Space.ToString(), ticks=Engine.PhysicsTicksPerSecond,
        maxPhysicsStepsPerFrame=Engine.MaxPhysicsStepsPerFrame, poseOwner="physics", rotationDomain="screen-plane-Z",
        paused=Paused, invalidated=Invalidated, position=V(Body.GlobalPosition), rotation=V(Body.GlobalRotation),
        velocity=V(Body.LinearVelocity), angularVelocity=V(Body.AngularVelocity), sleeping=Body.Sleeping,
        contacts=Body.GetContactCount(), workArea=WorkArea, pixelsPerUnit=ProbeConfig.PhysicsPixelsPerUnit,
        bodySize=new[]{ProbeConfig.PhysicsBodyWidth,ProbeConfig.PhysicsBodyHeight,ProbeConfig.PhysicsBodyDepth},
        depthHalfExtent=ProbeConfig.PhysicsDepthHalfExtent, mass=Body.Mass, linearDamp=Body.LinearDamp,
        angularDamp=Body.AngularDamp, gravity=ProjectSettings.GetSetting("physics/3d/default_gravity").AsDouble(),
        friction=ProbeConfig.PhysicsFriction, bounce=ProbeConfig.PhysicsBounce, continuousCd=Body.ContinuousCd,
        container=new { xMin=0, xMax=WorkArea.Width/ProbeConfig.PhysicsPixelsPerUnit, yMin=0,
            yMax=(WorkArea.Height-ProbeConfig.GroundInsetPixels)/ProbeConfig.PhysicsPixelsPerUnit,
            zMin=-ProbeConfig.PhysicsDepthHalfExtent, zMax=ProbeConfig.PhysicsDepthHalfExtent },
        joltCcdThreshold=ProjectSettings.GetSetting("physics/jolt_physics_3d/simulation/continuous_cd_movement_threshold",-1).AsDouble(),
        joltCcdPenetration=ProjectSettings.GetSetting("physics/jolt_physics_3d/simulation/continuous_cd_max_penetration",-1).AsDouble(),
        joltContactSlop=ProjectSettings.GetSetting("physics/jolt_physics_3d/simulation/penetration_slop",-1).AsDouble(),
        joltPositionSteps=ProjectSettings.GetSetting("physics/jolt_physics_3d/simulation/position_steps",-1).AsInt32(),
        joltSpeculativeDistance=ProjectSettings.GetSetting("physics/jolt_physics_3d/simulation/speculative_contact_distance",-1).AsDouble() };

    private static float[] V(Vector3 p)=>[p.X,p.Y,p.Z];
}
