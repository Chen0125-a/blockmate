using Godot;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace DesktopPet.Rendering;

// Both the host probe and rigid character supply their own visible silhouette.
internal interface IDesktopView : IDisposable
{
    bool Rotating { get; set; }
    void Step(double delta);
    Point[][] Project(Size clientSize, Vector2 viewportSize);
    void Flash(Vector2 position);
}
