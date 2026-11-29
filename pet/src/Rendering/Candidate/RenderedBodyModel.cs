using Godot;
using DesktopPet.Animation;
using DesktopPet.Rendering;

namespace DesktopPet.JointPreview;

internal sealed class RenderedBodyModel : IDisposable
{
    public Node3D Root { get; } = new();
    private readonly List<(BodyPiece Source, MeshInstance3D Node, ArrayMesh Mesh)> _parts = [];
    public RenderedBodyModel(Node3D parent, IReadOnlyList<BodyPiece> pieces, Material material)
    {
        parent.AddChild(Root);
        try
        {
            foreach (var p in pieces)
            {
                var mesh = new ArrayMesh(); MeshInstance3D? node = null;
                try
                {
                    SetSurface(mesh, p, material);
                    node = new MeshInstance3D { Name = p.Name, Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                    Root.AddChild(node); _parts.Add((p, node, mesh));
                }
                catch { if (node is not null) { node.Mesh = null; node.Free(); } mesh.Dispose(); throw; }
            }
        }
        catch { Dispose(); throw; }
    }
    private static void SetSurface(ArrayMesh mesh, BodyPiece piece, Material material)
    {
        using var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = piece.VerticesPixels.Select(v => v * SteveGeometry.Unit).ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = piece.Normals.ToArray(); arrays[(int)Mesh.ArrayType.TexUV] = piece.Uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = piece.TriangleIndices.ToArray();
        mesh.ClearSurfaces(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays); mesh.SurfaceSetMaterial(0, material);
    }
    public void ReplaceSurfaces(IReadOnlyList<BodyPiece> pieces, IReadOnlySet<string> names, Material material)
    {
        foreach (var pair in _parts.Where(p => names.Contains(p.Source.Name)))
            SetSurface(pair.Mesh, pieces.Single(p => p.Name == pair.Source.Name), material);
    }
    public IReadOnlyList<BodyPiece> ReadBack() => _parts.Select(pair =>
    {
        using var arrays = pair.Mesh.SurfaceGetArrays(0);
        var transform = Root.GlobalTransform.AffineInverse() * pair.Node.GlobalTransform;
        var normalMatrix = transform.Basis.Inverse().Transposed();
        return new BodyPiece(pair.Source.Name, pair.Source.ParentName,
            arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Select(v => transform * v / SteveGeometry.Unit).ToArray(),
            arrays[(int)Mesh.ArrayType.Index].AsInt32Array(),
            arrays[(int)Mesh.ArrayType.Normal].AsVector3Array().Select(n => (normalMatrix * n).Normalized()).ToArray(),
            arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array());
    }).ToArray();
    public void ApplyWorldPose(CharacterPose pose)
    {
        pose.ValidateSixBoxCompatibility();
        Root.Basis = new Basis(Vector3.Up, (float)pose.Root.Rotation.Yaw) *
            new Basis(Vector3.Back, (float)pose.Root.Rotation.Roll) * new Basis(Vector3.Right, (float)pose.Root.Rotation.Pitch);
        Root.Position = new((float)pose.Root.X, (float)pose.Root.Y, (float)pose.Root.Z);
        var head = Root.GetNode<MeshInstance3D>("Head");
        var headBasis = new Basis(Vector3.Up, (float)pose.Head.Yaw) * new Basis(Vector3.Right, (float)pose.Head.Pitch);
        var neck = new Vector3(0, 24 * SteveGeometry.Unit, 0);
        head.Transform = new(headBasis, neck - headBasis * neck);
    }
    public void Dispose()
    {
        if (!GodotObject.IsInstanceValid(Root)) return;
        foreach (var pair in _parts) { pair.Node.Mesh = null; pair.Mesh.Dispose(); }
        Root.Free(); _parts.Clear();
    }
}
