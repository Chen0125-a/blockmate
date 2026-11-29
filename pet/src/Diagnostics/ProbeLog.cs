using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Godot;

namespace DesktopPet.Diagnostics;

internal sealed class ProbeLog : IDisposable
{
    private readonly ReleaseLogWriter _writer = new();
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    public string Path => _writer.Path;
    public ProbeLog() => GD.Print($"PET_LOG={Path}");
    public void Write(string kind, object data) => _writer.Write(kind, data, _elapsed.Elapsed.TotalSeconds);
    public static long Foreground => (long)GetForegroundWindow();
    public static object WindowFocus(nint hwnd, Window window) => new {
        hwnd = (long)hwnd, foreground = Foreground, window.Unfocusable,
        engineNoFocus = DisplayServer.WindowGetFlag(DisplayServer.WindowFlags.NoFocus, window.GetWindowId()),
        nativeNoActivate = ((long)GetWindowLongPtrW(hwnd, -20) & 0x08000000L) != 0
    };
    public static object Resources()
    {
        using var process = Process.GetCurrentProcess();
        return new { workingSetBytes = process.WorkingSet64, privateBytes = process.PrivateMemorySize64,
            cpuSeconds = process.TotalProcessorTime.TotalSeconds, handles = process.HandleCount,
            gdiObjects = GetGuiResources(process.Handle, 0), foreground = Foreground };
    }
    public void Dispose() => _writer.Dispose();
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern uint GetGuiResources(nint process, uint flags);
}
