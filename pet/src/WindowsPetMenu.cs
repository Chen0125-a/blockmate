using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DesktopPet.Windows;

// TrackPopupMenuEx owns its caller's message loop. Give it a short-lived
// native owner on its own thread. No Godot object crosses the thread boundary.
internal sealed class WindowsPetMenu : IDisposable
{
    internal sealed record Options(bool Tray, bool Autonomous, bool Hidden, bool Physical, bool HasLauncher,int Seat,bool Peeking,bool MultipleDisplays);
    internal sealed record Result(int Command, string? Error);
    private Thread? _thread;
    private nint _owner;
    private volatile bool _disposed;
    private Result? _result;
    public bool Busy => _thread != null;

    public bool Open(Options options, int x, int y)
    {
        if (!OperatingSystem.IsWindows() || _disposed || Busy) return false;
        var previous = GetForegroundWindow();
        var previousThread = GetWindowThreadProcessId(previous, out var previousPid);
        _thread = new Thread(() => {
            nint menu = 0, owner = 0;
            MenuGlyphs? glyphs = null;
            var result = new Result(0, null);
            try
            {
                owner = CreateWindowExW(0x80, "STATIC", "Desktop pet menu owner", 0x80000000,
                    -32000, -32000, 1, 1, 0, 0, 0, 0);
                if (owner == 0 || (menu = CreatePopupMenu()) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                Interlocked.Exchange(ref _owner, owner);
                if (options.Tray)
                {
                    Item(menu, 22, "设置…", !options.HasLauncher);
                    if(options.Peeking)Item(menu,35,"返回");
                    if(options.MultipleDisplays)Item(menu,36,"移到下一块屏幕",options.Physical || options.Seat!=0);
                    Item(menu, 4, options.Hidden ? "显示桌宠" : "隐藏桌宠");
                    Item(menu, 0, null);
                    Item(menu, 9, "退出 Blockmate");
                }
                else
                {
                    Item(menu,35,options.Peeking?"返回":"靠边探头",options.Physical || options.Seat!=0);
                    Item(menu, 21, "自主活动", options.Physical || options.Peeking, options.Autonomous);
                    Item(menu, 0, null);
                    Item(menu, 31, "双腿前伸坐", options.Physical || options.Peeking, options.Seat==1);
                    Item(menu, 32, "单膝支起坐", options.Physical || options.Peeking, options.Seat==2);
                    Item(menu, 33, "双手后撑坐", options.Physical || options.Peeking, options.Seat==3);
                    Item(menu, 34, "站起来", options.Physical || options.Seat==0);
                    Item(menu, 0, null);
                    Item(menu, 12, "向左走", options.Physical || options.Peeking);
                    Item(menu, 10, "向右走", options.Physical || options.Peeking);
                    Item(menu, 11, "停下来，面向我", options.Physical || options.Peeking);
                }
                if (!_disposed && GetForegroundWindow() == previous)
                {
                    glyphs = new MenuGlyphs(menu, x, y);
                    ShowWindow(owner, 4); // SW_SHOWNOACTIVATE, outside the visible desktop
                    SetForegroundWindow(owner);
                    if (!_disposed)
                        result = new Result((int)TrackPopupMenuEx(menu, 0x182, x, y, owner, 0), null);
                }
            }
            catch (Exception e) { result = new Result(0, e.Message); }
            finally
            {
                Interlocked.Exchange(ref _owner, 0);
                if (menu != 0) DestroyMenu(menu);
                glyphs?.Dispose();
                if (owner != 0)
                {
                    if (GetForegroundWindow() == owner && previous != 0 && IsWindowVisible(previous)
                        && !IsIconic(previous) && GetWindowThreadProcessId(previous, out var pid) == previousThread
                        && pid == previousPid) SetForegroundWindow(previous);
                    DestroyWindow(owner);
                }
                Volatile.Write(ref _result, result);
            }
        }) { IsBackground = true, Name = "Desktop pet context menu" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        return true;
    }

    public Result? TakeResult()
    {
        var result = Interlocked.Exchange(ref _result, null);
        if (result != null) _thread = null;
        return result;
    }

    public void Dispose()
    {
        _disposed = true;
        var owner = Interlocked.CompareExchange(ref _owner, 0, 0);
        if (owner != 0) PostMessageW(owner, 0x1F, 0, 0); // WM_CANCELMODE breaks the native modal loop.
        _thread?.Join(500);
    }

    private static void Item(nint menu, uint id, string? text, bool disabled = false, bool check = false)
    {
        uint flags = text == null ? 0x800u : (disabled ? 1u : 0u) | (check ? 8u : 0u);
        if (!AppendMenuW(menu, flags, id, text)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int mode);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
}
