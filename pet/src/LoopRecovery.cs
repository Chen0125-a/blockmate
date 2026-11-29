using DesktopPet.Rendering;
using Godot;

namespace DesktopPet;

// Only runs after stable solver contact. The planted stages are kinematic:
// sole edges determine the pelvis and a two-link torso/arm chain meets a fixed palm.
internal sealed class LoopRecovery
{
    internal const float HalfLeg = 6 * SteveGeometry.Unit, HalfDepth = 2 * SteveGeometry.Unit;
    const float TorsoLength = 12 * SteveGeometry.Unit, Plant = .33f, Transfer = .56f;
    readonly Transform3D[] initial;
    readonly Vector3[] jointError = new Vector3[6];
    readonly Vector3 foot;
    readonly float floor, left, right, heading, finalHeading, depth;
    readonly bool upright, rollFirst;
    readonly float leftOverhang, rightOverhang;
    readonly FullTorsoGeometry? torso;
    readonly int supportArm;
    public double Duration { get; }
    public string Strategy { get; }
    public int SupportArm => supportArm;
    readonly double tempo;
    readonly double[] reachTimes = new double[17];
    public float Phase(double time)
    {
        if(time<=0)return 0;
        if(time>=Duration)return 1;
        if(time>=reachTimes[^1])return Plant+(float)((time-reachTimes[^1])/tempo);
        int i=1;
        while(reachTimes[i]<time)i++;
        float fraction=(float)((time-reachTimes[i-1])/(reachTimes[i]-reachTimes[i-1]));
        return Plant*(i-1+fraction)/(reachTimes.Length-1);
    }

