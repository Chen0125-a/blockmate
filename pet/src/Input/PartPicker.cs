using Godot;

namespace DesktopPet.Input;

// These coordinates describe visible geometry, not a rigid body or a mass COM.
internal readonly record struct PartHit(string PartId, Vector3 MeshLocalPoint, Vector3 PivotLocalPoint,
    Vector3 ScenePoint, Vector3 SceneNormal, Vector3 SceneGeometricCenter);

internal readonly record struct PointerCoordinates(Vector2 Viewport, Vector2 Client, Vector2 Screen)
{
    public static PointerCoordinates FromViewport(Vector2 point, System.Drawing.Rectangle clientBounds, Vector2 viewportSize)
    {
        if (!point.IsFinite() || !viewportSize.IsFinite() || viewportSize.X <= 0 || viewportSize.Y <= 0
            || clientBounds.Width <= 0 || clientBounds.Height <= 0)
            throw new ArgumentException("Pointer mapping requires finite coordinates and nonempty client/viewport sizes.");
        // Godot input is already in viewport units. Native client pixels need this
        // ratio only; applying Windows DPI again would double-scale the pointer.
        var client = point * new Vector2(clientBounds.Width / viewportSize.X, clientBounds.Height / viewportSize.Y);
        return new(point, client, client + new Vector2(clientBounds.Left, clientBounds.Top));
    }
}

internal static class PartPicker
{
    public static PartHit? Pick(Camera3D camera, IEnumerable<MeshInstance3D> parts, Vector2 point)
    {
        if (!point.IsFinite()) return null;
        var origin = camera.ProjectRayOrigin(point);
        var direction = camera.ProjectRayNormal(point);
        PartHit? hit = null;
        var nearest = float.PositiveInfinity;
        foreach (var mesh in parts)
        {
            if (!mesh.IsVisibleInTree() || (mesh.Layers & camera.CullMask) == 0) continue;
            var transform = mesh.GlobalTransform;
            var inverse = transform.AffineInverse();
            var bounds = mesh.Mesh.GetAabb();
            // Only opaque cuboids are supported. Their local AABB IS the surface,
            // unlike an enclosing world-axis box or a future irregular/alpha mesh.
            var localOrigin = inverse * origin;
            var localDirection = inverse.Basis * direction;
            if (!Intersect(bounds, localOrigin, localDirection, out var distance, out var localNormal)
                || distance >= nearest) continue;
            if(DesktopPet.Rendering.FullTorsoGeometry.FromMesh(mesh.Mesh) is {} surface &&
                (!surface.Intersect(localOrigin,localDirection,out distance,out localNormal) || distance>=nearest)) continue;
            var localPoint = localOrigin + localDirection * distance;
            var scenePoint = transform * localPoint;
            if (!camera.IsPositionInFrustum(scenePoint)) continue;
            nearest = distance;
            hit = new PartHit(mesh.GetParent().Name, localPoint, mesh.Transform * localPoint, scenePoint,
                (inverse.Basis.Transposed() * localNormal).Normalized(), transform * bounds.GetCenter());
        }
        return hit;
    }

    // Slab intersection retains the ray parameter across every local transform.
    // Normalizing each local direction separately would corrupt nearest-hit order.
    private static bool Intersect(Aabb box, Vector3 origin, Vector3 direction, out float distance, out Vector3 normal)
    {
        var enter = float.NegativeInfinity;
        var leave = float.PositiveInfinity;
        var entryNormal = Vector3.Zero;
        var exitNormal = Vector3.Zero;
        distance = 0; normal = Vector3.Zero;
        if (!origin.IsFinite() || !direction.IsFinite() || direction.LengthSquared() < 1e-12f) return false;
        for (var axis = 0; axis < 3; axis++)
        {
            var min = box.Position[axis]; var max = box.End[axis];
            if (Math.Abs(direction[axis]) < 1e-8f)
            {
                if (origin[axis] < min || origin[axis] > max) return false;
                continue;
            }
            var a = (min - origin[axis]) / direction[axis];
            var b = (max - origin[axis]) / direction[axis];
            var aNormal = Vector3.Zero; aNormal[axis] = -1;
            var bNormal = Vector3.Zero; bNormal[axis] = 1;
            if (a > b) { (a,b) = (b,a); (aNormal,bNormal) = (bNormal,aNormal); }
            if (a > enter) { enter = a; entryNormal = aNormal; }
            if (b < leave) { leave = b; exitNormal = bNormal; }
            if (enter > leave) return false;
        }
        if (leave < 0) return false;
        distance = enter >= 0 ? enter : leave;
        normal = enter >= 0 ? entryNormal : exitNormal;
        return float.IsFinite(distance);
    }
}
