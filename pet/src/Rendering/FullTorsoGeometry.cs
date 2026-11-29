using Godot;
using Blockmate.Shared;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace DesktopPet.Rendering;

// Local coordinates are relative to the torso centre. The very same triangles
// define the coloured surface, the ray hit and the desktop input outline.
internal sealed class FullTorsoGeometry
{
    public const string MeshName = "BlockmateTorsoFull2";
    const float Unit = SteveGeometry.Unit;
    readonly record struct Triangle(int A,int B,int C,Vector2 UvA,Vector2 UvB,Vector2 UvC,Vector3 Normal);
    readonly record struct Edge(int A,int B,int Face,int Neighbor);
    readonly Triangle[] triangles;
    readonly Edge[] edges;
    readonly Vector3[] points;
    // Contact with a plane depends only on extremal points. Side-face
    // subdivisions lie between the front and rear at the same height.
    public readonly Vector3[] SupportPoints;

    public static readonly FullTorsoGeometry Full=new(ClothingProfile.Full), Soft=new(ClothingProfile.Soft);
    public static FullTorsoGeometry? FromProfile(string? profile)=>profile switch {
        ClothingProfile.Full=>Full, ClothingProfile.Soft=>Soft, _=>null
    };
    public static FullTorsoGeometry? FromMesh(Mesh mesh)=>mesh.ResourceName switch {
        MeshName=>Full, "BlockmateTorsoSoft15"=>Soft, _=>null
    };
    readonly string name;
    FullTorsoGeometry(string profile)
    {
        name=profile==ClothingProfile.Soft?"BlockmateTorsoSoft15":MeshName;
        var verts=new List<Vector3>();
        var index=new Dictionary<Vector3I,int>();
        var faces=new List<Triangle>();
        var adjacency=new Dictionary<(int,int),Edge>();
        int Vertex(Vector3I p)
        {
            if(index.TryGetValue(p,out int i))return i;
            i=verts.Count;index.Add(p,i);
            verts.Add(new Vector3(p.X,p.Y,p.Z+(float)ClothingProfile.Depth(profile,p.X+4,6-p.Y,p.Z))*Unit);
            return i;
        }
        void AddEdge(int a,int b,int t)
        {
            var key=(Math.Min(a,b),Math.Max(a,b));
            if(adjacency.TryGetValue(key,out var prev))adjacency[key]=prev with { Neighbor=t };
            else adjacency[key]=new(a,b,t,-1);
        }
        void Tri(int a,int b,int c,Vector2 ua,Vector2 ub,Vector2 uc)
        {
            int i=faces.Count;
            faces.Add(new(a,b,c,ua,ub,uc,(verts[c]-verts[a]).Cross(verts[b]-verts[a]).Normalized()));
            AddEdge(a,b,i);AddEdge(b,c,i);AddEdge(c,a,i);
        }
        void Face(Vector3I start,Vector3I across,Vector3I down,int w,int h,int u,int v)
        {
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                var p=start+across*x+down*y;
                int a=Vertex(p), b=Vertex(p+across), c=Vertex(p+across+down), d=Vertex(p+down);
                var ua=new Vector2(u+x,v+y)/64f;var ub=ua+Vector2.Right/64f;
                var uc=ub+Vector2.Down/64f;var ud=ua+Vector2.Down/64f;
                Tri(a,b,c,ua,ub,uc);Tri(a,c,d,ua,uc,ud);
            }
        }
        Face(new(-4,6,2),Vector3I.Right,Vector3I.Down,8,12,20,20);
        Face(new(4,6,-2),Vector3I.Left,Vector3I.Down,8,12,32,20);
        Face(new(-4,6,-2),Vector3I.Back,Vector3I.Down,4,12,16,20);
        Face(new(4,6,2),Vector3I.Forward,Vector3I.Down,4,12,28,20);
        Face(new(-4,6,-2),Vector3I.Right,Vector3I.Back,8,4,20,16);
        Face(new(-4,-6,2),Vector3I.Right,Vector3I.Forward,8,4,28,16);
        points=verts.ToArray();triangles=faces.ToArray();edges=adjacency.Values.ToArray();
        if(edges.Any(e=>e.Neighbor<0))throw new InvalidOperationException("Open torso mesh");
        SupportPoints=index.Where(kv=>kv.Key.Z==2 || kv.Key.Z==-2 && Math.Abs(kv.Key.X)==4 && Math.Abs(kv.Key.Y)==6)
            .Select(kv=>points[kv.Value]).ToArray();
    }

    public ArrayMesh Build()
    {
        var vertices=new List<Vector3>();var normals=new List<Vector3>();var uvs=new List<Vector2>();
        foreach(var t in triangles){
            vertices.AddRange([points[t.A],points[t.B],points[t.C]]);
            normals.AddRange([t.Normal,t.Normal,t.Normal]);uvs.AddRange([t.UvA,t.UvB,t.UvC]);
        }
        using var arrays=new Godot.Collections.Array();arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex]=vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal]=normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV]=uvs.ToArray();
        var mesh=new ArrayMesh {ResourceName=name};
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);
        return mesh;
    }

    public float Bottom(Transform3D transform)
    {
        float y=float.PositiveInfinity;
        foreach(var p in SupportPoints)y=Math.Min(y,(transform*p).Y);
        return y;
    }

    public bool Intersect(Vector3 o,Vector3 d,out float distance,out Vector3 normal)
    {
        distance=float.PositiveInfinity;normal=Vector3.Zero;
        foreach(var t in triangles){
            float face=t.Normal.Dot(d);
            if(face>=-1e-7f)continue;
            var a=points[t.A];var ab=points[t.B]-a;var ac=points[t.C]-a;
            var p=d.Cross(ac);float det=ab.Dot(p);
            var relative=o-a;float u=relative.Dot(p)/det;
            if(u<-.00002f || u>1.00002f)continue;
            var q=relative.Cross(ab);float v=d.Dot(q)/det;
            if(v<-.00002f || u+v>1.00002f)continue;
            float hit=ac.Dot(q)/det;
            if(hit<0 || hit>=distance)continue;
            distance=hit;normal=t.Normal;
        }
        return float.IsFinite(distance);
    }

    public bool OnSurface(Vector3 p)
    {
        // The production picker returns barycentric positions on these faces.
        // Allow only round-off at the triangle boundaries when creating a grip.
        const float tolerance=.0001f;
        foreach(var t in triangles){
            var a=points[t.A];var b=points[t.B];var c=points[t.C];
            if(Math.Abs((p-a).Dot(t.Normal))>tolerance)continue;
            if((b-a).Cross(p-a).Dot(t.Normal)<=tolerance*(b-a).Length() &&
               (c-b).Cross(p-b).Dot(t.Normal)<=tolerance*(c-b).Length() &&
               (a-c).Cross(p-c).Dot(t.Normal)<=tolerance*(a-c).Length())return true;
        }
        return false;
    }

    public Point[] Project(Camera3D camera,Transform3D transform,Size client,Vector2 viewport)
    {
        // Orthographic projection is affine. Four engine calls suffice even
        // when a new pose changes every screen-space contour vertex.
        var scale=new Vector2(client.Width/viewport.X,client.Height/viewport.Y);
        var a=camera.UnprojectPosition(transform.Origin)*scale;
        var x=camera.UnprojectPosition(transform*Vector3.Right)*scale-a;
        var y=camera.UnprojectPosition(transform*Vector3.Up)*scale-a;
        var z=camera.UnprojectPosition(transform*Vector3.Back)*scale-a;
        var eye=transform.Basis.Inverse()*camera.GlobalBasis.Z;
        Span<bool> visible=stackalloc bool[triangles.Length];
        for(int i=0;i<triangles.Length;i++)visible[i]=triangles[i].Normal.Dot(eye)>0;
        Point Pixel(int index){
            var p=points[index];var s=a+x*p.X+y*p.Y+z*p.Z;
            return new((int)Math.Round(s.X),(int)Math.Round(s.Y));
        }
        // Internal edges cancel. The remaining directed edges form one or
        // more loops. Joining them to one common point with retraced segments
        // lets Windows fill overlapping projected surfaces by nonzero winding.
        var path=new List<Point>(160);Point origin=new((int)Math.Round(a.X),(int)Math.Round(a.Y));
        foreach(var edge in edges){
            if(visible[edge.Face]==visible[edge.Neighbor])continue;
            path.Add(origin);
            path.Add(Pixel(visible[edge.Face]?edge.A:edge.B));
            path.Add(Pixel(visible[edge.Face]?edge.B:edge.A));
        }
        return path.ToArray();
    }
}
