using Godot;
using Size = System.Drawing.Size;

namespace DesktopPet.Input;

// Frozen start-of-gesture scene frame, not the live camera frame after a window
// move. Pointer motion is screen-relative; desktop translation adds no velocity.
internal sealed class ScreenSceneMap
{
    private readonly Vector2 _screenOrigin;
    private readonly Vector3 _sceneOrigin, _perPixelX, _perPixelY;
    private ScreenSceneMap(Vector2 screenOrigin, Vector3 sceneOrigin, Vector3 perPixelX, Vector3 perPixelY)
    { _screenOrigin = screenOrigin; _sceneOrigin = sceneOrigin; _perPixelX = perPixelX; _perPixelY = perPixelY; }

    public static ScreenSceneMap Capture(Camera3D camera, GrabAnchor anchor, Size clientSize, Vector2 viewportSize)
    {
        if (camera.Projection != Camera3D.ProjectionType.Orthogonal)
            throw new NotSupportedException("Trajectory mapping currently requires the orthogonal character camera.");
        if (clientSize.Width <= 0 || clientSize.Height <= 0 || !viewportSize.IsFinite()
            || viewportSize.X <= 0 || viewportSize.Y <= 0 || !anchor.PressPoint.Viewport.IsFinite()
            || !anchor.PressPoint.Screen.IsFinite() || !anchor.Hit.ScenePoint.IsFinite())
            throw new ArgumentException("Trajectory mapping needs finite coordinates and positive client/viewport sizes.");
        var v = anchor.PressPoint.Viewport;
        var origin = camera.ProjectRayOrigin(v);
        var dx = camera.ProjectRayOrigin(v + new Vector2(viewportSize.X / clientSize.Width, 0)) - origin;
        var dy = camera.ProjectRayOrigin(v + new Vector2(0, viewportSize.Y / clientSize.Height)) - origin;
        if (!dx.IsFinite() || !dy.IsFinite() || dx.LengthSquared() <= 0 || dy.LengthSquared() <= 0)
            throw new InvalidOperationException("Character camera produced an invalid trajectory scale.");
        return new(anchor.PressPoint.Screen, anchor.Hit.ScenePoint, dx, dy);
    }

    public Vector3 MapScreen(Vector2 screenPoint) => _sceneOrigin + MapVelocity(screenPoint - _screenOrigin);
    public Vector3 MapVelocity(Vector2 pixelsPerSecond) => _perPixelX*pixelsPerSecond.X + _perPixelY*pixelsPerSecond.Y;
}
