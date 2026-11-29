using Godot;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace DesktopPet.JointPreview;

// Surface contact is deliberately separate from a rigid-body COM or joint anchor.
internal readonly record struct SurfaceHit(string PieceId, string BodyPartId, int TriangleIndex,
    Vector3 MeshLocalPoint, Vector3 ScenePoint, Vector3 SceneNormal, float RayDistance);

internal sealed class MeshSurfaceMap
{
    // Barycentric tolerance only absorbs float error at shared indexed edges.
    // It is not a pixel-sized expansion of the clickable area. Equal-depth
    // shared faces retain input order, avoiding unstable piece IDs at a seam.
    private const float EdgeTolerance = 1e-6f, DistanceTolerance = 1e-6f;
    private sealed record Piece(string Id, string Owner, uint Layers, BaseMaterial3D.CullModeEnum Cull,
        Transform3D Transform, Vector3[] Local, Vector3[] Scene, Vector3[] Normals, int[] Indices);
    private readonly Piece[] _pieces;
    public IReadOnlyList<Vector3> SceneVertices { get; }

    private MeshSurfaceMap(Piece[] pieces)
    {
        _pieces = pieces;
        SceneVertices = Array.AsReadOnly(pieces.SelectMany(p => p.Indices.Distinct().Select(i => p.Scene[i])).ToArray());
    }

    // This is a frame snapshot: it owns copied arrays/value transforms and never
    // retains Godot nodes or resources after capture. Capture again after posing.
    public static MeshSurfaceMap Capture(IEnumerable<MeshInstance3D> meshes)
    {
        ArgumentNullException.ThrowIfNull(meshes);
        var pieces = new List<Piece>();
        foreach (var node in meshes)
        {
            if (node is null || !GodotObject.IsInstanceValid(node) || !node.IsInsideTree())
                throw new ArgumentException("Mesh capture requires live nodes inside the scene tree.", nameof(meshes));
            if (!node.IsVisibleInTree()) continue;
            if (node.Mesh is not ArrayMesh mesh || mesh.GetSurfaceCount() != 1
                || mesh.SurfaceGetPrimitiveType(0) != Mesh.PrimitiveType.Triangles)
                throw new NotSupportedException("Mesh capture requires one indexed ArrayMesh triangle surface: " + node.Name);
            string id = node.Name.ToString(), owner = Owner(id);
            var transform = node.GlobalTransform;
            if (!transform.IsFinite() || transform.Basis.Determinant() <= 1e-8f)
                throw new NotSupportedException("Mesh capture requires a finite nonsingular, nonmirrored transform: " + id);
            var active = node.GetActiveMaterial(0);
            if (active is not null && (active is not BaseMaterial3D standard
                || standard.Transparency != BaseMaterial3D.TransparencyEnum.Disabled || standard.NoDepthTest))
                throw new NotSupportedException("Mesh capture supports opaque depth-tested BaseMaterial3D surfaces only: " + id);
            var cull = (active as BaseMaterial3D)?.CullMode ?? BaseMaterial3D.CullModeEnum.Back;
            using var arrays = mesh.SurfaceGetArrays(0);
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil
                ? [] : arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            if (vertices.Length == 0 || vertices.Any(v => !v.IsFinite()) || indices.Length == 0 || indices.Length % 3 != 0
                || indices.Any(i => i < 0 || i >= vertices.Length)
                || (normals.Length != 0 && (normals.Length != vertices.Length || normals.Any(n => !n.IsFinite() || n.LengthSquared() < 1e-12f))))
                throw new ArgumentException("Invalid indexed vertices or normals: " + id, nameof(meshes));
            var scene = vertices.Select(v => transform * v).ToArray();
            if (scene.Any(v => !v.IsFinite())) throw new ArgumentException("Nonfinite transformed vertex: " + id, nameof(meshes));
            pieces.Add(new(id, owner, node.Layers, cull, transform, vertices, scene, normals, indices));
        }
        return new(pieces.ToArray());
    }

