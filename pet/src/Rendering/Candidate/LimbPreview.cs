using Godot;
using DesktopPet.Rendering;

namespace DesktopPet.JointPreview;

internal enum LimbScheme { RigidClosed, WideSkin, NarrowBand, MiterCorrective }

// Shared candidate geometry with the historical comparison schemes retained for
// isolated tests. Runtime construction uses MiterCorrective, without physics.
// All schemes use the same two six-pixel bones and the same continuous limb UVs.
internal sealed partial class LimbPreview : Node3D
{
    public const float Unit = 1f / 16f;
    public string PartName { get; }
    public LimbScheme Scheme { get; }
    public Skeleton3D Skeleton { get; }
    public MeshInstance3D MeshNode { get; }
    public IReadOnlyList<Vector3> RestVertices { get; }
    public IReadOnlyList<Vector3> PosedVertices { get; }
    // Submitted vertices include the pose-dependent correction before skeleton skinning.
    // RestVertices always retain the original unmodified 4 x 12 x 4 shape.
    public IReadOnlyList<Vector3> SubmittedVertices { get; }
    public IReadOnlyList<Vector3> SubmittedNormals { get; }
    public IReadOnlyList<Vector3> PosedNormals { get; }
    public IReadOnlyList<Vector2> Uvs { get; }
    public IReadOnlyList<int> TriangleIndices { get; }
    // X is proximal-bone weight, Y is distal-bone weight; sum is always one.
    public IReadOnlyList<Vector2> Weights { get; }
    // Joint cap UVs address a separate edge-extension atlas, not the skin atlas.
    public IReadOnlyList<bool> IsJointCap { get; }
    public Vector3 JointPosition => new(0, -6 * Unit, 0);
    public Vector3 TipPosition { get; private set; }
    public float TransitionStartPixels { get; }
    public float TransitionEndPixels { get; }
    public float AngleDegrees { get; private set; }

    private readonly Vector3[] _rest;
    private readonly Vector3[] _posed;
    private readonly Vector3[] _submitted;
    private readonly Vector3[] _submittedNormals;
    private readonly Vector3[] _posedNormals;
    private readonly Vector2[] _weights;
    private readonly SurfaceData _outside;
    private const float MiterHalfBandPixels = 4;
    private ArrayMesh? _ownedMesh;
    private Skin? _ownedSkin;
    private StandardMaterial3D? _ownedCapMaterial;
    private Texture2D? _ownedCapTexture;
    private bool _resourcesReleased;

