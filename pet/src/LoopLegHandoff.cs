using Godot;
using DesktopPet.Rendering;

namespace DesktopPet;

// When a bent recovery leg returns to its single straight collider, both
// descriptions share the same hip. Only the initial collider axis is chosen;
// every later body transform comes from Jolt.
internal sealed class LoopLegHandoff
{
    const int Steps=24;
    readonly Quaternion[,] offsets=new Quaternion[2,Steps+1];
    readonly float startBend, leftStart, rightStart;
    public float LeftBend => leftStart*(Bend/startBend);
    public float RightBend => rightStart*(Bend/startBend);
    readonly float duration;
    float elapsed;
    public float Bend { get; private set; }
    public bool Finished => elapsed>=duration;

    public LoopLegHandoff(IDictionary<string,Transform3D> initial,float bend) : this(initial,bend,bend) { }

    public LoopLegHandoff(IDictionary<string,Transform3D> initial,float leftAngle,float rightAngle)
    {
        leftStart=leftAngle;rightStart=rightAngle;
        startBend=Bend=Math.Max(leftAngle,rightAngle); duration=Math.Clamp(startBend/390f,.09f,.28f);
        float left=Bottom(LoopRecovery.HipFrame(initial["LeftLeg"]),leftAngle);
        float right=Bottom(LoopRecovery.HipFrame(initial["RightLeg"]),rightAngle);
        int support=left<=right?0:1;
        for(int i=0;i<2;i++){
            float bend=i==0?leftAngle:rightAngle;
            if(bend<=.24f){
                for(int k=0;k<=Steps;k++) offsets[i,k]=Quaternion.Identity;
                continue;
            }
            string part=SteveGeometry.Parts[i+4].Name;
            var old=initial[part];
            var hip=LoopRecovery.HipFrame(old);
            // Unfold from the displayed side of the supporting sole. Selecting
            // an independently "nearest" straight axis can take the other IK
            // branch and make the foot swing through the pelvis at takeover.
            var frame=hip;
            float planted=Bottom(hip,bend);
            var path=new Basis[Steps+1];path[0]=hip.Basis;
            for(int k=1;k<=Steps;k++){
                float t=k/(float)Steps;
                float wanted=Mathf.Lerp(planted,Math.Max(0,planted),t);
                bool nearGround=planted<.06f;
                float angle=bend*(1-t);
                var safe=FitSole(frame,angle,nearGround?Math.Min(.002f,wanted):0,false);
                if(i==support && nearGround && bend>3){
                    var touching=FitSole(new(safe,hip.Origin),angle,wanted,true);
                    var q=safe.GetRotationQuaternion();var dq=touching.GetRotationQuaternion();
                    float distance=q.AngleTo(dq);
                    if(distance<Mathf.DegToRad(20))
                        safe=new Basis(q.Slerp(dq,Math.Min(1,Mathf.DegToRad(4)/Math.Max(distance,1e-7f))));
                }
                frame.Basis=safe;
                path[k]=frame.Basis;
            }
            initial[part]=FromHip(hip.Origin,frame.Basis);
            for(int k=0;k<=Steps;k++)offsets[i,k]=(frame.Basis.Inverse()*path[k]).GetRotationQuaternion();
        }
    }
    internal void Advance(double seconds)
    {
        elapsed=Math.Min(duration,elapsed+(float)seconds);
        float u=elapsed/duration;
        Bend=startBend*(1-u*u*(3-2*u));
    }
    internal void ApplyToView(Transform3D[] parts)
    {
        if(Finished)return;
        float frame=(1-Bend/startBend)*Steps;
        int index=Math.Clamp((int)frame,0,Steps-1);
        for(int i=0;i<2;i++){
            var hip=LoopRecovery.HipFrame(parts[i+4]);
            var offset=offsets[i,index].Slerp(offsets[i,index+1],frame-index);
            var display=new Transform3D(hip.Basis*new Basis(offset),hip.Origin);
            parts[i+4]=FromHip(hip.Origin,display.Basis);
        }
    }
    static Transform3D FromHip(Vector3 hip,Basis axis) =>
        new(axis,hip+axis*SteveGeometry.Parts[4].CenterOffset);

    internal static float Bottom(Transform3D hip,float bend)
    {
        Span<Vector2> profile=stackalloc Vector2[10];Profile(bend,profile);
        return Height(hip,profile);
    }
    static void Profile(float bend,Span<Vector2> profile)
    {
        ReadOnlySpan<int> rings=[0,2,6,10,12];int j=0;
        foreach(int row in rings)for(int side=-1;side<=1;side+=2){
            var v=LoopRecovery.LegVertex(row,0,side*LoopRecovery.HalfDepth,bend);
            profile[j++]=new(v.Y,v.Z);
        }
    }
    static float Height(Transform3D hip,ReadOnlySpan<Vector2> profile)
    {
        float low=float.PositiveInfinity;
        var vertical=new Vector2(hip.Basis.Y.Y,hip.Basis.Z.Y);
        foreach(var v in profile)low=Math.Min(low,vertical.Dot(v));
        return hip.Origin.Y-Math.Abs(hip.Basis.X.Y)*LoopRecovery.HalfDepth+low;
    }
    static Basis FitSole(Transform3D hip,float bend,float height,bool placeOnSurface)
    {
        Span<Vector2> profile=stackalloc Vector2[10];Profile(bend,profile);
        float error=Height(hip,profile)-height;
        if(Math.Abs(error)<.0001f || (!placeOnSurface && error>0))return hip.Basis;
        // Bracket the nearest feasible pitch on either side, then converge to
        // the ground crossing. Search in the leg's own flexion plane.
        var axis=hip.Basis;
        const int increment=3;
        for(int degrees=increment;degrees<=120;degrees+=increment){
            for(int sign=-1;sign<=1;sign+=2){
                hip.Basis=axis*Pitch(sign*degrees);
                if((Height(hip,profile)-height)*error>0)continue;
                float lo=degrees-increment,hi=degrees;
                for(int j=0;j<12;j++){
                    float mid=(lo+hi)*.5f;
                    hip.Basis=axis*Pitch(sign*mid);
                    if((Height(hip,profile)-height)*error>0)lo=mid;else hi=mid;
                }
                return axis*Pitch(sign*hi);
            }
        }
        // At an unreached surface retain the current silhouette.
        return axis;
    }
    static Basis Pitch(float degrees)=>new(Vector3.Right,Mathf.DegToRad(degrees));
}