    public LoopRecovery(Transform3D[] settled, Vector3 standingFootOrigin, float finalYaw, float floorY, float leftX, float rightX,float depthLimit=1.15f,string? bodyProfile=null,int entrySide=0)
    {
        if(settled.Length!=6 || settled.Any(p=>!p.IsFinite()) || !standingFootOrigin.IsFinite() ||
            !float.IsFinite(finalYaw) || !float.IsFinite(floorY) || !(rightX-leftX>=1))
            throw new ArgumentException("Invalid settled recovery pose.");
        initial=(Transform3D[])settled.Clone();torso=FullTorsoGeometry.FromProfile(bodyProfile);
        foot=standingFootOrigin; depth=depthLimit; floor=floorY; left=leftX; right=rightX; finalHeading=finalYaw;
        if(entrySide!=0){
            // A very short edge pull can settle before the trailing limbs enter.
            // Bring that remaining overhang inside during the natural rise.
            var start=Extents(initial,0);
            if(entrySide<0)leftOverhang=Math.Max(0,left-start.left);
            else rightOverhang=Math.Max(0,start.right-right);
        }
        var body=settled[1];
        float hipHeight=(body.Origin-body.Basis.Y*(TorsoLength/2)).Y-floor;
        bool footNearFloor=settled.Skip(4).Any(leg=>{
            var h=SteveGeometry.Parts[4].Size*.5f;
            float extent=leg.Basis.X.Abs().Y*h.X+leg.Basis.Y.Abs().Y*h.Y+leg.Basis.Z.Abs().Y*h.Z;
            return leg.Origin.Y-extent<=floor+.075f;
        });
        upright=body.Basis.Y.Y>.83f && hipHeight>.56f && footNearFloor;
        bool faceDown=body.Basis.Z.Y<-.45f;
        bool side=Math.Abs(body.Basis.X.Y)>.55f;
        Strategy=upright?"steady-feet":faceDown?"press-up":side?"side-brace":"roll-to-brace";
        rollFirst=!upright&&!faceDown&&!side;
        supportArm=settled[2].Origin.Y<=settled[3].Origin.Y?2:3;
        // Keep the supporting side visible and turn inward within reach of a wall.
        float dir=body.Basis.Z.X;
        if(Math.Abs(dir)<.25f) dir=body.Basis.Y.X;
        if(Math.Abs(dir)<.2f) dir=supportArm==2?-1:1;
        if(foot.X-left<1.5f) dir=1;
        if(right-foot.X<1.5f) dir=-1;
        heading=finalYaw+Math.Sign(dir)*Mathf.DegToRad(52);
        for(int i=0;i<6;i++)
        {
            var s=SteveGeometry.Parts[i];
            var anchor=s.Pivot;
            jointError[i]=settled[i]*(anchor-s.RestCenter)-body*(anchor-SteveGeometry.Parts[1].RestCenter);
        }
        tempo=upright?.64:1.65+(rollFirst?.34:0)+.63*Math.Max(0,-body.Basis.Y.Y);
        // A twisted landing can require a long reach by one arm. Budget extra
        // time only for the part of the roll that needs it; keep the push brisk.
        var previous=initial;
        double baseStep=tempo*Plant/(reachTimes.Length-1);
        for(int j=1;j<reachTimes.Length;j++){
            var next=PoseAt(Plant*j/(reachTimes.Length-1),out _);
            double step=baseStep;
            for(int i=0;i<next.Length;i++){
                var from=previous[i];var to=next[i];
                float radius=SteveGeometry.Parts[i].Size.Length()*.5f;
                float radians=from.Basis.GetRotationQuaternion().AngleTo(to.Basis.GetRotationQuaternion());
                step=Math.Max(step,(from.Origin.DistanceTo(to.Origin)+radius*radians)/8.1);
            }
            reachTimes[j]=reachTimes[j-1]+step;
            previous=next;
        }
        Duration=reachTimes[^1]+tempo*(1-Plant);
    }
    static Basis X(float degrees)=>new(Vector3.Right,Mathf.DegToRad(degrees));
    static Basis Y(float radians)=>new(Vector3.Up,radians);
    static Basis Mix(Basis a,Basis b,float k)=>new(a.Orthonormalized().GetRotationQuaternion().Slerp(
        b.Orthonormalized().GetRotationQuaternion(),k).Normalized());
    static float Ease(float t){t=Math.Clamp(t,0,1);return t*t*t*(t*(t*6-15)+10);}
    static float Between(float t,float a,float b)=>Ease((t-a)/(b-a));
    static float Smooth(float t)=>t*t*(3-2*t);
    static Transform3D Linked(int i,Transform3D body,Basis b,Vector3 error=default)
    {
        var s=SteveGeometry.Parts[i];
        return new(b,body*(s.Pivot-SteveGeometry.Parts[1].RestCenter)+b*s.CenterOffset+error);
    }
    // The live view uses the same two six-pixel axes and angle-bisector seam as
    // the project's MiterCorrective knee. The straight six-box transform stays
    // available to the native solver at takeover, separate from visual geometry.
    internal static Vector3 LegVertex(float row,float x,float z,float angle)
    {
        float depth=row*SteveGeometry.Unit;
        float band=Math.Max(0,1-Math.Abs(row-6)/4);
        var local=new Vector3(x,-depth-(row<=6?1:-1)*z*Mathf.Tan(Mathf.DegToRad(angle)*.5f)*band,z);
        return row<=6 ? local : Vector3.Down*HalfLeg+X(angle)*(local-Vector3.Down*HalfLeg);
    }
    internal static Transform3D HipFrame(Transform3D leg)=>new(leg.Basis,leg.Origin-leg.Basis*SteveGeometry.Parts[4].CenterOffset);
    internal static Vector3 Palm(Transform3D arm)=>arm*new Vector3(0,-TorsoLength/2,-HalfDepth);
    static readonly float[] Rings=[0,2,6,10,12];

