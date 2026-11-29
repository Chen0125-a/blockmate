using System.Collections.ObjectModel;
using Godot;
using DesktopPet.Animation;
using DesktopPet.Rendering;

namespace DesktopPet.JointPreview;

internal enum StaticStevePose { Standing, RaisedArms, Seated, Support }

// Vertices are actual scene geometry expressed in this rig's local skin pixels.
// A limb half is an open section of the closed continuous limb, not a collision proxy.
internal sealed record BodyPiece(string Name, string ParentName,
    IReadOnlyList<Vector3> VerticesPixels, IReadOnlyList<int> TriangleIndices,
    IReadOnlyList<Vector3> Normals, IReadOnlyList<Vector2> Uvs);

// Shared candidate geometry, retaining the original isolated pose-study API.
// It owns no animation clock, IK or physics; runtime callers provide named poses.
// The unchanged shoulder/hip boxes deliberately retain their intersections.
internal sealed partial class StaticStevePreview : Node3D
{
    private static readonly Vector3 RestHipPixels = new(0, 12, 0);
    private readonly Node3D _candidateRoot = new() { Name = "Candidate" };
    private readonly Node3D _bodyFrame = new() { Name = "HipFrame" };
    private readonly Node3D? _referenceRoot;
    private readonly Dictionary<string, LimbPreview> _limbs = [];
    private readonly Dictionary<string, MeshInstance3D> _rigidMeshes = [];
    private readonly List<MeshInstance3D> _referenceMeshes = [];
    private readonly List<Mesh> _ownedRigidMeshes = [];
    private bool _resourcesReleased;

    public IReadOnlyDictionary<string, LimbPreview> Limbs { get; }
    public IReadOnlyList<MeshInstance3D> ReferenceMeshes { get; }
    public StaticStevePose Pose { get; private set; }
    public float HipHeightPixels { get; private set; }
    public float TorsoPitchDegrees { get; private set; }
    public bool ReferenceVisible => _referenceRoot?.Visible ?? false;
    public bool IsCustomStudy { get; private set; }

    public StaticStevePreview(StandardMaterial3D material, bool createReference = true)
    {
        ArgumentNullException.ThrowIfNull(material);
        Name = "StaticStevePreview";
        AddChild(_candidateRoot);
        _candidateRoot.AddChild(_bodyFrame);
        if (createReference)
        {
            _referenceRoot = new Node3D { Name = "StandingSixBoxReference", Visible = false };
            AddChild(_referenceRoot);
        }

        try
        {
            foreach (var part in SteveGeometry.Parts)
            {
                if (part.Name is "Head" or "Torso")
                {
                    var pivot = new Node3D
                    {
                        Name = part.Name,
                        Position = (part.PivotPixels - RestHipPixels) * SteveGeometry.Unit
                    };
                    var mesh = SteveGeometry.CreateMesh(part, material);
                    _ownedRigidMeshes.Add(mesh.Mesh);
                    mesh.Position = part.CenterOffset;
                    pivot.AddChild(mesh);
                    _bodyFrame.AddChild(pivot);
                    _rigidMeshes.Add(part.Name, mesh);
                }
                else
                {
                    var limb = new LimbPreview(part.Name, LimbScheme.MiterCorrective, material)
                    {
                        Name = part.Name,
                        Position = (part.PivotPixels - RestHipPixels) * SteveGeometry.Unit
                    };
                    _bodyFrame.AddChild(limb);
                    _limbs.Add(part.Name, limb);
                }

                // The exact production mesh and pivot provide the zero-bend image reference.
                if (_referenceRoot is not null)
                {
                    var referencePivot = new Node3D { Name = part.Name, Position = part.Pivot };
                    var referenceMesh = SteveGeometry.CreateMesh(part, material);
                    _ownedRigidMeshes.Add(referenceMesh.Mesh);
                    referenceMesh.Position = part.CenterOffset;
                    referencePivot.AddChild(referenceMesh);
                    _referenceRoot.AddChild(referencePivot);
                    _referenceMeshes.Add(referenceMesh);
                }
            }

            Limbs = new ReadOnlyDictionary<string, LimbPreview>(_limbs);
            ReferenceMeshes = _referenceMeshes.AsReadOnly();
            SetPose(StaticStevePose.Standing);
        }
        catch
        {
            ReleaseOwnedResources();
            Free();
            throw;
        }
    }

