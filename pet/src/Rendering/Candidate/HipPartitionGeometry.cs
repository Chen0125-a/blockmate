using System.Collections.ObjectModel;
using Godot;

namespace DesktopPet.JointPreview;

internal sealed record HipPiecePartition(bool WasClipped,
    IReadOnlyList<int> SourceTriangleIndices, IReadOnlyList<bool> IsCapVertex,
    IReadOnlyList<bool> IsCapTriangle, IReadOnlyList<Vector3> CutBoundaryPixels,
    Vector2? CapUv, int? CapUvSourceTriangleIndex, Vector3? CapUvSourcePointPixels)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? GeneratorDiagnostics { get; init; }
}

internal sealed record HipPartitionResult(IReadOnlyList<BodyPiece> OriginalPieces,
    IReadOnlyList<BodyPiece> Pieces, Vector3 PlaneOriginPixels, Vector3 PlaneNormal,
    double RelativeHipDegrees, IReadOnlyDictionary<string, HipPiecePartition> PieceMetadata);

internal sealed record HipPartitionPlane(Vector3 OriginPixels, Vector3 Normal,
    double RelativeHipDegrees, bool KeepPositive);

// Provenance has two stages: split metadata maps each torso half to the original
// Torso; piece metadata maps the final surfaces to SourcePieces. Thus a retained
// midline cap is distinguishable from a newly added hip cap after the second cut.
internal sealed record HipIndependentPartitionResult(IReadOnlyList<BodyPiece> OriginalPieces,
    IReadOnlyList<BodyPiece> SourcePieces, IReadOnlyList<BodyPiece> Pieces,
    Vector3 TorsoSplitOriginPixels, Vector3 TorsoSplitNormal,
    IReadOnlyDictionary<string, HipPiecePartition> TorsoSplitMetadata,
    IReadOnlyDictionary<string, string> SourceNameByPiece,
    IReadOnlyDictionary<string, HipPartitionPlane> IndependentPlanes,
    IReadOnlyDictionary<string, HipPiecePartition> PieceMetadata);

// Isolated static visual study. Clip the already posed triangles, including the
// knee correction, rather than adding a second deformation field. No bone moves.
internal static class HipPartitionGeometry
{
    private const double ContractTolerance = .001;
    private const double PlaneTolerance = .00001;
    private const float MergeTolerance = .00001f;
    private const double CapSampleInsetPixels = .0001;
    private static readonly HashSet<string> CutNames = ["Torso", "LeftUpperLeg", "RightUpperLeg"];
    private static readonly HashSet<string> ExpectedNames =
        ["Head", "Torso", "LeftUpperArm", "LeftLowerArm", "RightUpperArm", "RightLowerArm",
            "LeftUpperLeg", "LeftLowerLeg", "RightUpperLeg", "RightLowerLeg"];

    public static HipPartitionResult Build(IReadOnlyList<BodyPiece> originalPieces,
        IReadOnlyDictionary<string, Vector3> landmarks)
    {
        var rig = ReadRigContract(originalPieces, landmarks);
        Require(rig.LeftDown.DistanceTo(rig.RightDown) <= PlaneTolerance,
            "left and right hips must have the same direction in this preview");
        var plane = MakeHipPlane(rig.Hip, rig.TorsoUp, rig.LeftDown, true);
        var result = new List<BodyPiece>(originalPieces.Count);
        var metadata = new Dictionary<string, HipPiecePartition>();
        // Reuse an intersection only for the same geometric source edge. Nearby
        // intersections can belong to different faces and must remain distinct.
        // Normals and UVs still interpolate independently on each source face.
        var sharedPlaneEdges = new Dictionary<CutEdge, Vector3>();
        foreach (var piece in originalPieces)
        {
            var partitioned = CutNames.Contains(piece.Name)
                ? PartitionPiece(piece, plane with { KeepPositive = piece.Name == "Torso" }, sharedPlaneEdges)
                : (Piece: piece, Metadata: Unchanged(piece));
            result.Add(partitioned.Piece);
            metadata.Add(piece.Name, partitioned.Metadata);
        }
        return new(Array.AsReadOnly(originalPieces.ToArray()), result.AsReadOnly(), plane.OriginPixels,
            plane.Normal, plane.RelativeHipDegrees, new ReadOnlyDictionary<string, HipPiecePartition>(metadata));
    }

