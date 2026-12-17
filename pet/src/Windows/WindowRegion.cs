using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace DesktopPet.Windows;

public readonly record struct RegionSnapshot(Size ClientSize, Point ClientOffset, uint Dpi, int ActualDpiAwareness, long ApplyCount, int PolygonCount, bool HasRegion);

public sealed class WindowRegion : IDisposable
{
    private readonly nint _hwnd;
    private readonly uint _thread;
    private bool _disposed;
    private IReadOnlyList<Point[]>? _lastPolygons;
    private Point _lastOffset;
    public RegionSnapshot Snapshot { get; private set; }

    public WindowRegion(nint hwnd)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Window regions require Windows.");
        _hwnd = hwnd;
        _thread = Native.GetWindowThreadProcessId(hwnd, out var process);
        if (_thread == 0) throw Error("GetWindowThreadProcessId", 1400);
        if (process != (uint)Environment.ProcessId) throw new InvalidOperationException("HWND must belong to this process.");
        Validate();
        Snapshot = Inspect();
    }

    // Input vertices are ordered convex polygons in actual client pixels, not DIPs.
    public void Apply(IReadOnlyList<Point[]> polygons)
    {
        ArgumentNullException.ThrowIfNull(polygons);
        Validate();
        var next = Inspect();
        if (_lastPolygons != null && _lastOffset == next.ClientOffset && SamePolygons(_lastPolygons, polygons)) return;
        var aggregate = Native.CreateRectRgn(0, 0, 0, 0);
        if (aggregate == 0) throw Error("CreateRectRgn");
        var count = 0;
        try
        {
            foreach (var polygon in polygons)
            {
                ArgumentNullException.ThrowIfNull(polygon);
                if (polygon.Length < 3) continue;
                var points = new NativePoint[polygon.Length];
                for (var i = 0; i < polygon.Length; i++)
                {
                    var x = checked(polygon[i].X + next.ClientOffset.X);
                    var y = checked(polygon[i].Y + next.ClientOffset.Y);
                    if (x < -67108864 || x > 67108863 || y < -67108864 || y > 67108863)
                        throw new ArgumentOutOfRangeException(nameof(polygons), "GDI region coordinates must fit signed 27 bits.");
                    points[i] = new NativePoint { X = x, Y = y };
                }
                var part = Native.CreatePolygonRgn(points, points.Length, 2); // WINDING also supports the garment mesh silhouette.
                if (part == 0) throw Error("CreatePolygonRgn");
                try
                {
                    if (Native.CombineRgn(aggregate, aggregate, part, 2) == 0) throw Error("CombineRgn"); // RGN_OR
                }
                finally { Delete(part); }
                count++;
            }
            // Success transfers ownership. Never delete, inspect or reuse aggregate afterwards.
            if (Native.SetWindowRgn(_hwnd, aggregate, true) == 0) throw Error("SetWindowRgn");
            aggregate = 0;
            _lastPolygons = polygons; // Host projections are immutable once returned.
            _lastOffset = next.ClientOffset;
            Snapshot = next with { ApplyCount = next.ApplyCount + 1, PolygonCount = count, HasRegion = true };
        }
        finally { if (aggregate != 0) Delete(aggregate); }
    }

    // NULL removes clipping. Apply([]) instead installs a genuinely empty region.
    public RegionSnapshot Refresh()
    {
        Validate();
        Snapshot = Inspect();
        return Snapshot;
    }

    private static bool SamePolygons(IReadOnlyList<Point[]> a, IReadOnlyList<Point[]> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!a[i].AsSpan().SequenceEqual(b[i])) return false;
        return true;
    }

    public void Clear()
    {
        Validate();
        if (Native.SetWindowRgn(_hwnd, 0, true) == 0) throw Error("SetWindowRgn(clear)");
        _lastPolygons = null;
        Snapshot = Snapshot with { PolygonCount = 0, HasRegion = false };
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (Native.GetCurrentThreadId() != _thread) throw new InvalidOperationException("Dispose must run on the HWND thread.");
        if (Native.IsWindow(_hwnd) && Snapshot.HasRegion) Clear();
        Snapshot = Snapshot with { PolygonCount = 0, HasRegion = false };
        _disposed = true;
    }

    private void Validate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Native.GetCurrentThreadId() != _thread) throw new InvalidOperationException("Window region changes must run on the HWND thread.");
        if (!Native.IsWindow(_hwnd)) throw new Win32Exception(1400, "The HWND no longer exists.");
    }

    private RegionSnapshot Inspect()
    {
        if (!Native.GetClientRect(_hwnd, out var client)) throw Error("GetClientRect");
        if (!Native.GetWindowRect(_hwnd, out var window)) throw Error("GetWindowRect");
        var origin = new NativePoint();
        if (!Native.ClientToScreen(_hwnd, ref origin)) throw Error("ClientToScreen");
        var dpi = Native.GetDpiForWindow(_hwnd);
        if (dpi == 0) throw Error("GetDpiForWindow", 1400);
        var context = Native.GetWindowDpiAwarenessContext(_hwnd);
        if (context == 0) throw Error("GetWindowDpiAwarenessContext", 1400);
        var awareness = Native.GetAwarenessFromDpiAwarenessContext(context);
        if (awareness < 0) throw Error("GetAwarenessFromDpiAwarenessContext");
        return Snapshot with
        {
            ClientSize = new Size(client.Right - client.Left, client.Bottom - client.Top),
            ClientOffset = new Point(origin.X - window.Left, origin.Y - window.Top),
            Dpi = dpi, ActualDpiAwareness = awareness
        };
    }

    private static void Delete(nint region)
    {
        if (!Native.DeleteObject(region)) throw Error("DeleteObject(HRGN)");
    }

    private static Win32Exception Error(string operation, int fallback = 31)
    {
        // Some GDI APIs document only a failure return; zero last-error is not success.
        var error = Marshal.GetLastPInvokeError();
        return new Win32Exception(error == 0 ? fallback : error, $"{operation} failed.");
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    private static class Native
    {
        [DllImport("user32.dll", SetLastError = true)] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
        [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindow(nint hwnd);
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetClientRect(nint hwnd, out NativeRect rect);
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ClientToScreen(nint hwnd, ref NativePoint point);
        [DllImport("user32.dll", SetLastError = true)] internal static extern uint GetDpiForWindow(nint hwnd);
        [DllImport("user32.dll", SetLastError = true)] internal static extern nint GetWindowDpiAwarenessContext(nint hwnd);
        [DllImport("user32.dll", SetLastError = true)] internal static extern int GetAwarenessFromDpiAwarenessContext(nint context);
        [DllImport("gdi32.dll", SetLastError = true)] internal static extern nint CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("gdi32.dll", SetLastError = true)] internal static extern nint CreatePolygonRgn([In] NativePoint[] points, int count, int mode);
        [DllImport("gdi32.dll", SetLastError = true)] internal static extern int CombineRgn(nint destination, nint first, nint second, int mode);
        [DllImport("gdi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool DeleteObject(nint value);
        [DllImport("user32.dll", SetLastError = true)] internal static extern int SetWindowRgn(nint hwnd, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
    }
}

public static class PolygonHull
{
    // An ordered convex hull of projected box vertices; degenerate input has no area.
    // Eight projected corners only. Sort in the caller's stack buffer and
    // persist just the finished hull, which WindowRegion retains for comparison.
    internal static Point[] BuildBox(Span<Point> points)
    {
        if (points.Length != 8) throw new ArgumentException("Expected eight box corners.");
        points.Sort(static (a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        Span<Point> hull = stackalloc Point[16];
        int count = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            int start = count;
            for (int j = 0; j < points.Length; j++)
            {
                Point point = points[pass == 0 ? j : points.Length - 1 - j];
                if (count > start && hull[count - 1] == point) continue;
                while (count >= start + 2 && Cross(hull[count - 2], hull[count - 1], point) <= 0)
                    count--;
                hull[count++] = point;
            }
            count--;
        }
        return count < 3 ? [] : hull[..count].ToArray();
    }

    public static Point[] Build(IReadOnlyList<Point> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        if (sorted.Length < 3) return [];
        var hull = new List<Point>(sorted.Length * 2);
        foreach (var point in sorted)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], point) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(point);
        }
        var lowerEnd = hull.Count;
        for (var i = sorted.Length - 2; i >= 0; i--)
        {
            while (hull.Count > lowerEnd && Cross(hull[^2], hull[^1], sorted[i]) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(sorted[i]);
        }
        hull.RemoveAt(hull.Count - 1);
        return hull.Count < 3 ? [] : hull.ToArray();
    }

    private static Int128 Cross(Point origin, Point a, Point b) =>
        ((Int128)a.X - origin.X) * ((Int128)b.Y - origin.Y) - ((Int128)a.Y - origin.Y) * ((Int128)b.X - origin.X);
}
