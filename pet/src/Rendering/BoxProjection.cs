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
        foreach (var mesh in meshes.Where(m => m.IsVisibleInTree()))
        {
            if(FullTorsoGeometry.FromMesh(mesh.Mesh) is {} surface){
                result.Add(surface.Project(camera,mesh.GlobalTransform,clientSize,viewportSize));
                continue;
            }
            var bounds = mesh.Mesh.GetAabb();
            var corners = new List<Point>();
            for (var i = 0; i < 8; i++)
            {
                var screen = camera.UnprojectPosition(mesh.GlobalTransform * bounds.GetEndpoint(i));
                corners.Add(new Point((int)Math.Round(screen.X * clientSize.Width / viewportSize.X),
                    (int)Math.Round(screen.Y * clientSize.Height / viewportSize.Y)));
            }
            result.Add(PolygonHull.Build(corners));
        }
        return result.ToArray();
    }
}