    public static HipIndependentPartitionResult BuildIndependent(IReadOnlyList<BodyPiece> originalPieces,
        IReadOnlyDictionary<string, Vector3> landmarks) => BuildIndependentCore(originalPieces, landmarks, false);

    // Isolated legacy-gait study: signed sagittal hips with straight knees.
    // The established static entry points retain their forward-only contract.
    public static HipIndependentPartitionResult BuildWalking(IReadOnlyList<BodyPiece> originalPieces,
        IReadOnlyDictionary<string, Vector3> landmarks) => BuildIndependentCore(originalPieces, landmarks, true);

    private static HipIndependentPartitionResult BuildIndependentCore(IReadOnlyList<BodyPiece> originalPieces,
        IReadOnlyDictionary<string, Vector3> landmarks, bool walking)
    {
        var rig = ReadRigContract(originalPieces, landmarks, walking);
        var leftPlane = MakeHipPlane(rig.Hip, rig.TorsoUp, rig.LeftDown, true, walking);
        var rightPlane = MakeHipPlane(rig.Hip, rig.TorsoUp, rig.RightDown, true, walking);
        var torso = originalPieces.Single(piece => piece.Name == "Torso");
        var splitNormal = Vector3.Right;
        Require(torso.VerticesPixels.Any(p => Distance(p, rig.Hip, splitNormal) > PlaneTolerance) &&
            torso.VerticesPixels.Any(p => Distance(p, rig.Hip, splitNormal) < -PlaneTolerance),
            "torso does not cross its original X midline");
        var sharedSplitEdges = new Dictionary<CutEdge, Vector3>();
        var leftSplit = ClipPiece(torso, rig.Hip, splitNormal, true, sharedSplitEdges);
        var rightSplit = ClipPiece(torso, rig.Hip, splitNormal, false, sharedSplitEdges);
        var leftTorso = leftSplit.Piece with { Name = "LeftTorso", ParentName = "Torso" };
        var rightTorso = rightSplit.Piece with { Name = "RightTorso", ParentName = "Torso" };
        var splitMetadata = new Dictionary<string, HipPiecePartition>
        {
            [leftTorso.Name] = leftSplit.Metadata,
            [rightTorso.Name] = rightSplit.Metadata
        };
        var sources = new List<BodyPiece>(11);
        var sourceNames = new Dictionary<string, string>();
        foreach (var piece in originalPieces)
        {
            if (piece.Name == "Torso")
            {
                sources.Add(leftTorso);
                sources.Add(rightTorso);
                sourceNames.Add(leftTorso.Name, "Torso");
                sourceNames.Add(rightTorso.Name, "Torso");
            }
            else
            {
                sources.Add(piece);
                sourceNames.Add(piece.Name, piece.Name);
            }
        }
        var planes = new Dictionary<string, HipPartitionPlane>
        {
            ["LeftTorso"] = leftPlane,
            ["LeftUpperLeg"] = leftPlane with { KeepPositive = false },
            ["RightTorso"] = rightPlane,
            ["RightUpperLeg"] = rightPlane with { KeepPositive = false }
        };
        var result = new List<BodyPiece>(11);
        var metadata = new Dictionary<string, HipPiecePartition>();
        // Separate edge caches prevent reusing an intersection on another plane.
        var sharedLeftEdges = new Dictionary<CutEdge, Vector3>();
        var sharedRightEdges = new Dictionary<CutEdge, Vector3>();
        foreach (var piece in sources)
        {
            var partitioned = planes.TryGetValue(piece.Name, out var plane)
                ? PartitionPiece(piece, plane, piece.Name.StartsWith("Left", StringComparison.Ordinal)
                    ? sharedLeftEdges : sharedRightEdges)
                : (Piece: piece, Metadata: Unchanged(piece));
            result.Add(partitioned.Piece);
            metadata.Add(piece.Name, partitioned.Metadata);
        }
        return new(Array.AsReadOnly(originalPieces.ToArray()), sources.AsReadOnly(), result.AsReadOnly(),
            rig.Hip, splitNormal, new ReadOnlyDictionary<string, HipPiecePartition>(splitMetadata),
            new ReadOnlyDictionary<string, string>(sourceNames),
            new ReadOnlyDictionary<string, HipPartitionPlane>(planes),
            new ReadOnlyDictionary<string, HipPiecePartition>(metadata));
    }

