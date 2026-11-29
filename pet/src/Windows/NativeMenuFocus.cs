using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Godot;

namespace DesktopPet.Windows;

internal static class NativeMenuFocus
{
    private readonly record struct WindowIdentity(long Hwnd, uint ProcessId, uint ThreadId, string ClassName);

    // Godot 4.7.2 NativeMenuWindows::popup activates the main HWND, even with
    // NoFocus. TrackPopupMenuEx returns synchronously on selection or cancellation.
    public static void Show(PopupMenu menu, nint owner, Action<string, object> record)
    {
        if (GetWindowThreadProcessId(owner, out var processId) != GetCurrentThreadId()
            || processId != System.Environment.ProcessId)
            throw new InvalidOperationException("Show the tray menu on the main window's owning thread.");
        if (!menu.IsNativeMenu())
            throw new InvalidOperationException("Focus restoration requires the synchronous Windows native menu.");
        if (!GetCursorPos(out var position)) throw new Win32Exception(Marshal.GetLastWin32Error());

        var previous = Identify(GetForegroundWindow());
        record("tray-menu-open", new { owner = (long)owner, previous, position.X, position.Y });
        try
        {
            // ForceNative avoids embedder transforms. Win32 screen coordinates are
            // used unchanged; neither viewport scaling nor a DPI multiplier belongs here.
            menu.Popup(new Rect2I(position.X, position.Y, 0, 0));
        }
        finally
        {
            var current = GetForegroundWindow();
            var target = (nint)previous.Hwnd;
            var attempted = false;
            var apiSucceeded = false;
            string result;
            if (current != owner) result = "foreground-changed-by-user-or-system";
            else if (target == 0 || target == owner || previous.ProcessId == processId)
                result = "no-external-target";
            else if (!IsWindow(target) || !IsWindowVisible(target) || !IsWindowEnabled(target)
                || IsIconic(target) || Identify(target) != previous)
                result = "target-no-longer-available";
            else
            {
                attempted = true;
                apiSucceeded = SetForegroundWindow(target);
                result = apiSucceeded && GetForegroundWindow() == target ? "restored" : "restore-denied";
            }
            var after = Identify(GetForegroundWindow());
            record("tray-menu-closed", new { owner = (long)owner, previous, beforeRestore = (long)current,
                attempted, apiSucceeded, after, result });
            if (after.Hwnd == (long)owner)
                GD.PushWarning($"Tray menu left the probe in the foreground: {result}. See tray-menu-closed log.");
            // No retries, synthetic input, or historical-window guesses. In particular,
            // a captured Shell window is not evidence that the earlier editor regained focus.
        }
    }

    private static WindowIdentity Identify(nint hwnd)
    {
        var threadId = GetWindowThreadProcessId(hwnd, out var processId);
        var className = new StringBuilder(256);
        GetClassNameW(hwnd, className, className.Capacity);
        return new WindowIdentity((long)hwnd, processId, threadId, className.ToString());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X; public int Y; }

    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, StringBuilder className, int maxCount);
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint hwnd);
}
