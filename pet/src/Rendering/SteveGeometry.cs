using Godot;

namespace DesktopPet.Rendering;

internal readonly record struct StevePartGeometry(string Name, Vector3 PivotPixels, Vector3 CenterPixels,
    int Width, int Height, int Depth, int AtlasX, int AtlasY)
{
    public Vector3 Pivot => PivotPixels * SteveGeometry.Unit;
    public Vector3 CenterOffset => CenterPixels * SteveGeometry.Unit;
    public Vector3 RestCenter => Pivot + CenterOffset;
    public Vector3 Size => new Vector3(Width, Height, Depth) * SteveGeometry.Unit;
}

// One skin and six boxes shared by the animated and solver-owned views. Physics
// uses a box's center as its body origin; the animation view retains its pivot.
internal static class SteveGeometry
{
    public const float Unit = 1f / 16f;
    public static IReadOnlyList<StevePartGeometry> Parts { get; } = Array.AsReadOnly<StevePartGeometry>(
    [
        new("Head", new(0,24,0), new(0,4,0), 8,8,8, 0,0),
        new("Torso", new(0,24,0), new(0,-6,0), 8,12,4, 16,16),
        new("LeftArm", new(6,24,0), new(0,-6,0), 4,12,4, 32,48),
        new("RightArm", new(-6,24,0), new(0,-6,0), 4,12,4, 40,16),
        new("LeftLeg", new(2,12,0), new(0,-6,0), 4,12,4, 16,48),
        new("RightLeg", new(-2,12,0), new(0,-6,0), 4,12,4, 0,16)
    ]);

    public static StandardMaterial3D CreateMaterial(Texture2D? previewTexture = null)
    {
        // ResourceLoader follows the imported texture remap in both editor and PCK.
        var texture = previewTexture ?? GD.Load<Texture2D>("res://assets/steve/skin.png");
        if (texture == null || texture.GetWidth() is not (64 or 128) || texture.GetHeight() != texture.GetWidth())
            throw new InvalidOperationException("The 64x64 character skin could not be loaded.");
        return new StandardMaterial3D
        {
            AlbedoTexture = texture,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
            TextureRepeat = false,
            Roughness = 1,
            Metallic = 0,
            Transparency = BaseMaterial3D.TransparencyEnum.Disabled
        };
    }

    public static MeshInstance3D CreateMesh(StevePartGeometry part, StandardMaterial3D material) => new()
    {
        Name = part.Name + "Mesh",
        Mesh = SkinBox(part.Width, part.Height, part.Depth, part.AtlasX, part.AtlasY),
        MaterialOverride = material,
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
    };

    private static ArrayMesh SkinBox(int width, int height, int depth, int ox, int oy)
    {
        var vertices = new List<Vector3>(24);
        var normals = new List<Vector3>(24);
        var uvs = new List<Vector2>(24);
        var indices = new List<int>(36);
        var half = new Vector3(width, height, depth) * (Unit / 2);

        // The skin atlas has a top/bottom row and right/front/left/back strip.
        // Each face is clockwise when viewed from outside, as Godot requires.
        Face(Vector3.Back * half.Z, Vector3.Right, Vector3.Up, width, height,
            new Rect2I(ox + depth, oy + depth, width, height)); // +Z front
        Face(Vector3.Forward * half.Z, Vector3.Left, Vector3.Up, width, height,
            new Rect2I(ox + depth * 2 + width, oy + depth, width, height));
        Face(Vector3.Left * half.X, Vector3.Back, Vector3.Up, depth, height,
            new Rect2I(ox, oy + depth, depth, height));
        Face(Vector3.Right * half.X, Vector3.Forward, Vector3.Up, depth, height,
            new Rect2I(ox + depth + width, oy + depth, depth, height));
        Face(Vector3.Up * half.Y, Vector3.Right, Vector3.Forward, width, depth,
            new Rect2I(ox + depth, oy, width, depth));
        Face(Vector3.Down * half.Y, Vector3.Right, Vector3.Back, width, depth,
            new Rect2I(ox + depth + width, oy, width, depth));

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var result = new ArrayMesh();
        result.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return result;

        void Face(Vector3 center, Vector3 right, Vector3 up, int pixelWidth, int pixelHeight, Rect2I rect)
        {
            var start = vertices.Count;
            var horizontal = right * (pixelWidth * Unit / 2);
            var vertical = up * (pixelHeight * Unit / 2);
            var normal = right.Cross(up);
            vertices.AddRange([center - horizontal + vertical, center + horizontal + vertical,
                center + horizontal - vertical, center - horizontal - vertical]);
            normals.AddRange([normal, normal, normal, normal]);
            var uv0 = (Vector2)rect.Position / 64f;
            var uv1 = (Vector2)rect.End / 64f;
            uvs.AddRange([uv0, new(uv1.X, uv0.Y), uv1, new(uv0.X, uv1.Y)]);
            indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
        }
    }
}