    private static (Vector3 Hip, Vector3 TorsoUp, Vector3 LeftDown, Vector3 RightDown) ReadRigContract(
        IReadOnlyList<BodyPiece> originalPieces, IReadOnlyDictionary<string, Vector3> landmarks, bool walking = false)
    {
        ArgumentNullException.ThrowIfNull(originalPieces);
        ArgumentNullException.ThrowIfNull(landmarks);
        if (originalPieces.Count != 10 || !originalPieces.Select(p => p.Name).ToHashSet().SetEquals(ExpectedNames))
            throw new InvalidOperationException("Hip partition requires the ten named static body pieces.");
        foreach (var piece in originalPieces) ValidatePiece(piece);

        Vector3 Landmark(string key)
        {
            if (!landmarks.TryGetValue(key, out var point) || !Finite(point))
                throw new InvalidOperationException($"Hip partition is missing finite landmark {key}.");
            return point;
        }

        var hip = Landmark("HipCenter");
        var torsoVector = Landmark("Neck") - hip;
        var leftRoot = Landmark("LeftLegRoot");
        var rightRoot = Landmark("RightLegRoot");
        var leftVector = Landmark("LeftLegJoint") - leftRoot;
        var rightVector = Landmark("RightLegJoint") - rightRoot;
        Require(Math.Abs(torsoVector.Length() - 12) <= ContractTolerance &&
            Math.Abs(leftVector.Length() - 6) <= ContractTolerance &&
            Math.Abs(rightVector.Length() - 6) <= ContractTolerance, "original torso/upper-leg bone lengths changed");
        Require(Math.Abs(leftRoot.Y - rightRoot.Y) <= ContractTolerance &&
            Math.Abs(leftRoot.Z - rightRoot.Z) <= ContractTolerance &&
            Math.Abs(leftRoot.Y - hip.Y) <= ContractTolerance &&
            Math.Abs(leftRoot.Z - hip.Z) <= ContractTolerance &&
            Math.Abs(leftRoot.X - hip.X - 2) <= ContractTolerance &&
            Math.Abs(rightRoot.X - hip.X + 2) <= ContractTolerance, "original symmetric hip anchors changed");
        if (walking)
        {
            foreach (string side in new[] { "Left", "Right" })
            {
                var upper = (Landmark(side + "LegJoint") - Landmark(side + "LegRoot")).Normalized();
                var lower = Landmark(side + "LegTip") - Landmark(side + "LegJoint");
                Require(Math.Abs(lower.Length() - 6) <= ContractTolerance,
                    side + " walking lower-leg bone length changed");
                var distal = lower.Normalized();
                double kneeDegrees = Math.Atan2((double)upper.Y * distal.Z - (double)upper.Z * distal.Y,
                    (double)upper.Y * distal.Y + (double)upper.Z * distal.Z) * 180 / Math.PI;
                Require(Math.Abs(upper.X) <= PlaneTolerance && Math.Abs(distal.X) <= PlaneTolerance &&
                    double.IsFinite(kneeDegrees) && Math.Abs(kneeDegrees) <= ContractTolerance,
                    side + " walking preview requires X-axis-only straight knees (within .001 degrees)");
            }
        }
        return (hip, torsoVector.Normalized(), leftVector.Normalized(), rightVector.Normalized());
    }