    internal (float bottom,float left,float right,float back,float front) Extents(Transform3D[] pose,float bend)
    {
        float low=float.PositiveInfinity,l=float.PositiveInfinity,r=float.NegativeInfinity,back=float.PositiveInfinity,front=float.NegativeInfinity;
        void Add(Vector3 p){low=Math.Min(low,p.Y);l=Math.Min(l,p.X);r=Math.Max(r,p.X);back=Math.Min(back,p.Z);front=Math.Max(front,p.Z);}
        for(int i=0;i<6;i++)
        {
            if(i>=4 && bend>0){
                var hip=HipFrame(pose[i]);
                foreach(float row in Rings)for(int a=-1;a<=1;a+=2)for(int b=-1;b<=1;b+=2)
                    Add(hip*LegVertex(row,a*HalfDepth,b*HalfDepth,bend));
            } else if(i==1 && torso!=null){
                foreach(var p in torso.SupportPoints)Add(pose[i]*p);
            } else {
                var s=SteveGeometry.Parts[i].Size*.5f;
                var b=pose[i].Basis;
                var e=b.X.Abs()*s.X+b.Y.Abs()*s.Y+b.Z.Abs()*s.Z;
                Add(pose[i].Origin-e);Add(pose[i].Origin+e);
            }
        }
        return(low,l,r,back,front);
    }
    // Planar circle intersection. In local Y/Z the upper solution puts the
    // shoulder above the hip and palm. Including the 2 px palm edge in the
    // link length makes that edge touch the surface without cutting into it.
    static (float torso,float arm) Brace(Vector3 hip,float palmZ)
    {
        float dy=-hip.Y,dz=palmZ-hip.Z,dist=Mathf.Sqrt(dy*dy+dz*dz);
        float along=(dist*dist-HalfDepth*HalfDepth)/(2*dist);
        float arc=Mathf.Sqrt(Math.Max(0,TorsoLength*TorsoLength-along*along));
        float sy=hip.Y+(dy*along+dz*arc)/dist, sz=hip.Z+(dz*along-dy*arc)/dist;
        float torso=Mathf.RadToDeg(Mathf.Atan2(sz-hip.Z,sy-hip.Y));
        float arm=Mathf.RadToDeg(Mathf.Wrap(Mathf.Atan2(palmZ-sz,-sy)-Mathf.Atan2(-HalfDepth,-TorsoLength),-Mathf.Pi,Mathf.Pi));
        return(torso,arm);
    }
    Transform3D[] Grounded(float t,out float bend)
    {
        var pose=new Transform3D[6];
        // The pelvis is already loading the feet when the palm finishes landing.
        // Hip and shin extend on overlapping arcs, without stopping at hand-off.
        float extend=Between(t,.21f,.88f), shinExtend=Between(t,.25f,.92f);
        float unload=Between(t,Transfer,.80f), chestRise=Between(t,Transfer,.91f);
        float thigh=upright?0:Mathf.Lerp(-43,0,extend);
        float shin=upright?0:Mathf.Lerp(73,0,shinExtend);
        bend=shin-thigh;
        var lower=X(shin); var upper=X(thigh);
        // Push through the forward sole edge, then rock the whole sole flat.
        var hip=-(upper*Vector3.Down*HalfLeg+lower*(Vector3.Down*HalfLeg+Vector3.Back*HalfDepth));
        hip.Z+=HalfDepth;
        float palmZ=1.11f;
        // Turn the chest toward the support arm. The tangent to its fixed
        // lateral shoulder offset keeps the palm planted while the hip travels.
        float sx=SteveGeometry.Parts[supportArm].Pivot.X;
        var toHand=new Vector2(sx+(sx>0?.23f:-.23f),palmZ-hip.Z);
        float twist=Mathf.Atan2(toHand.X,toHand.Y)-Mathf.Asin(sx/toHand.Length());
        float reach=toHand.Dot(new Vector2(Mathf.Sin(twist),Mathf.Cos(twist)));
        var angles=Brace(new Vector3(0,hip.Y,0),reach);
        float arm=Mathf.Lerp(angles.arm,0,unload);
        float bodyPitch=Mathf.Lerp(angles.torso,0,chestRise);
        float yaw=Mathf.Lerp(heading,finalHeading,Between(t,.68f,1));
        if(upright){yaw=finalHeading;bodyPitch=0;arm=0;}
        var facing=Y(yaw);
        var chestFrame=facing*Y(upright?0:twist*(1-chestRise));
        var torso=chestFrame*X(bodyPitch);
        pose[1]=new(torso,foot+facing*hip+torso*Vector3.Up*(TorsoLength/2));
        pose[0]=Linked(0,pose[1],chestFrame*X(bodyPitch*.47f));
        bool twoHands=Strategy=="press-up";
        for(int i=2;i<4;i++){
            float pitch=i==supportArm?arm:
                twoHands?Mathf.Lerp(angles.arm,-7,Between(t,.56f,.74f))*(1-Between(t,.70f,.94f)):
                Mathf.Lerp(-49,0,Between(t,.44f,.87f));
            if(!upright) pitch+=9*(Between(t,.68f,.80f)-Between(t,.80f,.97f))*(i==supportArm?1:-.65f);
            pose[i]=Linked(i,pose[1],chestFrame*X(pitch));
        }
        for(int i=4;i<6;i++){
            // The unweighted foot draws back, then gathers as the body comes over the soles.
            bool free=i!=supportArm+2;
            float draw=free&&!upright?12*(1-Between(t,.49f,.74f)):0;
            pose[i]=Linked(i,pose[1],facing*X(thigh+draw));
        }
        // Reserve room for the reaching arm inside the shallow solver arena.
        // A stationary depth offset during support keeps the planted palm fixed.
        float reserve=upright?0:.35f*(1-Between(t,Transfer,.89f));
        for(int i=0;i<pose.Length;i++)pose[i].Origin.Z-=reserve;
        return pose;
    }
    public Transform3D[] Sample(double seconds)=>Sample(seconds,out _);
    public Transform3D[] Sample(double seconds,out float bend)
    {
        if(!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
        return PoseAt(Phase(seconds),out bend);
    }
    Transform3D[] PoseAt(float t,out float bend)
    {
        bend=0;
        if(t==0)return (Transform3D[])initial.Clone();
        float reachEnd=upright?1:Plant;
        var pose=Grounded(upright?1:t,out bend);
        if(t<reachEnd){
            float f=t/reachEnd,k=Smooth(f);
            var startBody=initial[1];
            var body=pose[1];var basis=Mix(startBody.Basis,body.Basis,k);
            if(rollFirst){
                // The settled and braced orientations already define the shortest roll.
                // Lead with the low shoulder instead of stopping at an intermediate pose.
                float tuck=Mathf.Sin(Mathf.Pi*f);
                basis*=new Basis(Vector3.Back,Mathf.DegToRad(supportArm==2?-24:24)*tuck*tuck);
            }
            pose[1]=new(basis,startBody.Origin.Lerp(body.Origin,k));
            for(int i=0;i<6;i++)if(i!=1){
                var localStart=startBody.Basis.Inverse()*initial[i].Basis;
                var localEnd=body.Basis.Inverse()*pose[i].Basis;
                float lead=upright?0:i==supportArm?.19f:i==0?.13f:i>=4?-.08f:.04f;
                float localPhase=Math.Clamp(f+lead*4*f*(1-f),0,1);
                var local=Mix(localStart,localEnd,Smooth(localPhase));
                pose[i]=Linked(i,pose[1],basis*local,jointError[i]*(1-k));
            }
            bend*=k;
        }
        // The initial roll may be supported by any part of the settled body.
        // From planting onward the explicit palm/sole equations already ground
        // the pose. Only the work-area walls may translate it laterally.
        var bounds=Extents(pose,bend);
        float remainder=1-Between(t,0,reachEnd);
        var correction=new Vector3(Math.Max(0,left-leftOverhang*remainder-bounds.left)
            -Math.Max(0,bounds.right-right-rightOverhang*remainder),
            t<=reachEnd ? floor-bounds.bottom : 0,
            Math.Max(0,-depth-bounds.back)-Math.Max(0,bounds.front-depth))*Between(t,0,.035f);
        for(int i=0;i<pose.Length;i++)pose[i].Origin+=correction;
        return pose;
    }
}