    public Point[][] Project(Camera3D camera, Size clientSize, Vector2 viewportSize)
    {
        ValidateCamera(camera);
        if (clientSize.Width <= 0 || clientSize.Height <= 0 || !viewportSize.IsFinite() || viewportSize.X <= 0 || viewportSize.Y <= 0)
            throw new ArgumentException("Projection requires finite nonempty viewport and client sizes.");
        var rows = new List<(int Left, int Right)>?[clientSize.Height];
        foreach (var piece in VisiblePieces(camera))
        for (int offset = 0; offset < piece.Indices.Length; offset += 3)
        {
            var a = piece.Scene[piece.Indices[offset]]; var b = piece.Scene[piece.Indices[offset + 1]];
            var c = piece.Scene[piece.Indices[offset + 2]];
            var cross = (b - a).Cross(c - a);
            if (cross.LengthSquared() < 1e-16f || !FacesCamera(piece.Cull, cross, camera.ProjectRayNormal(camera.UnprojectPosition((a + b + c) / 3)))) continue;
            Rasterize(Pixel(a), Pixel(b), Pixel(c));
        }

        // GDI consumes integer vertices, not the GPU's floating-point triangle
        // edges. Rounding every triangle corner first can eat narrow ankle faces
        // and create an internal gap where two silhouettes meet. Rasterize actual
        // projected triangles at client pixel centres, union row spans, then emit
        // exact integer rectangles. No bitmap readback or region dilation is used.
        var result = new List<Point[]>();
        var previous = new Dictionary<(int Left, int Right), int>();
        for (int y = 0; y < rows.Length; y++)
        {
            var spans = rows[y];
            if (spans is null) { previous.Clear(); continue; }
            var current = new Dictionary<(int Left, int Right), int>();
            spans.Sort((a, b) => a.Left != b.Left ? a.Left.CompareTo(b.Left) : a.Right.CompareTo(b.Right));
            var merged = spans[0];
            for (int i = 1; i <= spans.Count; i++)
            {
                if (i < spans.Count && spans[i].Left <= merged.Right)
                { merged.Right = Math.Max(merged.Right, spans[i].Right); continue; }
                if (previous.TryGetValue(merged, out int index))
                { result[index][2] = new(merged.Right, y + 1); result[index][3] = new(merged.Left, y + 1); }
                else
                {
                    index = result.Count;
                    result.Add([new(merged.Left, y), new(merged.Right, y), new(merged.Right, y + 1), new(merged.Left, y + 1)]);
                }
                current.Add(merged, index);
                if (i < spans.Count) merged = spans[i];
            }
            previous = current;
        }
        return result.ToArray();

        (double X, double Y) Pixel(Vector3 scene)
        {
            var point = camera.UnprojectPosition(scene);
            if (!point.IsFinite()) throw new InvalidOperationException("Projection produced a nonfinite pixel.");
            return (point.X * (double)clientSize.Width / viewportSize.X, point.Y * (double)clientSize.Height / viewportSize.Y);
        }

        void Rasterize((double X, double Y) a, (double X, double Y) b, (double X, double Y) c)
        {
            double twiceArea = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (twiceArea == 0) return;
            int first = Bound(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - .5, clientSize.Height);
            int end = Bound(Math.Max(a.Y, Math.Max(b.Y, c.Y)) - .5, clientSize.Height);
            for (int y = first; y < end; y++)
            {
                double scanY = y + .5, left = double.PositiveInfinity, right = double.NegativeInfinity;
                Edge(a, b); Edge(b, c); Edge(c, a);
                if (!double.IsFinite(left) || !double.IsFinite(right)) continue;
                // Left inclusive/right exclusive and top inclusive/bottom exclusive
                // preserve shared edges without inflating an outer boundary.
                int begin = Bound(left - .5, clientSize.Width), finish = Bound(right - .5, clientSize.Width);
                if (begin < finish) (rows[y] ??= []).Add((begin, finish));

                void Edge((double X, double Y) p, (double X, double Y) q)
                {
                    if (!((p.Y <= scanY && scanY < q.Y) || (q.Y <= scanY && scanY < p.Y))) return;
                    double x = p.X + (scanY - p.Y) * (q.X - p.X) / (q.Y - p.Y);
                    left = Math.Min(left, x); right = Math.Max(right, x);
                }
            }
        }

        static int Bound(double edge, int limit) => (int)Math.Clamp(Math.Ceiling(edge), 0, limit);
    }

