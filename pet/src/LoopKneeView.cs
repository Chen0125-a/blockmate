using DesktopPet.Rendering;
using DesktopPet.Windows;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using Godot;

namespace DesktopPet;

// The same continuous miter and atlas rows as LimbPreview.MiterCorrective,
// reduced to its five distinct section rings. Only recovery needs these meshes.
internal sealed class LoopKneeView : IDisposable
{
    readonly MeshInstance3D[] legs;
    readonly MeshInstance3D[] straight;
    readonly Dictionary<(int,int),ArrayMesh> cache=new();
    readonly int[] last=[-1,-1];
    internal bool Active => last[0]>0 || last[1]>0;
    internal LoopKneeView(IReadOnlyList<MeshInstance3D> parts)
    {
        straight=[parts[4],parts[5]];
        legs=new MeshInstance3D[2];
        for(int i=0;i<2;i++){
            legs[i]=new MeshInstance3D{Name="RecoveryKnee",Visible=false,MaterialOverride=straight[i].MaterialOverride,
                CastShadow=GeometryInstance3D.ShadowCastingSetting.Off};
            straight[i].GetParent().AddChild(legs[i]);
        }
    }
    internal void Show(float left,float right)
    {
        for(int i=0;i<2;i++){
            int angle=Math.Clamp((int)MathF.Round((i==0?left:right)*2),0,240);
            var mesh=legs[i];
            if(angle!=last[i]){
                if(angle>0){
                    if(!cache.TryGetValue((i,angle),out var shape)){
                        shape=Build(SteveGeometry.Parts[i+4],angle*.5f);
                        cache.Add((i,angle),shape);
                    }
                    mesh.Mesh=shape;
                }
                mesh.Visible=angle>0; straight[i].Visible=angle==0;
            }
            last[i]=angle;
            if(angle>0) mesh.GlobalTransform=LoopRecovery.HipFrame(straight[i].GlobalTransform);
        }
    }
    // SetWindowRgn controls both the final desktop picture and hit coverage.
    // Each pair of rings encloses a convex solid. Union the four projections per
    // knee; an enclosing box / whole-leg convex hull would hide the knee notch.
    internal IEnumerable<Point[]> Project(Camera3D camera,Size size,Vector2 viewport)
    {
        if(!Active)yield break;
        foreach(var leg in legs){
            if(!leg.Visible)continue;
            var previous=Ring(leg,0);
            for(int i=1;i<Rings.Length;i++){
                var next=Ring(leg,Rings[i]);
                yield return PolygonHull.Build([..previous,..next]);
                previous=next;
            }
        }
        Point[] Ring(MeshInstance3D leg,int row)
        {
            var points=new Point[4];
            for(int i=0;i<4;i++){
                var v=LoopRecovery.LegVertex(row,Corners[i].X*.125f,Corners[i].Y*.125f,last[Array.IndexOf(legs,leg)]*.5f);
                var screen=camera.UnprojectPosition(leg.GlobalTransform*v);
                points[i]=new Point((int)Math.Round(screen.X*size.Width/viewport.X),(int)Math.Round(screen.Y*size.Height/viewport.Y));
            }
            return points;
        }
    }
    // Bent legs briefly have no rigid solver counterpart. During this support
    // animation only the visible, continuous head/torso/arms accept a new grab.
    // Avoid selecting those through a visible folded leg in front of them.
    internal bool CoversHit(Camera3D camera,Vector2 point,Vector3 worldHit)
    {
        if(!Active)return false;
        var origin=camera.ProjectRayOrigin(point);var ray=camera.ProjectRayNormal(point);
        float stop=(worldHit-origin).Dot(ray);
        foreach(var leg in legs){
            if(!leg.Visible)continue;
            float degrees=last[Array.IndexOf(legs,leg)]*.5f;
            Vector3 Vertex(int c,int r)=>LoopRecovery.LegVertex(r,Corners[c].X*.125f,Corners[c].Y*.125f,degrees);
            var inv=leg.GlobalTransform.AffineInverse();
            var o=inv*origin;var d=inv.Basis*ray;
            for(int row=0;row<4;row++)for(int face=0;face<4;face++){
                var a=Vertex(face,Rings[row]);var b=Vertex((face+1)%4,Rings[row]);
                var c=Vertex((face+1)%4,Rings[row+1]);var e=Vertex(face,Rings[row+1]);
                if(Hit(o,d,a,b,c,stop)||Hit(o,d,a,c,e,stop))return true;
            }
            foreach(int row in new[]{0,12}){
                var a=Vertex(0,row);var b=Vertex(1,row);var c=Vertex(2,row);var e=Vertex(3,row);
                if(Hit(o,d,a,b,c,stop)||Hit(o,d,a,c,e,stop))return true;
            }
        }
        return false;
    }
    static bool Hit(Vector3 o,Vector3 d,Vector3 a,Vector3 b,Vector3 c,float stop)
    {
        var e1=b-a;var e2=c-a;var p=d.Cross(e2);float det=e1.Dot(p);
        if(Math.Abs(det)<1e-8f)return false;
        var s=o-a; float u=s.Dot(p)/det;
        if(u<0 || u>1)return false;
        var q=s.Cross(e1);float v=d.Dot(q)/det;
        if(v<0 || u+v>1)return false;
        float t=e2.Dot(q)/det;return t>=0&&t<stop;
    }
    static readonly int[] Rings=[0,2,6,10,12];
    static readonly Vector2[] Corners=[new(-1,1),new(1,1),new(1,-1),new(-1,-1)];
    static ArrayMesh Build(StevePartGeometry part,float angle)
    {
        var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var idx=new List<int>();
        Vector3 P(int corner,int row)=>LoopRecovery.LegVertex(row,Corners[corner].X*.125f,Corners[corner].Y*.125f,angle);
        void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int u,int y,int rows){
            int i=v.Count;v.AddRange([a,b,c,d]);var normal=(d-a).Cross(b-a).Normalized();n.AddRange([normal,normal,normal,normal]);
            float x0=u/64f,x1=(u+4)/64f,y0=y/64f,y1=(y+rows)/64f;
            uv.AddRange([new(x0,y0),new(x1,y0),new(x1,y1),new(x0,y1)]);
            idx.AddRange([i,i+1,i+2,i,i+2,i+3]);
        }
        int[] strip=[4,8,12,0];
        for(int face=0;face<4;face++){
            int next=(face+1)%4;
            for(int j=0;j<4;j++){
                int a=Rings[j],b=Rings[j+1];
                Face(P(face,a),P(next,a),P(next,b),P(face,b),part.AtlasX+strip[face],part.AtlasY+4+a,b-a);
            }
        }
        Face(P(3,0),P(2,0),P(1,0),P(0,0),part.AtlasX+4,part.AtlasY,4);
        Face(P(0,12),P(1,12),P(2,12),P(3,12),part.AtlasX+8,part.AtlasY,4);
        using var arrays=new Godot.Collections.Array();arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex]=v.ToArray();arrays[(int)Mesh.ArrayType.Normal]=n.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV]=uv.ToArray();arrays[(int)Mesh.ArrayType.Index]=idx.ToArray();
        var mesh=new ArrayMesh();mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);return mesh;
    }
    public void Dispose()
    {
        for(int i=0;i<2;i++){
            if(GodotObject.IsInstanceValid(straight[i]))straight[i].Visible=true;
            if(GodotObject.IsInstanceValid(legs[i])){legs[i].Mesh=null;legs[i].Free();}
        }
        foreach(var mesh in cache.Values)mesh.Dispose();
        cache.Clear();
    }
}