    public void SetPose(StaticStevePose pose)
    {
        if (!Enum.IsDefined(pose)) throw new ArgumentOutOfRangeException(nameof(pose));
        Pose = pose;
        IsCustomStudy = false;
        _candidateRoot.Visible = true;
        if (_referenceRoot is not null) _referenceRoot.Visible = false;

        HipHeightPixels = pose switch
        {
            StaticStevePose.Seated => Mathf.Sqrt(2),
            StaticStevePose.Support => 8,
            _ => 12
        };
        // Support puts the wrist end-face's lowest edge on Y=0 with a 90-degree elbow.
        // This is a geometric pose, not evidence of balance or physical support.
        TorsoPitchDegrees = pose == StaticStevePose.Support
            ? Mathf.RadToDeg(Mathf.Acos((7 * Mathf.Sqrt(2) - 8) / 12))
            : 0;
        _bodyFrame.Position = Vector3.Up * (HipHeightPixels * SteveGeometry.Unit);
        _bodyFrame.Rotation = new Vector3(Mathf.DegToRad(TorsoPitchDegrees), 0, 0);

        foreach (var pair in _limbs)
        {
            string name = pair.Key;
            bool arm = name.EndsWith("Arm", StringComparison.Ordinal);
            float worldPitch = 0, flexion = 0;
            if (pose == StaticStevePose.RaisedArms && arm)
            {
                worldPitch = name == "LeftArm" ? -45 : -30;
                flexion = name == "LeftArm" ? 90 : 60;
            }
            else if (pose == StaticStevePose.Seated && !arm)
            {
                worldPitch = -135;
                flexion = 90;
            }
            else if (pose == StaticStevePose.Support)
            {
                worldPitch = arm ? 45 : 0;
                flexion = 90;
            }

            // All rotations are around X, so removing the torso pitch yields the
            // requested rig-space upper-limb direction without scale or mirroring.
            pair.Value.Rotation = new Vector3(Mathf.DegToRad(worldPitch - TorsoPitchDegrees), 0, 0);
            pair.Value.SetAngle(flexion);
        }
    }

    // Isolated pose study, not a seated action or a physically balanced state.
    // Hip/knee angles and height are explicit so no ground correction can hide a bad pose.
    public void SetLegStudy(float leftHip, float rightHip, float leftKnee, float rightKnee, float hipHeight)
    {
        if (new[] { leftHip, rightHip, leftKnee, rightKnee, hipHeight }.Any(v => !float.IsFinite(v)) ||
            leftHip < 0 || leftHip > 135 || rightHip < 0 || rightHip > 135 ||
            leftKnee < 0 || leftKnee > 90 || rightKnee < 0 || rightKnee > 90)
            throw new ArgumentOutOfRangeException(nameof(leftHip), "Study requires finite forward hips 0..135 and knees 0..90.");
        SetPose(StaticStevePose.Standing);
        IsCustomStudy = true;
        HipHeightPixels = hipHeight;
        _bodyFrame.Position = Vector3.Up * (hipHeight * SteveGeometry.Unit);
        _limbs["LeftLeg"].RotationDegrees = new(-leftHip, 0, 0);
        _limbs["RightLeg"].RotationDegrees = new(-rightHip, 0, 0);
        _limbs["LeftLeg"].SetAngle(leftKnee);
        _limbs["RightLeg"].SetAngle(rightKnee);
    }

    // V2b.1 local geometry only. Root translation/rotation and the allowed Head
    // data are deliberately consumed by the outer displayed model, after the
    // X-prism measurements. This method applies only four upper-limb pitches.
    public void SetWalkingStudy(CharacterPose pose)
    {
        pose.ValidateSixBoxCompatibility();
        double limit = 20 * Math.PI / 180;
        if (Math.Abs(pose.LeftUpperArm.Pitch) > limit || Math.Abs(pose.RightUpperArm.Pitch) > limit ||
            Math.Abs(pose.LeftUpperLeg.Pitch) > limit || Math.Abs(pose.RightUpperLeg.Pitch) > limit)
            throw new ArgumentOutOfRangeException(nameof(pose), "Walking study requires upper-limb pitches within +/-20 degrees.");
        // No state changes above this point: invalid input cannot partially pose the rig.
        SetPose(StaticStevePose.Standing);
        IsCustomStudy = true;
        ((Node3D)_rigidMeshes["Head"].GetParent()).Basis = Basis.Identity;
        ((Node3D)_rigidMeshes["Torso"].GetParent()).Basis = Basis.Identity;
        _limbs["LeftArm"].Rotation = new((float)pose.LeftUpperArm.Pitch, 0, 0);
        _limbs["RightArm"].Rotation = new((float)pose.RightUpperArm.Pitch, 0, 0);
        _limbs["LeftLeg"].Rotation = new((float)pose.LeftUpperLeg.Pitch, 0, 0);
        _limbs["RightLeg"].Rotation = new((float)pose.RightUpperLeg.Pitch, 0, 0);
    }