    private static HipPartitionPlane MakeHipPlane(Vector3 hip, Vector3 torsoUp,
        Vector3 upperDown, bool keepPositive, bool walking = false)
    {
        Require(Math.Abs(torsoUp.X) <= PlaneTolerance && Math.Abs(upperDown.X) <= PlaneTolerance,
            "hip partition supports the current X-axis-only poses");

        // Signed angle from the torso's downward direction to the upper leg.
        // Forward hip flexion is negative X, so its reported angle is positive;
        // the walking entry point also retains the negative backward angle.
        double downY = -torsoUp.Y, downZ = -torsoUp.Z;
        double relativeDegrees = -Math.Atan2(downY * upperDown.Z - downZ * upperDown.Y,
            downY * upperDown.Y + downZ * upperDown.Z) * 180 / Math.PI;
        double minimum = walking ? -20 : 0, maximum = walking ? 20 : 135;
        Require(double.IsFinite(relativeDegrees) && relativeDegrees >= minimum - ContractTolerance &&
            relativeDegrees <= maximum + ContractTolerance, walking
                ? "relative signed walking hip flexion must be -20..20 degrees"
                : "relative forward hip flexion must be 0..135 degrees");
        if (Math.Abs(relativeDegrees) <= ContractTolerance) relativeDegrees = 0;

        // Retain the signed direction. Negative hip angles tilt the same bisector
        // the other way; neither abs(angle) nor swapping retained sides is valid.
        var normal = new Vector3(0, torsoUp.Y - upperDown.Y, torsoUp.Z - upperDown.Z).Normalized();
        Require(Finite(normal) && normal.LengthSquared() > .99f, "hip bisector plane is undefined");
        return new(hip, normal, relativeDegrees, keepPositive);
    }

    private static (BodyPiece Piece, HipPiecePartition Metadata) PartitionPiece(BodyPiece piece,
        HipPartitionPlane plane, Dictionary<CutEdge, Vector3> sharedEdges)
    {
        double sign = plane.KeepPositive ? 1 : -1;
        bool cuts = plane.RelativeHipDegrees != 0 && piece.VerticesPixels.Any(p =>
            sign * Distance(p, plane.OriginPixels, plane.Normal) < -PlaneTolerance);
        if (!cuts) return (piece, Unchanged(piece));
        Require(piece.VerticesPixels.Any(p => sign * Distance(p, plane.OriginPixels, plane.Normal) > PlaneTolerance),
            $"partition would remove all of {piece.Name}");
        if (piece.Name is "LeftUpperLeg" or "RightUpperLeg")
            RequireOpenKneeBoundaryKept(piece, plane.OriginPixels, plane.Normal);
        return ClipPiece(piece, plane.OriginPixels, plane.Normal, plane.KeepPositive, sharedEdges);
    }

