using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DesktopPet.Windows;

internal static class ResidentShell
{
    // Godot creates its main HWND as an APPWINDOW even with its NoFocus flag.
    // Notify Explorer with its documented hide/change/show sequence once, before
    // the first pet frame. Ordinary polling and capture overlays never cycle it.
    internal static void ConfigureWindow(nint hwnd)
    {
        const int extendedStyle = -20;
        const long app = 0x40000, tool = 0x80;
        long before = GetWindowLongPtrW(hwnd, extendedStyle);
        long desired = (before & ~app) | tool;
        if (before == desired) return;
        bool visible = IsWindowVisible(hwnd);
        if (visible) ShowWindow(hwnd, 0);
        try
        {
            Marshal.SetLastPInvokeError(0);
            if (SetWindowLongPtrW(hwnd, extendedStyle, (nint)desired) == 0 && Marshal.GetLastPInvokeError() != 0)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            if (!SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x37)) // FRAMECHANGED | NOACTIVATE | NOZORDER | NOMOVE | NOSIZE
                throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        finally { if (visible) ShowWindow(hwnd, 8); } // SW_SHOWNA
    }

    private static (nint Hwnd, uint Pid, string Class, bool Capture) _last;

    // A full-screen capture overlay also covers the monitor. Only positively
    // identified Windows capture windows get this exception to fullscreen hide.
    internal static bool IsCaptureOverlay(nint hwnd, uint pid, string windowClass)
    {
        if (windowClass is not ("XamlWindow" or "Windows.UI.Core.CoreWindow" or "ScreenClippingHost")) return false;
        if ((_last.Hwnd, _last.Pid, _last.Class) == (hwnd, pid, windowClass)) return _last.Capture;
        bool capture = false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            capture = process.ProcessName.Equals("SnippingTool", StringComparison.OrdinalIgnoreCase)
                || process.ProcessName.Equals("ScreenClippingHost", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException) { }
        _last = (hwnd, pid, windowClass, capture);
        return capture;
    }

    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
}
