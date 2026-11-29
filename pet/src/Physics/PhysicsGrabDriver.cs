using Godot;

namespace DesktopPet.Physics;

// A bounded point spring for the single-box fixture. Windows owns the gesture;
// this class owns only its force target. The solver always owns body motion.
internal sealed class PhysicsGrabDriver(PhysicsView view)
{
    private long _lastId;
    private Vector2 _pressScreen;
    private Vector3 _pressHit;
    public long? SessionId { get; private set; }
    public bool Dragging { get; private set; }
    public Vector3 LocalAnchor { get; private set; }
    public Vector3 Target { get; private set; }
    public Vector3 RequestedTarget { get; private set; }
    public Vector3 Force { get; private set; }
    public Vector3 Torque { get; private set; }
    public string? Fault { get; private set; }

    public bool Begin(long id, Vector3 sceneHit, Vector2 screenPress)
    {
        if (SessionId.HasValue || id <= _lastId || view.Paused || view.Invalidated
            || !sceneHit.IsFinite() || !screenPress.IsFinite()) return false;
        var local = view.Body.ToLocal(sceneHit);
        // The host ray tests the same solid BoxMesh as the collision shape.
        if (!view.Mesh.Mesh.GetAabb().Grow(.001f).HasPoint(local)) return false;
        _lastId=id; SessionId=id; Dragging=false; Fault=null; Force=Vector3.Zero; Torque=Vector3.Zero;
        LocalAnchor=local; _pressScreen=screenPress; _pressHit=sceneHit; Target=sceneHit; RequestedTarget=sceneHit;
        return true;
    }

    public void Step(Vector2 screenPointer, double delta)
    {
        if (SessionId is not { } id) return;
        if (view.Paused || view.Invalidated || !screenPointer.IsFinite()
            || !double.IsFinite(delta) || delta<=0 || delta>ProbeConfig.PhysicsGrabMaximumStep)
        {
            Fault="invalid-or-paused-grab-step"; End(id); return;
        }
        var pixels=screenPointer-_pressScreen;
        Dragging |= Math.Abs(pixels.X)>=ProbeConfig.DragThresholdPixels || Math.Abs(pixels.Y)>=ProbeConfig.DragThresholdPixels;
        if (!Dragging) return;
        var desired=_pressHit+new Vector3(pixels.X,-pixels.Y,0)/ProbeConfig.PhysicsPixelsPerUnit;
        desired.X=Math.Clamp(desired.X,0,view.WorkArea.Width/ProbeConfig.PhysicsPixelsPerUnit);
        desired.Y=Math.Clamp(desired.Y,0,(view.WorkArea.Height-ProbeConfig.GroundInsetPixels)/ProbeConfig.PhysicsPixelsPerUnit);
        RequestedTarget=desired;
        var dt=(float)delta;
        var movement=(desired-Target).LimitLength(ProbeConfig.PhysicsGrabTargetSpeed*dt);
        Target+=movement;
        var worldPoint=view.Body.GlobalTransform*LocalAnchor;
        // Godot's offset is relative to the body origin, expressed in world axes.
        // This centered, uniform single box has its mass COM at that origin.
        var offset=worldPoint-view.Body.GlobalPosition;
        var pointVelocity=view.Body.LinearVelocity+view.Body.AngularVelocity.Cross(offset);
        Force=ProbeConfig.PhysicsGrabStiffness*(Target-worldPoint)
            +ProbeConfig.PhysicsGrabDamping*(movement/dt-pointVelocity);
        Force=new Vector3(Force.X,Force.Y,0).LimitLength(ProbeConfig.PhysicsGrabMaximumForce);
        // A point damper cannot dissipate orbiting about a stationary grab point.
        // Oppose free Z spin only while dragging; no orientation target or lock.
        Torque=new Vector3(0,0,Math.Clamp(-ProbeConfig.PhysicsGrabAngularDamping*view.Body.AngularVelocity.Z,
            -ProbeConfig.PhysicsGrabMaximumTorque,ProbeConfig.PhysicsGrabMaximumTorque));
        view.Body.Sleeping=false;
        view.Body.ApplyForce(Force,offset); // Force, not impulse: do not multiply by delta.
        view.Body.ApplyTorque(Torque);
    }

    public bool End(long expectedId)
    {
        if (SessionId!=expectedId) return false;
        SessionId=null; Dragging=false; Force=Vector3.Zero; Torque=Vector3.Zero;
        // No launch multiplier, extra impulse, velocity reset or pose write.
        return true;
    }

    public object Snapshot() => new { sessionId=SessionId, dragging=Dragging, fault=Fault,
        physicalBinding="ProxyBody", poseOwner="physics", inputForce="bounded-point-spring",
        localAnchor=V(LocalAnchor), hitAtPress=V(_pressHit), anchorWorld=V(view.Body.GlobalTransform*LocalAnchor),
        massCenter=V(view.Body.GlobalPosition), requestedTarget=V(RequestedTarget), target=V(Target), force=V(Force), torque=V(Torque),
        anchorErrorUnits=RequestedTarget.DistanceTo(view.Body.GlobalTransform*LocalAnchor),
        velocity=V(view.Body.LinearVelocity), angularVelocity=V(view.Body.AngularVelocity),
        maximumForce=ProbeConfig.PhysicsGrabMaximumForce, targetSpeedLimit=ProbeConfig.PhysicsGrabTargetSpeed,
        grabAngularDamping=ProbeConfig.PhysicsGrabAngularDamping, maximumTorque=ProbeConfig.PhysicsGrabMaximumTorque };
    private static float[] V(Vector3 v)=>[v.X,v.Y,v.Z];
}