    private static (BodyPiece Piece, HipPiecePartition Metadata) ClipPiece(BodyPiece source,
        Vector3 origin, Vector3 normal, bool keepPositive, Dictionary<CutEdge, Vector3> sharedEdges)
    {
        double sign = keepPositive ? 1 : -1;
        var output = new PieceBuilder();
        var boundary = new List<Vector3>();
        Vector2? capUv = null;
        int? capUvTriangle = null;
        Vector3? capUvPoint = null;

        for (int triangle = 0; triangle < source.TriangleIndices.Count / 3; triangle++)
        {
            var input = new List<Corner>(3);
            for (int corner = 0; corner < 3; corner++)
            {
                int index = source.TriangleIndices[triangle * 3 + corner];
                input.Add(new(source.VerticesPixels[index], source.Normals[index], source.Uvs[index]));
            }
            var polygon = new List<Corner>(4);
            var previous = input[^1];
            bool previousInside = sign * Distance(previous.Position, origin, normal) >= -PlaneTolerance;
            foreach (var current in input)
            {
                double currentDistance = sign * Distance(current.Position, origin, normal);
                bool currentInside = currentDistance >= -PlaneTolerance;
                if (previousInside != currentInside)
                {
                    polygon.Add(OnEdge(previous, current));
                }
                if (currentInside)
                    polygon.Add(Math.Abs(currentDistance) <= PlaneTolerance ? OnPlane(current) : current);
                previous = current;
                previousInside = currentInside;
            }
            RemoveAdjacentDuplicates(polygon);
            foreach (var corner in polygon)
                if (Math.Abs(Distance(corner.Position, origin, normal)) <= PlaneTolerance)
                    AddUnique(boundary, corner.Position);

            if (capUv is null && polygon.Count >= 3 &&
                input.Any(p => sign * Distance(p.Position, origin, normal) < -PlaneTolerance))
            {
                var onCut = polygon.Where(p => Math.Abs(Distance(p.Position, origin, normal)) <= PlaneTolerance).ToArray();
                var inner = polygon.OrderByDescending(p => sign * Distance(p.Position, origin, normal)).First();
                double innerDistance = sign * Distance(inner.Position, origin, normal);
                if (onCut.Length >= 2 && innerDistance > PlaneTolerance &&
                    onCut[0].Position.DistanceTo(onCut[^1].Position) > MergeTolerance)
                {
                    var midpoint = Interpolate(onCut[0], onCut[^1], .5);
                    var sample = Interpolate(midpoint, inner, Math.Min(.25, CapSampleInsetPixels / innerDistance));
                    // Sample one adjacent source texel, never an average over atlas regions.
                    capUv = new Vector2((Mathf.Floor(sample.Uv.X * 64) + .5f) / 64,
                        (Mathf.Floor(sample.Uv.Y * 64) + .5f) / 64);
                    Require(capUv.Value.X > 0 && capUv.Value.X < 1 && capUv.Value.Y > 0 && capUv.Value.Y < 1,
                        $"{source.Name} cap sample would leave the 64x64 atlas");
                    capUvTriangle = triangle;
                    capUvPoint = sample.Position;
                }
            }
            for (int i = 1; i + 1 < polygon.Count; i++)
                output.AddTriangle(polygon[0], polygon[i], polygon[i + 1], triangle, false);
        }

        Require(boundary.Count >= 3, $"{source.Name} has no usable cut boundary");
        var capTextureUv = capUv ?? throw new InvalidOperationException($"HIP_PARTITION: {source.Name} has no adjacent source texel");
        var centre = boundary.Aggregate(Vector3.Zero, (sum, p) => sum + p) / boundary.Count;
        centre -= normal * (float)Distance(centre, origin, normal);
        // Preserve the old YZ-plane ordering, while also supporting the X-normal
        // torso split. Both axes must lie in the actual cutting plane.
        var axisU = Math.Abs(normal.X) < .9f ? Vector3.Right : Vector3.Up;
        axisU = (axisU - normal * axisU.Dot(normal)).Normalized();
        var axisV = normal.Cross(axisU).Normalized();
        // Retain every collinear boundary sample introduced by the source triangle
        // edges. A corner-only convex hull here would create T-junctions at the cap.
        var ordered = boundary.OrderBy(p => Math.Atan2((p - centre).Dot(axisV), (p - centre).Dot(axisU))).ToArray();
        var outward = keepPositive ? -normal : normal;
        var capCentre = new Corner(centre, outward, capTextureUv);
        for (int i = 0; i < ordered.Length; i++)
        {
            var a = new Corner(ordered[i], outward, capTextureUv);
            var b = new Corner(ordered[(i + 1) % ordered.Length], outward, capTextureUv);
            // Ordered ring has +normal winding. Godot uses clockwise triangles.
            if (keepPositive) output.AddTriangle(capCentre, a, b, -1, true);
            else output.AddTriangle(capCentre, b, a, -1, true);
        }
        Require(output.CapTriangles.Count(p => p) == ordered.Length,
            $"{source.Name} cut boundary produced a collapsed cap triangle");
        var piece = output.ToPiece(source.Name, source.ParentName);
        var info = new HipPiecePartition(true, output.Sources.AsReadOnly(), output.CapVertices.AsReadOnly(),
            output.CapTriangles.AsReadOnly(), Array.AsReadOnly(ordered), capUv, capUvTriangle, capUvPoint)
        { GeneratorDiagnostics = output.Diagnostics.Count == 0 ? null : output.Diagnostics.AsReadOnly() };
        return (piece, info);

        Corner OnPlane(Corner point)
        {
            var projected = point.Position - normal * (float)Distance(point.Position, origin, normal);
            return point with { Position = projected };
        }

        Corner OnEdge(Corner first, Corner second)
        {
            // Canonical endpoint order also makes opposite triangle traversals
            // calculate the same interpolation. A tolerance-based position key
            // can move an X=0 face onto another face's nearby diagonal cut point.
            if (ComparePosition(first.Position, second.Position) > 0) (first, second) = (second, first);
            var edge = new CutEdge(first.Position, second.Position);
            double a = Distance(first.Position, origin, normal), b = Distance(second.Position, origin, normal);
            // Classification allows round-off at the plane. Clamp only the
            // resulting edge interpolation to its actual source segment.
            var point = Interpolate(first, second, Math.Clamp(a / (a - b), 0, 1));
            if (!sharedEdges.TryGetValue(edge, out var position))
            {
                position = OnPlane(point).Position;
                sharedEdges.Add(edge, position);
            }
            return point with { Position = position };
        }
    }