    public void SetReferenceVisible(bool visible)
    {
        if (visible && _referenceRoot is null)
            throw new InvalidOperationException("This candidate rig was created without a comparison model.");
        if (visible && (Pose != StaticStevePose.Standing || IsCustomStudy))
            throw new InvalidOperationException("The six-box image reference is defined only for Standing.");
        if (_referenceRoot is not null) _referenceRoot.Visible = visible;
        _candidateRoot.Visible = !visible;
    }

    // The caller owns this Node and the borrowed material/texture. Release only
    // geometry resources created here before freeing the source rig or its world.
    public void ReleaseOwnedResources()
    {
        if (_resourcesReleased) return;
        _resourcesReleased = true;
        foreach (var limb in _limbs.Values) limb.ReleaseOwnedResources();
        foreach (var mesh in _rigidMeshes.Values.Concat(_referenceMeshes))
        {
            if (!GodotObject.IsInstanceValid(mesh)) continue;
            mesh.Mesh = null;
            mesh.MaterialOverride = null;
        }
        foreach (var mesh in _ownedRigidMeshes) mesh.Dispose();
        _ownedRigidMeshes.Clear();
    }

    // Call after the scene has drawn the requested pose. Baking obtains the engine's
    // skeleton result; it does not substitute the fixture's CPU PosedVertices array.
    public IReadOnlyList<BodyPiece> GetBodyPieces()
    {
        RequireScene();
        var pieces = new List<BodyPiece>(10);
        foreach (var pair in _rigidMeshes)
        {
            var (vertices, indices, normals, uvs) = ReadMesh(pair.Value.Mesh);
            var transform = GlobalTransform.AffineInverse() * pair.Value.GlobalTransform;
            var normalTransform = transform.Basis.Inverse().Transposed();
            pieces.Add(new BodyPiece(pair.Key, pair.Key == "Head" ? "Torso" : "Rig",
                Array.AsReadOnly(vertices.Select(v => (transform * v) / SteveGeometry.Unit).ToArray()),
                Array.AsReadOnly(indices),
                Array.AsReadOnly(normals.Select(n => (normalTransform * n).Normalized()).ToArray()),
                Array.AsReadOnly(uvs)));
        }

        foreach (var pair in _limbs)
        {
            var limb = pair.Value;
            using var baked = limb.MeshNode.BakeMeshFromCurrentSkeletonPose();
            // Some Godot bake paths omit UVs; in that case read the actual submitted
            // mesh's unchanged UV stream, not a reconstructed atlas mapping.
            var (vertices, indices, normals, uvs) = ReadMesh(baked, limb.MeshNode.Mesh);
            if (vertices.Length != limb.Weights.Count)
                throw new InvalidOperationException($"{pair.Key} baked vertex count differs from its ownership weights.");
            var transform = GlobalTransform.AffineInverse() * limb.MeshNode.GlobalTransform;
            var normalTransform = transform.Basis.Inverse().Transposed();
            string side = pair.Key.StartsWith("Left", StringComparison.Ordinal) ? "Left" : "Right";
            string kind = pair.Key.EndsWith("Arm", StringComparison.Ordinal) ? "Arm" : "Leg";
            string upper = side + "Upper" + kind;
            string lower = side + "Lower" + kind;
            AddLimbHalf(upper, "Torso", 0);
            AddLimbHalf(lower, upper, 1);

            void AddLimbHalf(string name, string parent, int owner)
            {
                var remap = new Dictionary<int, int>();
                var halfVertices = new List<Vector3>();
                var halfNormals = new List<Vector3>();
                var halfUvs = new List<Vector2>();
                for (int i = 0; i < vertices.Length; i++)
                {
                    var weight = limb.Weights[i];
                    if ((weight.Y != 0 && weight.Y != 1) || weight.X + weight.Y != 1)
                        throw new InvalidOperationException($"{pair.Key} requires rigid 0/1 ownership for piece measurements.");
                    if (weight.Y != owner) continue;
                    remap.Add(i, halfVertices.Count);
                    halfVertices.Add((transform * vertices[i]) / SteveGeometry.Unit);
                    halfNormals.Add((normalTransform * normals[i]).Normalized());
                    halfUvs.Add(uvs[i]);
                }
                var halfIndices = new List<int>();
                for (int t = 0; t < indices.Length; t += 3)
                {
                    int owned = 0;
                    for (int c = 0; c < 3; c++) if (remap.ContainsKey(indices[t + c])) owned++;
                    if (owned == 0) continue;
                    if (owned != 3)
                        throw new InvalidOperationException($"{pair.Key} has a triangle spanning two piece owners.");
                    for (int c = 0; c < 3; c++) halfIndices.Add(remap[indices[t + c]]);
                }
                pieces.Add(new BodyPiece(name, parent, halfVertices.AsReadOnly(), halfIndices.AsReadOnly(),
                    halfNormals.AsReadOnly(), halfUvs.AsReadOnly()));
            }
        }
        return pieces.AsReadOnly();
    }