    public SurfaceHit? Pick(Camera3D camera, Vector2 viewportPoint)
    {
        ValidateCamera(camera);
        if (!viewportPoint.IsFinite()) throw new ArgumentException("Picking requires a finite viewport pointer.", nameof(viewportPoint));
        var origin = camera.ProjectRayOrigin(viewportPoint);
        var direction = camera.ProjectRayNormal(viewportPoint).Normalized();
        SurfaceHit? nearest = null;
        foreach (var piece in VisiblePieces(camera))
        for (int offset = 0; offset < piece.Indices.Length; offset += 3)
        {
            int ia = piece.Indices[offset], ib = piece.Indices[offset + 1], ic = piece.Indices[offset + 2];
            var a = piece.Scene[ia]; var e1 = piece.Scene[ib] - a; var e2 = piece.Scene[ic] - a;
            var cross = e1.Cross(e2);
            if (cross.LengthSquared() < 1e-16f || !FacesCamera(piece.Cull, cross, direction)) continue;
            var p = direction.Cross(e2); float determinant = e1.Dot(p);
            // Relative angular threshold works for both small cut triangles and
            // large body faces; it does not enlarge a face to catch nearby rays.
            if (Math.Abs(determinant) <= cross.Length() * 1e-7f) continue;
            var displacement = origin - a;
            float u = displacement.Dot(p) / determinant;
            if (u < -EdgeTolerance || u > 1 + EdgeTolerance) continue;
            var q = displacement.Cross(e1);
            float v = direction.Dot(q) / determinant;
            if (v < -EdgeTolerance || u + v > 1 + EdgeTolerance) continue;
            float distance = e2.Dot(q) / determinant;
            if (!float.IsFinite(distance) || distance < 0 || (nearest.HasValue && distance >= nearest.Value.RayDistance - DistanceTolerance)) continue;
            var local = piece.Local[ia] * (1 - u - v) + piece.Local[ib] * u + piece.Local[ic] * v;
            var scene = piece.Transform * local;
            if (!camera.IsPositionInFrustum(scene)) continue;
            // Contact requires the triangle plane normal, not a shading normal.
            // Godot may quantize submitted normals in the rendering buffer; use
            // them only to choose the outward sign, never to tilt contact forces.
            var localNormal = -(piece.Local[ib] - piece.Local[ia]).Cross(piece.Local[ic] - piece.Local[ia]);
            if (piece.Normals.Length != 0 && localNormal.Dot(piece.Normals[ia] + piece.Normals[ib] + piece.Normals[ic]) < 0)
                localNormal = -localNormal;
            var normal = (piece.Transform.Basis.Inverse().Transposed() * localNormal).Normalized();
            nearest = new(piece.Id, piece.Owner, offset / 3, local, scene, normal, distance);
        }
        return nearest;
    }

    private IEnumerable<Piece> VisiblePieces(Camera3D camera)
    {
        var view = camera.GetCameraTransform().AffineInverse();
        foreach (var piece in _pieces)
        {
            if ((piece.Layers & camera.CullMask) == 0) continue;
            // Near/far clipping needs polygon clipping, which this desktop-only
            // probe does not implement. Refuse it instead of returning a hull or
            // accepting a face that the camera cannot draw. Side edges are safely
            // clipped by the native client region after triangle projection.
            foreach (int index in piece.Indices.Distinct())
            {
                float depth = -(view * piece.Scene[index]).Z;
                if (depth < camera.Near || depth > camera.Far)
                    throw new NotSupportedException("Mesh surface crosses or lies outside the camera near/far range: " + piece.Id);
            }
            yield return piece;
        }
    }

    private static bool FacesCamera(BaseMaterial3D.CullModeEnum cull, Vector3 cross, Vector3 ray)
    {
        // Godot uses clockwise front winding, hence -cross is the outward face.
        float facing = cross.Dot(ray);
        return cull switch { BaseMaterial3D.CullModeEnum.Disabled => true,
            BaseMaterial3D.CullModeEnum.Back => facing > 0,
            BaseMaterial3D.CullModeEnum.Front => facing < 0,
            _ => throw new NotSupportedException("Unsupported cull mode.") };
    }

    private static void ValidateCamera(Camera3D camera)
    {
        if (camera is null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree()
            || !camera.GetCameraTransform().IsFinite() || camera.Near <= 0 || camera.Far <= camera.Near)
            throw new ArgumentException("Projection and picking require a live camera with a valid clipping range.", nameof(camera));
    }

    private static string Owner(string piece) => piece switch
    {
        "Head" => "Head", "Torso" or "LeftTorso" or "RightTorso" => "Torso",
        "LeftArm" or "LeftUpperArm" or "LeftLowerArm" => "LeftArm",
        "RightArm" or "RightUpperArm" or "RightLowerArm" => "RightArm",
        "LeftLeg" or "LeftUpperLeg" or "LeftLowerLeg" => "LeftLeg",
        "RightLeg" or "RightUpperLeg" or "RightLowerLeg" => "RightLeg",
        _ => throw new NotSupportedException("Unmapped surface piece ID: " + piece)
    };
}