    // Upper-leg pieces intentionally have one open knee ring. The hip cut may
    // not consume that ring or silently make a new closure across the knee.
    private static void RequireOpenKneeBoundaryKept(BodyPiece piece, Vector3 origin, Vector3 normal)
    {
        var welded = new List<Vector3>();
        var vertexIds = new int[piece.VerticesPixels.Count];
        for (int i = 0; i < piece.VerticesPixels.Count; i++)
        {
            var point = piece.VerticesPixels[i];
            int match = welded.FindIndex(p => p.DistanceTo(point) <= MergeTolerance);
            if (match < 0) { match = welded.Count; welded.Add(point); }
            vertexIds[i] = match;
        }
        var edges = new Dictionary<(int A, int B), int>();
        for (int i = 0; i < piece.TriangleIndices.Count; i += 3)
        for (int c = 0; c < 3; c++)
        {
            int a = vertexIds[piece.TriangleIndices[i + c]], b = vertexIds[piece.TriangleIndices[i + (c + 1) % 3]];
            var edge = a < b ? (a, b) : (b, a);
            edges[edge] = edges.GetValueOrDefault(edge) + 1;
        }
        var open = edges.Where(pair => pair.Value == 1).SelectMany(pair => new[] { pair.Key.A, pair.Key.B }).Distinct().ToArray();
        Require(open.Length >= 4, $"{piece.Name} is missing its original open knee ring");
        Require(open.All(i => Distance(welded[i], origin, normal) < -PlaneTolerance),
            $"{piece.Name} hip cut reaches the original knee boundary");
    }

    private static HipPiecePartition Unchanged(BodyPiece piece) => new(false,
        Array.AsReadOnly(Enumerable.Range(0, piece.TriangleIndices.Count / 3).ToArray()),
        Array.AsReadOnly(new bool[piece.VerticesPixels.Count]),
        Array.AsReadOnly(new bool[piece.TriangleIndices.Count / 3]), Array.Empty<Vector3>(), null, null, null);

