using Godot;
using DesktopPet.Rendering;

namespace DesktopPet.Physics;

// A solver-owned six-box rig for the classic 32-model-pixel A2 mesh. The window
// can follow the result, but moving the window cannot push or teleport any body.
internal sealed class LoopRig : IDisposable
{
    internal const float Depth = 1.15f;
    const float TargetSpeed = 28, ThinMargin = .002f;
    readonly Node3D world = new() { Name = "DesktopLoopPhysics" };
    readonly Dictionary<string,RigidBody3D> parts = new();
    readonly List<(RigidBody3D A,RigidBody3D B,Vector3 a,Vector3 b)> links = new();
    readonly Action<string,object>? trace;
    readonly Rect2 bounds;
    StaticBody3D? entryWall;
    int entrySide;
    readonly FullTorsoGeometry? torsoSurface;
    readonly HashSet<ulong> floorContacts = new();
    readonly bool diagnostics = System.Environment.GetEnvironmentVariable("STEVE_LOOP_TRACE") == "1";
    AnimatableBody3D? handle;
    PinJoint3D? grip;
    Generic6DofJoint3D? wristCoupler;
    RigidBody3D? wrist;
    RigidBody3D? held;
    Vector3 localHit, target, requested;
    Vector3 previousPointer, pointerVelocity;
    float sinceMotion, sampleInterval, gripBrake, lateralSpeed;
    float rest, elapsedSinceRelease, sampleClock;
    bool disposed, steady;
    int freeSample;
    public bool ReadyToRecover => steady;
    public Vector3 Center => parts["Torso"].GlobalPosition;
    public float MaximumSpeed => parts.Values.Max(p=>p.LinearVelocity.Length());
    public float MinY => parts.Min(pair => {
        var p=pair.Value; var size=SteveGeometry.Parts.First(s=>s.Name==pair.Key).Size*.5f;
        if(pair.Key=="Torso" && torsoSurface!=null)return torsoSurface.Bottom(p.GlobalTransform);
        var b=p.GlobalBasis;return p.GlobalPosition.Y-(Mathf.Abs(b.X.Y)*size.X+Mathf.Abs(b.Y.Y)*size.Y+Mathf.Abs(b.Z.Y)*size.Z);
    });
    public LoopRig(Node parent,IReadOnlyDictionary<string,Transform3D> initial,Rect2 bounds,Action<string,object>? trace=null,Vector3 initialVelocity=default,string? bodyProfile=null,int edgeSide=0)
    {
        this.bounds=bounds;this.trace=trace;torsoSurface=FullTorsoGeometry.FromProfile(bodyProfile);
        if(bounds.Size.X<1.6f||bounds.Size.Y<2.02f)throw new ArgumentException("Work area too small for physical Steve.");
        parent.AddChild(world); world.TopLevel=true; world.GlobalTransform=Transform3D.Identity;
        try {
            var surface=new PhysicsMaterial{Friction=.65f,Bounce=.10f};
            float left=bounds.Position.X,right=bounds.End.X;
            entrySide=edgeSide;
            if (entrySide!=0)
            {
                // Some of the peeking pose is behind the screen edge. Starting a
                // wall through those limbs would eject them on the first solve.
                var support=float.NegativeInfinity;
                foreach(var spec in SteveGeometry.Parts)
                    support=Math.Max(support,OuterSupport(spec,initial[spec.Name],entrySide));
                if(entrySide<0)left=Math.Min(left,-support-.025f);
                else right=Math.Max(right,support+.025f);
            }
            var cx=(left+right)*.5f; var cy=bounds.GetCenter().Y;
            var span=right-left+2;
            AddWall("Floor",new(cx,bounds.Position.Y-.5f,0),new(span,1,2*Depth+2),surface);
            AddWall("Ceiling",new(cx,bounds.End.Y+.5f,0),new(span,1,2*Depth+2),surface);
            var leftWall=AddWall("LeftWall",new(left-.5f,cy,0),new(1,bounds.Size.Y+2,2*Depth+2),surface);
            var rightWall=AddWall("RightWall",new(right+.5f,cy,0),new(1,bounds.Size.Y+2,2*Depth+2),surface);
            if(left<bounds.Position.X)entryWall=leftWall;
            else if(right>bounds.End.X)entryWall=rightWall;
            AddWall("BackWall",new(cx,cy,-Depth-.5f),new(span,bounds.Size.Y+2,1),surface);
            AddWall("FrontWall",new(cx,cy,Depth+.5f),new(span,bounds.Size.Y+2,1),surface);
            foreach(var spec in SteveGeometry.Parts){
                var body=new RigidBody3D{
                    Name=spec.Name,Transform=initial[spec.Name],Mass=spec.Name switch{"Torso"=>.4f,"Head"=>.2f,_=>.1f},
                    ContinuousCd=true,ContactMonitor=true,MaxContactsReported=12,
                    LinearDampMode=RigidBody3D.DampMode.Replace,AngularDampMode=RigidBody3D.DampMode.Replace,
                    LinearDamp=.10f,AngularDamp=.70f,PhysicsMaterialOverride=surface,
                    LinearVelocity=initialVelocity.LimitLength(10),CollisionLayer=32,CollisionMask=32|64
                };
                
                if(torsoSurface!=null && spec.Name=="Torso"){
                    // The fitted garment moves with the rigid trunk. Its hull
                    // has the same support points against every desktop plane.
                    body.CenterOfMassMode=RigidBody3D.CenterOfMassModeEnum.Custom;
                    body.CenterOfMass=Vector3.Zero;
                    body.AddChild(new CollisionShape3D{Shape=new ConvexPolygonShape3D{
                        Points=torsoSurface.SupportPoints,Margin=ThinMargin}});
                }else Shape(body,spec.Size);
                world.AddChild(body);parts.Add(spec.Name,body);
                body.BodyEntered+=other=>{
                    if(disposed||other is not StaticBody3D wall) return;
                    if(wall.Name=="Floor")floorContacts.Add(body.GetInstanceId());
                    if(diagnostics)trace?.Invoke("loop-contact",new{part=spec.Name,boundary=wall.Name.ToString(),held=held!=null,elapsedSinceRelease,linear=V(body.LinearVelocity),angular=V(body.AngularVelocity)});
                };
                body.BodyExited+=other=>{if(other.Name=="Floor")floorContacts.Remove(body.GetInstanceId());};
            }
            var torso=parts["Torso"];
            foreach(var spec in SteveGeometry.Parts.Where(s=>s.Name!="Torso")){
                var body=parts[spec.Name];var offset=-spec.CenterOffset;
                if(spec.Name.EndsWith("Arm"))offset.X=spec.Name=="LeftArm"?-spec.Size.X/2:spec.Size.X/2;
                var point=body.GlobalTransform*offset;
                var basis=torso.GlobalBasis.Orthonormalized();
                // The shoulder is at the inner top edge. The two boxes can swing
                // about that edge while actual arm/chest contact prevents clipping.
                bool shoulder=spec.Name.EndsWith("Arm");
                var joint=new Generic6DofJoint3D{ Name=spec.Name+"Link",Transform=new(basis,point),ExcludeNodesFromCollision=!shoulder };
                Vector3 limit=spec.Name switch{"Head"=>new(15,26,13),"LeftLeg" or "RightLeg"=>new(62,18,36),_=>new(105,29,110)};
                Configure(joint.SetFlagX,joint.SetParamX,limit.X);
                Configure(joint.SetFlagY,joint.SetParamY,limit.Y);
                float inward=shoulder?10f:8f;
                var low=spec.Name.StartsWith("Left")? -inward:-limit.Z;
                var high=spec.Name.StartsWith("Right")?inward:limit.Z;
                Configure(joint.SetFlagZ,joint.SetParamZ,high,low);
                world.AddChild(joint);joint.NodeA=joint.GetPathTo(torso);joint.NodeB=joint.GetPathTo(body);
                links.Add((torso,body,torso.ToLocal(point),offset));
            }
        }catch{ Dispose();throw; }
    }
    static void Configure(Action<Generic6DofJoint3D.Flag,bool> flag,Action<Generic6DofJoint3D.Param,float> param,float degrees,float? low=null)
    {
        flag(Generic6DofJoint3D.Flag.EnableLinearLimit,true);param(Generic6DofJoint3D.Param.LinearLowerLimit,0);param(Generic6DofJoint3D.Param.LinearUpperLimit,0);
        // A zero-speed, low-torque brake models passive joint friction.
        flag(Generic6DofJoint3D.Flag.EnableMotor,true);
        param(Generic6DofJoint3D.Param.AngularMotorForceLimit,0.025f);
        flag(Generic6DofJoint3D.Flag.EnableAngularLimit,true);param(Generic6DofJoint3D.Param.AngularLowerLimit,Mathf.DegToRad(low??-degrees));param(Generic6DofJoint3D.Param.AngularUpperLimit,Mathf.DegToRad(degrees));
    }
    StaticBody3D AddWall(string name,Vector3 position,Vector3 size,PhysicsMaterial material)
    {
        var wall=new StaticBody3D{Name=name,Position=position,PhysicsMaterialOverride=material,CollisionLayer=64,CollisionMask=32};
        Shape(wall,size);world.AddChild(wall);return wall;
    }
    float OuterSupport(StevePartGeometry part,Transform3D transform,int side)
    {
        if(part.Name=="Torso" && torsoSurface!=null)
        {
            float farthest=float.NegativeInfinity;
            foreach(var p in torsoSurface.SupportPoints)
                farthest=Math.Max(farthest,side*(transform*p).X);
            return farthest;
        }
        var basis=transform.Basis;
        var extent=new Vector3(Math.Abs(basis.X.X),Math.Abs(basis.Y.X),Math.Abs(basis.Z.X)).Dot(part.Size)*.5f;
        return side*transform.Origin.X+extent;
    }
    void RestoreEntryWall()
    {
        if(entryWall==null)return;
        var support=float.NegativeInfinity;
        foreach(var spec in SteveGeometry.Parts)
            support=Math.Max(support,OuterSupport(spec,parts[spec.Name].GlobalTransform,entrySide));
        var limit=entrySide<0 ? -bounds.Position.X : bounds.End.X;
        var next=Math.Max(limit,support+.025f);
        // Close only behind the last cleared surface, without pushing it.
        if(next+.5f<entrySide*entryWall.Position.X)
            entryWall.Position=new(entrySide*(next+.5f),entryWall.Position.Y,0);
        if(next<=limit)entryWall=null;
    }
    static void Shape(CollisionObject3D body,Vector3 size)=>body.AddChild(new CollisionShape3D{ Shape=new BoxShape3D{Size=size,Margin=ThinMargin} });
    public Dictionary<string,Transform3D> ReadPose()=>parts.ToDictionary(x=>x.Key,x=>x.Value.GlobalTransform);
    public void Grab(string name,Vector3 localHit,Vector3 worldTarget)
    {
        if(!localHit.IsFinite()||!worldTarget.IsFinite())throw new ArgumentException("Nonfinite grab coordinates.");
        if(held!=null)Release();
        var spec=SteveGeometry.Parts.First(s=>s.Name==name);
        var half=spec.Size/2; var delta=localHit.Abs()-half;
        bool onSurface=torsoSurface!=null && name=="Torso" ? torsoSurface.OnSurface(localHit) :
            delta.X<=.002f && delta.Y<=.002f && delta.Z<=.002f && MathF.Abs(MathF.Max(delta.X,MathF.Max(delta.Y,delta.Z)))<=.004f;
        if(!onSurface)throw new ArgumentException("Grab must be on the visible part surface.");
        this.localHit=localHit;held=parts[name];target=held.GlobalTransform*localHit;requested=worldTarget;
        lateralSpeed=gripBrake=0;previousPointer=worldTarget;pointerVelocity=Vector3.Zero;sinceMotion=0;sampleInterval=1f/120;
        // Only the massless invisible pointer is kinematic. The pin anchors the
        // solver to the exact hit and permits unconstrained body rotation.
        handle=new AnimatableBody3D{Name="PointerHandle",Position=target,SyncToPhysics=false,CollisionLayer=0,CollisionMask=0};
        world.AddChild(handle);
        grip=new PinJoint3D{Name="PointerConstraint",Position=target,ExcludeNodesFromCollision=true};
        world.AddChild(grip);grip.NodeA=grip.GetPathTo(handle);grip.NodeB=grip.GetPathTo(held);
        // The passive wrist has no linear coupling to the hit box. Its rotational
        // clutch slips under ordinary loads, so the limb can pivot about the
        // mouse hit while the rest of the body drops under gravity.
        wrist=new RigidBody3D{Name="GripInertia", Transform=held.GlobalTransform, GravityScale=0,
            Mass=.1f, Inertia=Vector3.One*0.87f, CollisionLayer=0, CollisionMask=0,
            AngularDampMode=RigidBody3D.DampMode.Replace, AngularDamp=0.65f};
        Shape(wrist,new Vector3(.05f,.05f,.05f));world.AddChild(wrist);
        wristCoupler=new Generic6DofJoint3D{Name="GripResistance",Transform=held.GlobalTransform};
        ConfigureWristAxis(wristCoupler.SetFlagX,wristCoupler.SetParamX);
        ConfigureWristAxis(wristCoupler.SetFlagY,wristCoupler.SetParamY);
        ConfigureWristAxis(wristCoupler.SetFlagZ,wristCoupler.SetParamZ);
        world.AddChild(wristCoupler);wristCoupler.NodeA=wristCoupler.GetPathTo(wrist);wristCoupler.NodeB=wristCoupler.GetPathTo(held);
        foreach(var body in parts.Values){body.Sleeping=false;body.LinearDamp=.14f;body.AngularDamp=1.5f;}
        rest=elapsedSinceRelease=sampleClock=0;steady=false;
        trace?.Invoke("loop-grabbed",new{part=name,local=V(localHit),hit=V(target),partCenter=V(held.GlobalPosition),centerOfMass=V(Com())});
    }
    static void ConfigureWristAxis(Action<Generic6DofJoint3D.Flag,bool> flag, Action<Generic6DofJoint3D.Param,float> param)
    {
        flag(Generic6DofJoint3D.Flag.EnableLinearLimit,false);
        flag(Generic6DofJoint3D.Flag.EnableAngularLimit,false);
        flag(Generic6DofJoint3D.Flag.EnableMotor,true);
        param(Generic6DofJoint3D.Param.AngularMotorForceLimit,0.015f);
    }
    float LimitTorsoAtWall(float aimX)
    {
        if (held!=parts["Torso"])return aimX;
        var hit=(held.GlobalTransform*localHit).X;
        int side=Math.Sign(aimX-hit);
        if(side==0 || entryWall!=null && side==entrySide)return aimX;
        float wall=side>0?bounds.End.X:-bounds.Position.X;
        // Two arm lengths cover the shoulder and hand relative to a chest hit.
        if(wall-side*aimX>2*SteveGeometry.Parts[2].Size.Y)return aimX;
        // A hand between the chest and the wall must have room to fold.
        // Bound only the inward-to-wall drive; tangential motion remains free.
        float support=float.NegativeInfinity;
        for(int i=1;i<=3;i++){
            var part=SteveGeometry.Parts[i];
            support=Math.Max(support,OuterSupport(part,parts[part.Name].GlobalTransform,side));
        }
        float room=Math.Max(0,wall-support)+ThinMargin;
        return hit+side*Math.Min(Math.Abs(aimX-hit),room);
    }
    public void Tick(double dt,Vector3? pointerTarget)
    {
        if(disposed||dt<=0||dt>.1)return;
        var t=(float)dt;
        RestoreEntryWall();
        if(held!=null&&handle!=null){
            if(pointerTarget is Vector3 point && point.IsFinite())requested=point;
            var goal=new Vector3(Math.Clamp(requested.X,bounds.Position.X,bounds.End.X),
                Math.Clamp(requested.Y,bounds.Position.Y,bounds.End.Y),Math.Clamp(requested.Z,-Depth,Depth));
            // Native input commonly holds one coordinate for several Jolt ticks.
            // A pin whose handle jumps and then stops between mouse samples makes
            // launch speed depend on which one of those ticks receives button-up.
            // Reconstruct a short continuous handle trajectory BEFORE release.
            sinceMotion+=t;
            Vector3 delta=goal-previousPointer;
            if(delta.LengthSquared()>1e-10f){
                float interval=Math.Clamp(sinceMotion,t,.05f);
                var velocity=(delta/interval).LimitLength(TargetSpeed);
                float blend=1-MathF.Exp(-interval/.001f);
                pointerVelocity=pointerVelocity.Lerp(velocity,blend);
                sampleInterval=interval;
                sinceMotion=0;previousPointer=goal;
            }
            
            // Several physics ticks can share a Windows input sample. Bridge
            // packet jitter with its measured slope, then ease back to the real
            // hit. The tail matches position and velocity at the join.
            float age=sinceMotion+t;
            float horizon=MathF.Max(sampleInterval,.025f);
            float phase=age-.74f*sampleInterval;
            if(age>horizon)
            {
                const float fade=.04f;
                float past=age-horizon, edge=horizon-.74f*sampleInterval;
                phase=(edge+(1+edge/fade)*past)*MathF.Exp(-past/fade);
            }
            var aim = goal + pointerVelocity * phase;
            aim.X=LimitTorsoAtWall(aim.X);
            target=target.MoveToward(aim,TargetSpeed*t);
            target=new(Math.Clamp(target.X,bounds.Position.X,bounds.End.X),
                Math.Clamp(target.Y,bounds.Position.Y,bounds.End.Y),Math.Clamp(target.Z,-Depth,Depth));
            handle.GlobalPosition=target;
            StepGripResistance(t);
            sampleClock+=t;
            if(diagnostics&&sampleClock>=1f/30){
                sampleClock=0;
                trace?.Invoke("loop-grip-sample",new{part=held.Name.ToString(),requested=V(requested),target=V(target),
                    anchor=V(held.GlobalTransform*localHit),centerOfMass=V(Com()),seamError=AnchorError(),floorContacts=floorContacts.Count,
                    heldOmega=V(held.AngularVelocity),torsoOmega=V(parts["Torso"].AngularVelocity)});
            }
        }else{
            elapsedSinceRelease+=t; ApplyInternalDrag(5.25f);
            if(diagnostics && freeSample<8)
                trace?.Invoke("loop-free-sample",new{tick=++freeSample,elapsedSinceRelease,centerOfMass=V(Com()),velocity=V(ComVelocity())});
            bool grounded=floorContacts.Count>0;
            var v=MaximumSpeed; var w=parts.Values.Max(p=>p.AngularVelocity.Length());
            // After contact only, dissipate low residual motion; never impose a pose or zero velocity.
            bool settling=grounded&&v<1.0f&&w<4f;
            foreach(var p in parts.Values){var damp=settling?3.5f:.10f;if(p.LinearDamp!=damp){p.LinearDamp=damp;p.AngularDamp=settling?5:4;}}
            rest=grounded&&v<.14f&&w<.65f?rest+t:0;
            if(!steady&&rest>=.35f){
                steady=true;trace?.Invoke("loop-stable",new{elapsedSinceRelease,rest,maxLinear=v,maxAngular=w,floorContacts=floorContacts.Count,minY=MinY});
            }
        }
    }
    // A single cursor packet is not an intentional hard shake. Filter lateral
    // speed over 25 ms and progressively load the clutch only during fast
    // sweeps or rapid spin. Retaining some friction after a reversal removes
    // acquired angular momentum without snapping to an imposed direction.
    void StepGripResistance(float dt)
    {
        float recent = sinceMotion > .04f ? 0f : MathF.Abs(pointerVelocity.X);
        lateralSpeed = Mathf.Lerp(lateralSpeed, recent, 1 - MathF.Exp(-dt / .025f));
        float fast = Mathf.SmoothStep(0, 1, Math.Clamp((lateralSpeed - 5.4f) / 3, 0, 1));
        if (sinceMotion > .04f) fast = 0;
        gripBrake = fast > gripBrake ? fast : Mathf.MoveToward(gripBrake, fast, dt / 4.4f);
        float spin = Mathf.SmoothStep(0, 1, Math.Clamp((held!.AngularVelocity.Length() - 8f) / 4, 0, 1));
        float resistance = MathF.Max(gripBrake, spin);
        float torqueLimit = Mathf.Lerp(.015f, 1200f, resistance);
        wristCoupler!.SetParamX(Generic6DofJoint3D.Param.AngularMotorForceLimit, torqueLimit);
        wristCoupler.SetParamY(Generic6DofJoint3D.Param.AngularMotorForceLimit, torqueLimit);
        wristCoupler.SetParamZ(Generic6DofJoint3D.Param.AngularMotorForceLimit, torqueLimit);
        wrist!.AngularDamp = Mathf.Lerp(.8f, 35f, resistance);
        foreach (var body in parts.Values) body.AngularDamp = Mathf.Lerp(1.5f, 16f, resistance);
        ApplyInternalDrag(Mathf.Lerp(2.5f, 8f, resistance));
    }
    // Damp motion relative to the assembly, not its launch velocity. The six
    // physical masses sum to one; these forces cancel in translation.
    void ApplyInternalDrag(float strength)
    {
        var mean = Vector3.Zero;
        foreach(var body in parts.Values) mean += body.Mass * body.LinearVelocity;
        foreach(var body in parts.Values)
        {
            var force = (mean - body.LinearVelocity) * (body.Mass * strength);
            if(force.LengthSquared() > 1e-10f) body.ApplyCentralForce(force);
        }
    }
    Vector3 ComVelocity()=>parts.Values.Aggregate(Vector3.Zero,(sum,p)=>sum+p.Mass*p.LinearVelocity);
    float AnchorError()=>links.Max(j=>(j.A.GlobalTransform*j.a).DistanceTo(j.B.GlobalTransform*j.b));
    Vector3 Com()=>parts.Values.Aggregate(Vector3.Zero,(s,p)=>s+p.GlobalPosition*p.Mass);
    public void Release()
    {
        if(held==null)return;
        trace?.Invoke("loop-release",new{part=held.Name.ToString(),linear=V(held.LinearVelocity),angular=V(held.AngularVelocity),
            anchor=V(held.GlobalTransform*localHit),centerOfMass=V(Com()),comVelocity=V(ComVelocity()),maxSpeed=MaximumSpeed,seamError=AnchorError(),extraImpulse=false});
        // Remove joint from tree now so it cannot contribute a further impulse.
        if(grip!=null){world.RemoveChild(grip);grip.Free();grip=null;}
        if(handle!=null){world.RemoveChild(handle);handle.Free();handle=null;}
        if(wristCoupler!=null){world.RemoveChild(wristCoupler);wristCoupler.Free();wristCoupler=null;}
        if(wrist!=null){world.RemoveChild(wrist);wrist.Free();wrist=null;}
        held=null;freeSample=0;elapsedSinceRelease=rest=0;steady=false;
        foreach(var p in parts.Values){p.LinearDamp=.10f;p.AngularDamp=4;}
    }
    static float[] V(Vector3 v)=>[v.X,v.Y,v.Z];
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        var parent=world.GetParent();if(parent!=null)parent.RemoveChild(world);
        world.Free();
    }
}
