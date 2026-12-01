using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopPet.Windows;

public readonly record struct DesktopSnapshot(long MonitorHandle, Rectangle MonitorBounds, Rectangle WorkArea,
    Rectangle ClientBounds, uint WindowDpi, int ActualDpiAwareness, long ForegroundWindow,
    bool ForegroundFullscreenOnPrimary, bool InputDesktopAvailable, bool SwapMouseButtons);

public sealed class DesktopEnvironment
{
    private readonly nint _hwnd;
    private readonly uint _thread;
    private readonly uint _process;

    public DesktopEnvironment(nint hwnd)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Desktop environment requires Windows.");
        _hwnd = hwnd;
        _thread = Native.GetWindowThreadProcessId(hwnd, out _process);
        if (_thread == 0) throw new Win32Exception(1400, "The HWND does not exist.");
        if (_process != (uint)Environment.ProcessId) throw new InvalidOperationException("HWND must belong to this process.");
        Validate();
    }

    // Coordinates stay in the owning UI thread's Win32 coordinate space. No DPI
    // context is changed here; WindowDpi is effective for this HWND, not a promise
    // of per-monitor or hot-scaling support. Poll this snapshot, not every frame.
    public DesktopSnapshot Read()
    {
        Validate();
        var (monitor, info) = ReadCurrentMonitor();
        var client = ReadClientBounds();
        var dpi = Native.GetDpiForWindow(_hwnd);
        if (dpi == 0) throw new Win32Exception(1400, "GetDpiForWindow failed.");
        var context = Native.GetWindowDpiAwarenessContext(_hwnd);
        var awareness = context == 0 ? -1 : Native.GetAwarenessFromDpiAwarenessContext(context);
        if (awareness < 0) throw new Win32Exception(31, "Could not read the window DPI awareness.");
        var foreground = Native.GetForegroundWindow();
        var bounds = ToRectangle(info.Monitor);
        return new DesktopSnapshot((long)monitor, bounds, ToRectangle(info.Work), client, dpi, awareness,
            (long)foreground, IsFullscreenOnPrimary(foreground, monitor, bounds), IsInputDesktopAvailable(),
            Native.GetSystemMetrics(23) != 0); // SM_SWAPBUTTON
    }

    // Constrain the CLIENT area, allowing the frame to extend beyond it. The
    // borderless probe has zero offset, but framed test windows need this mapping.
    public Point MoveClient(Point desiredClientOrigin)
    {
        Validate();
        var (_, info) = ReadCurrentMonitor();
        var client = ReadClientBounds();
        var position = ClampClientOrigin(desiredClientOrigin, client.Size, ToRectangle(info.Work));
        return MoveClientTo(position, client);
    }

    // Only the supplied client-local horizontal content interval [left, right)
    // must fit. Transparent padding may leave the work area; Y keeps the normal
    // full-client constraint. The caller supplies an envelope for its content.
    public Point MoveClientWithHorizontalContent(Point desiredClientOrigin, int contentLeft, int contentRight)
    {
        Validate();
        var (_, info) = ReadCurrentMonitor();
        var client = ReadClientBounds();
        var position = ClampClientOriginWithHorizontalContent(desiredClientOrigin, client.Size,
            ToRectangle(info.Work), contentLeft, contentRight);
        return MoveClientTo(position, client);
    }

    public void PlaceOnDisplay(Rectangle work)
    {
        Validate();
        var client=ReadClientBounds();
        MoveClientTo(new Point(work.Left+(work.Width-client.Width)/2, work.Bottom-client.Height),client);
    }

    private Point MoveClientTo(Point position, Rectangle client)
    {
        if (position == client.Location) return position;
        if (!Native.GetWindowRect(_hwnd, out var window)) throw Error("GetWindowRect");
        var x = checked(position.X - checked(client.X - window.Left));
        var y = checked(position.Y - checked(client.Y - window.Top));
        const uint flags = 0x0001 | 0x0004 | 0x0010 | 0x0200; // NOSIZE | NOZORDER | NOACTIVATE | NOOWNERZORDER
        if (!Native.SetWindowPos(_hwnd, 0, x, y, 0, 0, flags)) throw Error("SetWindowPos");
        return ReadClientBounds().Location;
    }

    public void SetVisible(bool visible)
    {
        Validate();
        // ShowWindow returns the PREVIOUS visibility, not success. SHOWNA keeps
        // the current position/size; Godot has already performed the initial show.
        Native.ShowWindow(_hwnd, visible ? 8 : 0); // SW_SHOWNA / SW_HIDE
        Validate();
        if (Native.IsWindowVisible(_hwnd) != visible)
            throw new Win32Exception(31, "ShowWindow did not produce the requested visibility.");
    }

    public bool TryGetCursor(out Point point)
    {
        Validate();
        var available = Native.GetCursorPos(out var native);
        point = available ? new Point(native.X, native.Y) : default;
        return available;
    }

    public bool IsPrimaryButtonDown()
    {
        Validate();
        // GetAsyncKeyState reports physical buttons. Its low 'pressed since last
        // call' bit is unreliable; zero can also mean unavailable desktop/access.
        var key = Native.GetSystemMetrics(23) != 0 ? 0x02 : 0x01; // swapped ? VK_RBUTTON : VK_LBUTTON
        return Native.GetAsyncKeyState(key) < 0;
    }

    public static Point ClampClientOrigin(Point desired, Size clientSize, Rectangle workArea)
    {
        if (clientSize.Width <= 0 || clientSize.Height <= 0) throw new ArgumentOutOfRangeException(nameof(clientSize));
        if (workArea.Width <= 0 || workArea.Height <= 0) throw new ArgumentOutOfRangeException(nameof(workArea));
        var right = checked(workArea.X + workArea.Width);
        var bottom = checked(workArea.Y + workArea.Height);
        // An oversized client cannot fit. Align its origin, without silently resizing it.
        var maxX = clientSize.Width >= workArea.Width ? workArea.X : checked(right - clientSize.Width);
        var maxY = clientSize.Height >= workArea.Height ? workArea.Y : checked(bottom - clientSize.Height);
        return new Point(Math.Clamp(desired.X, workArea.X, maxX), Math.Clamp(desired.Y, workArea.Y, maxY));
    }

    public static Point ClampClientOriginWithHorizontalContent(Point desired, Size clientSize,
        Rectangle workArea, int contentLeft, int contentRight)
    {
        if (clientSize.Width <= 0 || clientSize.Height <= 0) throw new ArgumentOutOfRangeException(nameof(clientSize));
        if (workArea.Width <= 0 || workArea.Height <= 0) throw new ArgumentOutOfRangeException(nameof(workArea));
        if (contentLeft < 0 || contentLeft >= clientSize.Width) throw new ArgumentOutOfRangeException(nameof(contentLeft));
        if (contentRight <= contentLeft || contentRight > clientSize.Width) throw new ArgumentOutOfRangeException(nameof(contentRight));
        if (checked(contentRight - contentLeft) > workArea.Width)
            throw new ArgumentException("The horizontal content interval cannot fit in the work area.", nameof(workArea));
        var right = checked(workArea.X + workArea.Width);
        var bottom = checked(workArea.Y + workArea.Height);
        var minX = checked(workArea.X - contentLeft);
        var maxX = checked(right - contentRight);
        var maxY = clientSize.Height >= workArea.Height ? workArea.Y : checked(bottom - clientSize.Height);
        return new Point(Math.Clamp(desired.X, minX, maxX), Math.Clamp(desired.Y, workArea.Y, maxY));
    }

    private void Validate()
    {
        if (Native.GetCurrentThreadId() != _thread) throw new InvalidOperationException("Desktop operations must run on the HWND thread.");
        if (Native.GetWindowThreadProcessId(_hwnd, out var process) != _thread || process != _process)
            throw new Win32Exception(1400, "The owning HWND no longer exists.");
    }

    private (nint Handle, MonitorInfo Info) ReadCurrentMonitor()
    {
        // Follow the pet window, including negative-origin monitors and hot unplug.
        var monitor = Native.MonitorFromWindow(_hwnd, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !Native.GetMonitorInfoW(monitor, ref info))
            throw new Win32Exception(31, "Could not read the current monitor.");
        return (monitor, info);
    }

    private Rectangle ReadClientBounds()
    {
        if (!TryReadClientBounds(_hwnd, out var bounds)) throw Error("Read client bounds");
        return bounds;
    }

    private static bool TryReadClientBounds(nint hwnd, out Rectangle bounds)
    {
        bounds = default;
        if (!Native.GetClientRect(hwnd, out var client)) return false;
        var origin = new NativePoint { X = client.Left, Y = client.Top };
        var end = new NativePoint { X = client.Right, Y = client.Bottom };
        if (!Native.ClientToScreen(hwnd, ref origin) || !Native.ClientToScreen(hwnd, ref end)) return false;
        bounds = ToRectangle(new NativeRect { Left = origin.X, Top = origin.Y, Right = end.X, Bottom = end.Y });
        return bounds.Width >= 0 && bounds.Height >= 0;
    }

    private nint _fullscreenWindow;

    private bool IsFullscreenOnPrimary(nint foreground, nint primary, Rectangle monitorBounds)
    {
        bool? fullscreen = ClassifyForeground(foreground, primary, monitorBounds);
        if (fullscreen.HasValue && Native.GetForegroundWindow() == foreground)
        {
            _fullscreenWindow = fullscreen.Value ? foreground : 0;
            return fullscreen.Value;
        }
        // While focus is transferring or a capture overlay owns it, preserve a
        // fullscreen app only as long as its window still covers this monitor.
        return _fullscreenWindow != 0 && Native.IsWindowVisible(_fullscreenWindow)
            && !Native.IsIconic(_fullscreenWindow) && CoversMonitor(_fullscreenWindow, primary, monitorBounds);
    }

    private bool? ClassifyForeground(nint foreground, nint primary, Rectangle monitorBounds)
    {
        if (foreground == 0) return null;
        if (foreground == _hwnd || foreground == Native.GetShellWindow()
            || foreground == Native.GetDesktopWindow() || !Native.IsWindowVisible(foreground) || Native.IsIconic(foreground)) return false;
        if (Native.GetWindowThreadProcessId(foreground, out var process) == 0 || process == _process) return false;
        var className = new StringBuilder(256);
        if (Native.GetClassNameW(foreground, className, className.Capacity) == 0) return false;
        // Explorer shell classes observed on supported Windows 11; do not exclude
        // the entire Explorer process, whose ordinary folder windows are apps.
        if (className.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "TopLevelWindowForOverflowXamlIsland") return false;
        if (ResidentShell.IsCaptureOverlay(foreground, process, className.ToString())) return null;
        return CoversMonitor(foreground, primary, monitorBounds);
    }

    private static bool CoversMonitor(nint foreground, nint primary, Rectangle monitorBounds)
    {
        if (Native.MonitorFromWindow(foreground, 0) != primary || !TryReadClientBounds(foreground, out var client)) return false;
        // Conservative coverage heuristic, not an exclusive-fullscreen API.
        // Client bounds avoid mistaking a normal maximized title bar for fullscreen.
        return client.Left <= monitorBounds.Left && client.Top <= monitorBounds.Top
            && client.Right >= monitorBounds.Right && client.Bottom >= monitorBounds.Bottom
            && Native.IsWindowVisible(foreground) && !Native.IsIconic(foreground);
    }

    public bool IsInputDesktopAvailable()
    {
        Validate();
        // GetThreadDesktop is borrowed: never CloseDesktop it. UOI_IO directly
        // tests whether this thread's desktop receives input, without opening or switching desktops.
        var desktop = Native.GetThreadDesktop(_thread);
        return desktop != 0 && Native.GetUserObjectInformationW(desktop, 6, out var receivesInput, sizeof(int), out _)
            && receivesInput != 0;
    }

    private static Rectangle ToRectangle(NativeRect rect) => new(rect.Left, rect.Top,
        checked(rect.Right - rect.Left), checked(rect.Bottom - rect.Top));

    private static Win32Exception Error(string operation)
    {
        var error = Marshal.GetLastPInvokeError();
        return new Win32Exception(error == 0 ? 31 : error, $"{operation} failed.");
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public uint Size; public NativeRect Monitor, Work; public uint Flags; }
    private static class Native
    {
        [DllImport("kernel32.dll", ExactSpelling = true)] internal static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint MonitorFromPoint(NativePoint point, uint flags);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint MonitorFromWindow(nint hwnd, uint flags);
        [DllImport("user32.dll", ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetClientRect(nint hwnd, out NativeRect rect);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ClientToScreen(nint hwnd, ref NativePoint point);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ShowWindow(nint hwnd, int command);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern uint GetDpiForWindow(nint hwnd);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint GetWindowDpiAwarenessContext(nint hwnd);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern int GetAwarenessFromDpiAwarenessContext(nint context);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint GetForegroundWindow();
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint GetShellWindow();
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint GetDesktopWindow();
        [DllImport("user32.dll", ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindowVisible(nint hwnd);
        [DllImport("user32.dll", ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsIconic(nint hwnd);
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] internal static extern int GetClassNameW(nint hwnd, StringBuilder name, int count);
        [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint GetThreadDesktop(uint thread);
        [DllImport("user32.dll", ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetUserObjectInformationW(nint handle, int index, out int value, uint length, out uint needed);
    }
}
