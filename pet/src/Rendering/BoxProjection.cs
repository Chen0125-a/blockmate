using DesktopPet.Windows;
using Godot;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace DesktopPet.Rendering;

internal static class BoxProjection
{
    // All current meshes are opaque rigid cuboids. Transparent skins or other
    // shapes would require a different silhouette, not an enclosing rectangle.
    public static Point[][] Project(Camera3D camera, IEnumerable<MeshInstance3D> meshes,
        Size clientSize, Vector2 viewportSize)
    {
        if (viewportSize.X <= 0 || viewportSize.Y <= 0) throw new InvalidOperationException("Viewport is empty.");
        var result = new List<Point[]>();
        Span<Point> corners = stackalloc Point[8];
        foreach (var mesh in meshes)
        {
            if (!mesh.IsVisibleInTree()) continue;
            var shape = mesh.Mesh;
            var transform = mesh.GlobalTransform;
            if(FullTorsoGeometry.FromMesh(shape) is {} surface){
                result.Add(surface.Project(camera,transform,clientSize,viewportSize));
                continue;
            }
            var bounds = shape.GetAabb();
            for (var i = 0; i < 8; i++)
            {
                var screen = camera.UnprojectPosition(transform * bounds.GetEndpoint(i));
                corners[i] = new Point((int)Math.Round(screen.X * clientSize.Width / viewportSize.X),
                    (int)Math.Round(screen.Y * clientSize.Height / viewportSize.Y));
            }
            result.Add(PolygonHull.BuildBox(corners));
        }
        return result.ToArray();
    }
}