    private static void ValidatePiece(BodyPiece piece)
    {
        Require(piece.VerticesPixels.Count > 0 && piece.Normals.Count == piece.VerticesPixels.Count &&
            piece.Uvs.Count == piece.VerticesPixels.Count && piece.TriangleIndices.Count > 0 &&
            piece.TriangleIndices.Count % 3 == 0, $"{piece.Name} has inconsistent vertex attributes");
        Require(piece.VerticesPixels.All(Finite) && piece.Normals.All(n => Finite(n) && n.LengthSquared() > .5f) &&
            piece.Uvs.All(uv => float.IsFinite(uv.X) && float.IsFinite(uv.Y)), $"{piece.Name} has non-finite attributes");
        Require(piece.TriangleIndices.All(i => i >= 0 && i < piece.VerticesPixels.Count),
            $"{piece.Name} has out-of-range triangle indices");
    }

    private static Corner Interpolate(Corner a, Corner b, double fraction)
    {
        float t = (float)fraction;
        return new(a.Position.Lerp(b.Position, t), a.Normal.Lerp(b.Normal, t).Normalized(), a.Uv.Lerp(b.Uv, t));
    }

    private static void RemoveAdjacentDuplicates(List<Corner> polygon)
    {
        // Canonical source-edge intersections already share exact coordinates.
        // Distinct nearby intersections can bound a real narrow face: choosing a
        // different representative in each source triangle tears that face open.
        for (int i = polygon.Count - 1; i >= 0 && polygon.Count > 1; i--)
            if (polygon[i].Position == polygon[(i + 1) % polygon.Count].Position)
                polygon.RemoveAt(i);
    }

    private static void AddUnique(List<Vector3> points, Vector3 point)
    {
        // The cap must retain precisely the same boundary points as its source
        // faces, including distinct points closer than the accuracy tolerance.
        if (!points.Contains(point)) points.Add(point);
    }

    private static double Distance(Vector3 point, Vector3 origin, Vector3 normal) =>
        ((double)point.X - origin.X) * normal.X + ((double)point.Y - origin.Y) * normal.Y +
        ((double)point.Z - origin.Z) * normal.Z;
    private static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
    private static string PointText(Vector3 p) => FormattableString.Invariant($"({p.X:R},{p.Y:R},{p.Z:R})");
    private static int ComparePosition(Vector3 a, Vector3 b)
    {
        int x = a.X.CompareTo(b.X); if (x != 0) return x;
        int y = a.Y.CompareTo(b.Y); return y != 0 ? y : a.Z.CompareTo(b.Z);
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("HIP_PARTITION: " + message);
    }
    private readonly record struct Corner(Vector3 Position, Vector3 Normal, Vector2 Uv);
    private readonly record struct CutEdge(Vector3 First, Vector3 Second);

    private sealed class PieceBuilder
    {
        private readonly List<Vector3> _vertices = [];
        private readonly List<Vector3> _normals = [];
        private readonly List<Vector2> _uvs = [];
        private readonly List<int> _indices = [];
        public List<int> Sources { get; } = [];
        public List<bool> CapVertices { get; } = [];
        public List<bool> CapTriangles { get; } = [];
        public List<string> Diagnostics { get; } = [];

        public void AddTriangle(Corner a, Corner b, Corner c, int source, bool cap)
        {
            double crossSquared = (b.Position - a.Position).Cross(c.Position - a.Position).LengthSquared();
            if (crossSquared <= 1e-16f)
            {
                Diagnostics.Add(FormattableString.Invariant($"Triangle filtered: sourceTriangle={source}, isCap={cap}, crossSquared={crossSquared:R}px^4, a={PointText(a.Position)}, b={PointText(b.Position)}, c={PointText(c.Position)}"));
                return;
            }
            int start = _vertices.Count;
            foreach (var point in new[] { a, b, c })
            {
                _vertices.Add(point.Position);
                _normals.Add(point.Normal);
                _uvs.Add(point.Uv);
                CapVertices.Add(cap);
            }
            _indices.AddRange([start, start + 1, start + 2]);
            Sources.Add(source);
            CapTriangles.Add(cap);
        }

        public BodyPiece ToPiece(string name, string parent) => new(name, parent, _vertices.AsReadOnly(),
            _indices.AsReadOnly(), _normals.AsReadOnly(), _uvs.AsReadOnly());
    }
}