    public LimbPreview(string partName, LimbScheme scheme, StandardMaterial3D material)
    {
        if (partName is not ("LeftArm" or "RightArm" or "LeftLeg" or "RightLeg"))
            throw new ArgumentOutOfRangeException(nameof(partName), partName, "Expected a named classic-width limb.");
        if (!Enum.IsDefined(scheme)) throw new ArgumentOutOfRangeException(nameof(scheme));
        ArgumentNullException.ThrowIfNull(material);
        PartName = partName;
        Scheme = scheme;
        Name = partName + scheme;
        (TransitionStartPixels, TransitionEndPixels) = scheme switch
        {
            LimbScheme.WideSkin => (4, 8),
            LimbScheme.NarrowBand => (5, 7),
            LimbScheme.MiterCorrective => (6 - MiterHalfBandPixels, 6 + MiterHalfBandPixels),
            _ => (6, 6)
        };

        try
        {
            Skeleton = new Skeleton3D { Name = "LimbSkeleton" };
            AddChild(Skeleton);
            Skeleton.AddBone("Proximal");
            Skeleton.AddBone("Distal");
            Skeleton.SetBoneParent(1, 0);
            Skeleton.SetBoneRest(0, Transform3D.Identity);
            var distalRest = new Transform3D(Basis.Identity, JointPosition);
            Skeleton.SetBoneRest(1, distalRest);
            Skeleton.ResetBonePoses();
            var skin = _ownedSkin = new Skin();
            skin.AddBind(0, Transform3D.Identity);
            skin.AddBind(1, distalRest.AffineInverse());

            var atlas=SteveGeometry.Parts.Single(p=>p.Name==partName);
            int ox=atlas.AtlasX,oy=atlas.AtlasY;
            var outside = _outside = new SurfaceData();
            var caps = new SurfaceData();
            // One-pixel rows make the weight transition observable without changing
            // the original 4 x 12 x 4 rest shape or duplicating the limb's texture.
            for (int row = 0; row < 12; row++)
            {
                float? rigidWeight = scheme is LimbScheme.RigidClosed or LimbScheme.MiterCorrective
                    ? (row < 6 ? 0 : 1) : null;
                Strip(Vector3.Back * 2 * Unit, Vector3.Right, ox + 4, row, rigidWeight);
                Strip(Vector3.Forward * 2 * Unit, Vector3.Left, ox + 12, row, rigidWeight);
                Strip(Vector3.Left * 2 * Unit, Vector3.Back, ox, row, rigidWeight);
                Strip(Vector3.Right * 2 * Unit, Vector3.Forward, ox + 8, row, rigidWeight);
            }
            EndFace(outside, 0, true, 0, new Rect2(ox + 4, oy, 4, 4), 64);
            EndFace(outside, 12, false, 1, new Rect2(ox + 8, oy, 4, 4), 64);
            if (scheme == LimbScheme.RigidClosed)
            {
                // Each rigid half is independently closed. Their coincident caps
                // and subsequent intersection are intentional defects to inspect.
                EndFace(caps, 6, false, 0, new Rect2(0, 0, 4, 4), new Vector2(8, 4));
                EndFace(caps, 6, true, 1, new Rect2(4, 0, 4, 4), new Vector2(8, 4));
            }

            var mesh = _ownedMesh = new ArrayMesh();
            outside.AddToMesh(mesh, material);
            if (caps.Vertices.Count > 0)
            {
                _ownedCapMaterial = CreateCapMaterial(material, ox, oy);
                _ownedCapTexture = _ownedCapMaterial.AlbedoTexture;
                caps.AddToMesh(mesh, _ownedCapMaterial);
            }
            MeshNode = new MeshInstance3D
            {
                Name = "LimbMesh",
                Mesh = mesh,
                Skin = skin,
                // The skeleton is a sibling, so bind the mesh with an explicit path.
                Skeleton = new NodePath("../LimbSkeleton"),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new Vector3(-1, -1, -1), new Vector3(2, 2, 2))
            };
            AddChild(MeshNode);

            _rest = outside.Vertices.Concat(caps.Vertices).ToArray();
            _posed = new Vector3[_rest.Length];
            _submitted = (Vector3[])_rest.Clone();
            _submittedNormals = outside.Normals.Concat(caps.Normals).ToArray();
            _posedNormals = new Vector3[_rest.Length];
            _weights = outside.Weights.Concat(caps.Weights).ToArray();
            RestVertices = Array.AsReadOnly(_rest);
            PosedVertices = Array.AsReadOnly(_posed);
            SubmittedVertices = Array.AsReadOnly(_submitted);
            SubmittedNormals = Array.AsReadOnly(_submittedNormals);
            PosedNormals = Array.AsReadOnly(_posedNormals);
            Weights = Array.AsReadOnly(_weights);
            Uvs = Array.AsReadOnly(outside.Uvs.Concat(caps.Uvs).ToArray());
            TriangleIndices = Array.AsReadOnly(outside.Indices.Concat(caps.Indices.Select(i => i + outside.Vertices.Count)).ToArray());
            IsJointCap = Array.AsReadOnly(Enumerable.Repeat(false, outside.Vertices.Count)
                .Concat(Enumerable.Repeat(true, caps.Vertices.Count)).ToArray());
            SetAngle(0);

            void Strip(Vector3 faceCenter, Vector3 right, int atlasX, int row, float? forcedWeight)
            {
                var center = faceCenter + Vector3.Down * ((row + .5f) * Unit);
                Quad(outside, center, right * (2 * Unit), Vector3.Up * (.5f * Unit),
                    new Rect2(atlasX, oy + 4 + row, 4, 1), new Vector2(64, 64),
                    forcedWeight ?? DistalWeight(row), forcedWeight ?? DistalWeight(row + 1));
            }
        }
        catch
        {
            ReleaseOwnedResources();
            Free();
            throw;
        }
    }

    public void SetAngle(float degrees)
    {
        if (!float.IsFinite(degrees)) throw new ArgumentOutOfRangeException(nameof(degrees));
        if (Scheme == LimbScheme.MiterCorrective && (degrees < 0 || degrees > 120))
            throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "Miter corrective preview supports 0 through 120 degrees.");
        AngleDegrees = degrees;
        // Arm bends toward the character's front (+Z); knee bends toward -Z.
        float signedAngle = Mathf.DegToRad(degrees) * (PartName.EndsWith("Arm",StringComparison.Ordinal) ? -1 : 1);
        var rotation = new Quaternion(Vector3.Right, signedAngle);
        if (Scheme == LimbScheme.MiterCorrective)
        {
            float tangent = Mathf.Tan(signedAngle * .5f);
            for (int i = 0; i < _rest.Length; i++)
            {
                float axialPixels = -_rest[i].Y / Unit - 6;
                float influence = Mathf.Max(0, 1 - Mathf.Abs(axialPixels) / MiterHalfBandPixels);
                // Correct each half in its own bind coordinates, then let its
                // single bone rotate it. At the seam, the two corrections meet
                // on the angle-bisector plane after the distal bone rotates.
                float ownershipSign = _weights[i].Y == 0 ? 1 : -1;
                float axialCorrection = ownershipSign * _rest[i].Z * tangent * influence;
                _submitted[i] = _rest[i] + Vector3.Down * axialCorrection;
            }
            ReplaceCorrectedMesh();
        }
        Skeleton.SetBonePoseRotation(1, rotation);
        for (int i = 0; i < _rest.Length; i++)
        {
            var distal = JointPosition + rotation * (_submitted[i] - JointPosition);
            _posed[i] = _submitted[i] * _weights[i].X + distal * _weights[i].Y;
            // Miter faces remain planar under the axial correction: their bind
            // normals are unchanged. The duplicated seam vertices deliberately
            // retain each half's hard normal instead of averaging the crease.
            _posedNormals[i] = (_submittedNormals[i] * _weights[i].X +
                (rotation * _submittedNormals[i]) * _weights[i].Y).Normalized();
        }
        TipPosition = JointPosition + rotation * (Vector3.Down * (6 * Unit));
    }

    private void ReplaceCorrectedMesh()
    {
        // Preserve the verified geometry path. Caching unchanged corrective
        // surfaces is a separate optimization with its own regression checks.
        var previous = (ArrayMesh)MeshNode.Mesh;
        var replacement = new ArrayMesh();
        try
        {
            _outside.AddToMesh(replacement, previous.SurfaceGetMaterial(0), _submitted);
            MeshNode.Mesh = replacement;
            _ownedMesh = replacement;
        }
        catch
        {
            replacement.Dispose();
            throw;
        }
        previous.Dispose();
    }

    // Materials supplied by the caller are borrowed. Only the optional cut-cap
    // material/texture, current mesh, and Skin were created by this limb.
    public void ReleaseOwnedResources()
    {
        if (_resourcesReleased) return;
        _resourcesReleased = true;
        if (GodotObject.IsInstanceValid(MeshNode))
        {
            MeshNode.Mesh = null;
            MeshNode.Skin = null;
        }
        _ownedMesh?.Dispose();
        _ownedMesh = null;
        _ownedSkin?.Dispose();
        _ownedSkin = null;
        if (_ownedCapMaterial is not null)
        {
            _ownedCapMaterial.AlbedoTexture = null;
            _ownedCapMaterial.Dispose();
            _ownedCapMaterial = null;
        }
        _ownedCapTexture?.Dispose();
        _ownedCapTexture = null;
    }

    private float DistalWeight(float depthPixels) => Mathf.Clamp(
        (depthPixels - TransitionStartPixels) / (TransitionEndPixels - TransitionStartPixels), 0, 1);

    private static void EndFace(SurfaceData surface, float depth, bool top, float distalWeight, Rect2 uvRect, float uvSize) =>
        EndFace(surface, depth, top, distalWeight, uvRect, new Vector2(uvSize, uvSize));

    private static void EndFace(SurfaceData surface, float depth, bool top, float distalWeight, Rect2 uvRect, Vector2 uvSize) =>
        Quad(surface, Vector3.Down * (depth * Unit), Vector3.Right * (2 * Unit),
            (top ? Vector3.Forward : Vector3.Back) * (2 * Unit), uvRect, uvSize, distalWeight, distalWeight);

    private static void Quad(SurfaceData surface, Vector3 center, Vector3 right, Vector3 up,
        Rect2 uvRect, Vector2 uvSize, float topWeight, float bottomWeight)
    {
        int start = surface.Vertices.Count;
        surface.Vertices.AddRange([center - right + up, center + right + up, center + right - up, center - right - up]);
        var normal = right.Cross(up).Normalized();
        surface.Normals.AddRange([normal, normal, normal, normal]);
        Vector2 uv0 = uvRect.Position / uvSize, uv1 = uvRect.End / uvSize;
        surface.Uvs.AddRange([uv0, new(uv1.X, uv0.Y), uv1, new(uv0.X, uv1.Y)]);
        surface.Weights.AddRange([new(1 - topWeight, topWeight), new(1 - topWeight, topWeight),
            new(1 - bottomWeight, bottomWeight), new(1 - bottomWeight, bottomWeight)]);
        surface.Indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
    }

    private static StandardMaterial3D CreateCapMaterial(StandardMaterial3D original, int ox, int oy)
    {
        using var source = original.AlbedoTexture?.GetImage()
            ?? throw new InvalidOperationException("Rigid caps require the source skin or diagnostic texture.");
        if (source.GetWidth() != 64 || source.GetHeight() != 64)
            throw new InvalidOperationException("Preview material must contain a 64 x 64 atlas.");
        if (source.IsCompressed() && source.Decompress() != Error.Ok)
            throw new InvalidOperationException("The preview texture cannot be read for cap edge extension.");
        using var image = Image.CreateEmpty(8, 4, false, Image.Format.Rgba8);
        for (int cap = 0; cap < 2; cap++)
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
        {
            // Extend the closest boundary texel toward the cap centre. Ties
            // prefer front, then back, left, right. No unrelated atlas region.
            int z = cap == 0 ? 3 - y : y;
            int nearest = 3 - z;
            int u = ox + 4 + x;
            if (z < nearest) { nearest = z; u = ox + 12 + 3 - x; }
            if (x < nearest) { nearest = x; u = ox + z; }
            if (3 - x < nearest) u = ox + 8 + 3 - z;
            image.SetPixel(cap * 4 + x, y, source.GetPixel(u, oy + 4 + (cap == 0 ? 5 : 6)));
        }
        var material = (StandardMaterial3D)original.Duplicate();
        try
        {
            material.AlbedoTexture = ImageTexture.CreateFromImage(image);
            return material;
        }
        catch
        {
            material.Dispose();
            throw;
        }
    }

    private sealed class SurfaceData
    {
        public List<Vector3> Vertices { get; } = [];
        public List<Vector3> Normals { get; } = [];
        public List<Vector2> Uvs { get; } = [];
        public List<Vector2> Weights { get; } = [];
        public List<int> Indices { get; } = [];

        public void AddToMesh(ArrayMesh mesh, Material material, IReadOnlyList<Vector3>? submittedVertices = null)
        {
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = (submittedVertices ?? Vertices).ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = Normals.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = Uvs.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = Indices.ToArray();
            // Four influences per vertex is the Godot default; only slots 0/1
            // are nonzero. The Skin maps these slots to inverse bind poses.
            arrays[(int)Mesh.ArrayType.Bones] = Enumerable.Range(0, Vertices.Count).SelectMany(_ => new[] { 0, 1, 0, 0 }).ToArray();
            arrays[(int)Mesh.ArrayType.Weights] = Weights.SelectMany(w => new[] { w.X, w.Y, 0f, 0f }).ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
    }
}