    public IReadOnlyDictionary<string, Vector3> GetLandmarksPixels()
    {
        RequireScene();
        var inverse = GlobalTransform.AffineInverse();
        var frame = inverse * _bodyFrame.GlobalTransform;
        var points = new Dictionary<string, Vector3>
        {
            ["HipCenter"] = frame.Origin / SteveGeometry.Unit,
            ["Neck"] = (frame * (Vector3.Up * (12 * SteveGeometry.Unit))) / SteveGeometry.Unit
        };
        foreach (var pair in _limbs)
        {
            var skeleton = pair.Value.Skeleton;
            var toRig = inverse * skeleton.GlobalTransform;
            var proximal = skeleton.GetBoneGlobalPose(0);
            var distal = skeleton.GetBoneGlobalPose(1);
            points.Add(pair.Key + "Root", (toRig * proximal.Origin) / SteveGeometry.Unit);
            points.Add(pair.Key + "Joint", (toRig * distal.Origin) / SteveGeometry.Unit);
            points.Add(pair.Key + "Tip", (toRig * (distal * (Vector3.Down * (6 * SteveGeometry.Unit)))) / SteveGeometry.Unit);
        }
        return new ReadOnlyDictionary<string, Vector3>(points);
    }

    private void RequireScene()
    {
        if (!IsInsideTree())
            throw new InvalidOperationException("Static preview measurements require a rig attached to the scene tree.");
    }

    private static (Vector3[] Vertices, int[] Indices, Vector3[] Normals, Vector2[] Uvs) ReadMesh(
        Mesh mesh, Mesh? uvFallback = null)
    {
        if (mesh is not ArrayMesh arrayMesh)
            throw new InvalidOperationException("Static preview measurements require ArrayMesh geometry.");
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        for (int surface = 0; surface < arrayMesh.GetSurfaceCount(); surface++)
        {
            using var arrays = arrayMesh.SurfaceGetArrays(surface);
            int offset = vertices.Count;
            var surfaceVertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var surfaceNormals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var uvSlot = arrays[(int)Mesh.ArrayType.TexUV];
            Vector2[] surfaceUvs = uvSlot.VariantType == Variant.Type.Nil ? [] : uvSlot.AsVector2Array();
            if (surfaceUvs.Length == 0 && uvFallback is ArrayMesh fallback && surface < fallback.GetSurfaceCount())
            {
                using var fallbackArrays = fallback.SurfaceGetArrays(surface);
                surfaceUvs = fallbackArrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            }
            if (surfaceNormals.Length != surfaceVertices.Length || surfaceUvs.Length != surfaceVertices.Length)
                throw new InvalidOperationException("Static preview geometry is missing per-vertex normals or UVs.");
            vertices.AddRange(surfaceVertices);
            normals.AddRange(surfaceNormals);
            uvs.AddRange(surfaceUvs);
            indices.AddRange(arrays[(int)Mesh.ArrayType.Index].AsInt32Array().Select(i => i + offset));
        }
        if (vertices.Count == 0 || indices.Count == 0 || indices.Count % 3 != 0)
            throw new InvalidOperationException("Static preview geometry has missing vertices or incomplete triangles.");
        return (vertices.ToArray(), indices.ToArray(), normals.ToArray(), uvs.ToArray());
    }
}
