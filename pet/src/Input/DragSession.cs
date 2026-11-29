using System.Drawing;

namespace DesktopPet.Input;

public sealed class DragSession
{
    private readonly int _threshold;
    private Point _startCursor;
    private Point _startOrigin;
    private bool _moving;
    public bool Active { get; private set; }

    public DragSession(int threshold)
    {
        if (threshold < 0) throw new ArgumentOutOfRangeException(nameof(threshold));
        _threshold = threshold;
    }

    public void Begin(Point cursor, Point clientOrigin)
    {
        if (Active) throw new InvalidOperationException("A drag is already active.");
        _startCursor = cursor;
        _startOrigin = clientOrigin;
        _moving = false;
        Active = true;
    }

    // Use the original screen-space anchor: accumulating per-frame deltas drifts
    // when Windows clamps the window at the work-area boundary.
    public Point? Move(Point cursor)
    {
        if (!Active) return null;
        var dx = checked(cursor.X - _startCursor.X);
        var dy = checked(cursor.Y - _startCursor.Y);
        _moving |= Math.Abs((long)dx) >= _threshold || Math.Abs((long)dy) >= _threshold;
        return _moving ? new Point(checked(_startOrigin.X + dx), checked(_startOrigin.Y + dy)) : null;
    }

    public bool End()
    {
        if (!Active) return false;
        Active = false;
        _moving = false;
        return true;
    }
}
