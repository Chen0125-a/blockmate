using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace DesktopPet.Windows;

internal sealed class DragReleaseGuard : IDisposable
{
    private const uint LeftDown = 0x0201, LeftUp = 0x0202, LeftDoubleClick = 0x0203, RightUp = 0x0205;
    private readonly nint _hwnd;
    private readonly uint _ownerThread;
    private readonly uint _releaseMessage;
    private readonly nint _ownerDpiContext;
    private readonly SubclassProc _subclass;
    private readonly HookProc _hookCallback;
    private readonly DragReleaseSequence _sequence = new();
    private readonly ManualResetEventSlim _hookStarted = new();
    private Thread? _hookThread;
    private uint _hookThreadId;
    private nint _hook;
    private long _generation;
    private Point _lastClientPoint;
    private Exception? _callbackError;
    private GCHandle _subclassRoot;
    private int _stopRequested;
    private bool _sendingEngineUp;
    private bool _nativePrimaryDown;
    private int _downDispatchDepth;
    private bool _engineUpPending;
    private bool _disposed;

    public DragReleaseGuard(nint hwnd)
    {
        _ownerThread = GetWindowThreadProcessId(hwnd, out var process);
        if (_ownerThread == 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), "Invalid drag HWND.");
        if (_ownerThread != GetCurrentThreadId() || process != System.Environment.ProcessId)
            throw new InvalidOperationException("Drag guard requires this process's owning window thread.");
        _hwnd = hwnd;
        _ownerDpiContext = GetWindowDpiAwarenessContext(hwnd);
        if (_ownerDpiContext == 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not read owner DPI context.");
        _releaseMessage = RegisterWindowMessageW("DesktopProbe.DragRelease.4ea29247-31b2-4d81-bf60-efee6832c1d3");
        if (_releaseMessage == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
        _subclass = WindowMessage;
        _hookCallback = MouseHook;
        _subclassRoot = GCHandle.Alloc(this);
        if (!SetWindowSubclass(hwnd, _subclass, (nuint)_releaseMessage, 0))
        {
            _subclassRoot.Free();
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not attach drag release handler.");
        }
    }

    // True also while visual dragging has been canceled but its physical up is owed.
    public bool IsArmed => _sequence.Waiting;
    public long NativeGestureId { get { Validate(); return _generation; } }
    public long LastReleasedGestureId { get; private set; }

    // Requires an owned logical-left down. The caller must also poll physical
    // state so an up missed during hook installation cannot leave a held session.
    public bool Begin()
    {
        Validate();
        if (!_nativePrimaryDown || _sequence.Waiting) return false;
        StopHook();
        _sequence.Arm(_generation, GetSystemMetrics(23) != 0 ? RightUp : LeftUp);
        _hookStarted.Reset();
        _hookThreadId = 0;
        Volatile.Write(ref _stopRequested, 0);
        _hookThread = new Thread(HookLoop) { IsBackground = true, Name = "DesktopProbe drag release" };
        _hookThread.Start();
        if (!_hookStarted.Wait(1000))
        {
            Cancel(false);
            throw new TimeoutException("Drag release hook did not start within one second.");
        }
        if (Volatile.Read(ref _hook) != 0) return true;
        Cancel(false);
        CheckCallbackError();
        return false;
    }

    public bool TryTakeRelease(out Point screenPoint)
        => TryTakeRelease(out _, out screenPoint);

    public bool TryTakeRelease(out long gestureId, out Point screenPoint)
        => TryTakeRelease(out gestureId, out screenPoint, out _);

    public bool TryTakeRelease(out long gestureId, out Point screenPoint, out long timestamp)
    {
        Validate();
        if (!_sequence.Take(out gestureId, out screenPoint, out timestamp)) return false;
        // The hook thread samples GetCursorPos using the owner's DPI context.
        // This is a release-time cursor snapshot, not a hardware-time trajectory.
        StopHook();
        return true;
    }

    public void Cancel(bool primaryButtonStillDown)
    {
        Validate();
        var needsUp = _sequence.Cancel(primaryButtonStillDown);
        if (needsUp || _nativePrimaryDown) SendEngineUp(_lastClientPoint);
        if (!_sequence.Waiting) StopHook();
    }

    // An old release can be consumed after the next native down. Never send that
    // old session's cleanup up to the new gesture, even before its Begin call.
    public bool Cancel(long expectedGestureId, bool primaryButtonStillDown)
    {
        Validate();
        if (expectedGestureId <= 0 || expectedGestureId != _generation) return false;
        Cancel(primaryButtonStillDown);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        RequireOwnerThread();
        try
        {
            var needsUp = _sequence.Cancel(false);
            if ((needsUp || _nativePrimaryDown) && IsWindow(_hwnd)) SendEngineUp(_lastClientPoint);
            StopHook();
        }
        finally
        {
            // On failure retain the GCHandle: native code may still hold this
            // callback. WM_NCDESTROY releases that last root after window death.
            if (IsWindow(_hwnd) && !RemoveWindowSubclass(_hwnd, _subclass, (nuint)_releaseMessage))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not remove drag subclass.");
            if (_subclassRoot.IsAllocated) _subclassRoot.Free();
            if (_hookThread == null) { _hookStarted.Dispose(); _disposed = true; }
        }
        CheckCallbackError();
    }

    private nint WindowMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        try
        {
            if (message == _releaseMessage)
            {
                CompleteEngineRelease((long)wParam);
                return 0;
            }
            if (message is LeftDown or LeftDoubleClick)
            {
                // A very fast second down must reach Godot AFTER the prior up,
                // independently of posted-message versus hardware-input order.
                if (_sequence.AwaitingEngineRelease) CompleteEngineRelease(_generation);
                if (!_nativePrimaryDown && !_sequence.Waiting) _generation++;
                _lastClientPoint = new Point(unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16)));
                _nativePrimaryDown = true;
            }
            else if (message == LeftUp)
            {
                // Cancellation may have supplied the up before a queued native
                // up arrives. Do not release the same owned down twice.
                if (!_nativePrimaryDown && !_sendingEngineUp) return 0;
                LastReleasedGestureId = _generation;
                _nativePrimaryDown = false;
                // A natural own-window up already performs Godot's cleanup.
                if (!_sendingEngineUp) _sequence.Cancel(false);
            }
            else if (message == 0x0082) // WM_NCDESTROY ends native callback ownership.
            {
                _sequence.Cancel(false);
                _nativePrimaryDown = false;
                if (!RemoveWindowSubclass(hwnd, _subclass, id))
                    RecordCallbackError(new Win32Exception(Marshal.GetLastPInvokeError(), "Could not remove drag subclass during destruction."));
                if (_subclassRoot.IsAllocated) _subclassRoot.Free();
            }
        }
        catch (Exception error) { RecordCallbackError(error); }
        if (message is LeftDown or LeftDoubleClick)
        {
            _downDispatchDepth++;
            try { return DefSubclassProc(hwnd, message, wParam, lParam); }
            finally
            {
                _downDispatchDepth--;
                if (_downDispatchDepth == 0 && _engineUpPending)
                {
                    _engineUpPending = false;
                    try { if (_nativePrimaryDown && IsWindow(_hwnd)) SendEngineUp(_lastClientPoint); }
                    catch (Exception error) { RecordCallbackError(error); }
                }
            }
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void CompleteEngineRelease(long generation)
    {
        if (!_sequence.Acknowledge(generation)) return;
        // This message only releases engine state. Its position is the last
        // valid owned-down client point, not the physical release position.
        SendEngineUp(_lastClientPoint);
    }

    private void SendEngineUp(Point client)
    {
        // Godot's Windows input dispatcher drops recursively dispatched input.
        // Finish the current native down before supplying its synthetic up.
        if (_downDispatchDepth != 0) { _engineUpPending = true; return; }
        var packed = (nint)((uint)(ushort)Math.Clamp(client.X, short.MinValue, short.MaxValue)
            | ((uint)(ushort)Math.Clamp(client.Y, short.MinValue, short.MaxValue) << 16));
        // Called on the owner thread. DefSubclassProc reaches Godot's existing
        // WM_LBUTTONUP handler (pressrc, ReleaseCapture, Input::parse_input_event).
        _sendingEngineUp = true;
        try
        {
            SendMessageW(_hwnd, LeftUp, 0, packed);
            if (GetCapture() == _hwnd && !ReleaseCapture())
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not release owned mouse capture.");
        }
        finally { _sendingEngineUp = false; }
    }

    private nint MouseHook(int code, nuint message, nint data)
    {
        if (code >= 0 && _sequence.Expects((uint)message))
        {
            Point? point = null;
            if (GetCursorPos(out var cursor)) point = new Point(cursor.X, cursor.Y);
            else RecordCallbackError(new Win32Exception(Marshal.GetLastPInvokeError(), "Could not sample cursor on owned release."));
            var timestamp = Stopwatch.GetTimestamp(); // Same observation, before owner-thread queueing.
            if (_sequence.Observe((uint)message, point, timestamp, out var generation))
            {
                // No Godot calls, logging, waiting or synchronous cross-thread
                // messages here. The queued generation prevents stale cleanup.
                if (!PostMessageW(_hwnd, _releaseMessage, (nuint)generation, 0))
                    RecordCallbackError(new Win32Exception(Marshal.GetLastPInvokeError(), "Could not queue owned mouse release."));
            }
        }
        // Observe only: suppressing this up after Windows accepted its down
        // would leave GetAsyncKeyState pressed. Own-window cleanup cannot
        // update the system input state, so every event must continue normally.
        return CallNextHookEx(0, code, message, data);
    }

    private void HookLoop()
    {
        _hookThreadId = GetCurrentThreadId();
        PeekMessageW(out _, 0, 0, 0, 0); // Ensure PostThreadMessage has a queue.
        var previousDpiContext = SetThreadDpiAwarenessContext(_ownerDpiContext);
        if (previousDpiContext == 0)
            RecordCallbackError(new Win32Exception(Marshal.GetLastPInvokeError(), "Could not set drag hook thread DPI context."));
        if (previousDpiContext != 0 && Volatile.Read(ref _stopRequested) == 0)
        {
            _hook = SetWindowsHookExW(14, _hookCallback, GetModuleHandleW(null), 0);
            if (_hook == 0) RecordCallbackError(new Win32Exception(Marshal.GetLastPInvokeError(), "Could not install drag release hook."));
        }
        _hookStarted.Set();
        try
        {
            if (_hook == 0 || Volatile.Read(ref _stopRequested) != 0) return;
            int result;
            while ((result = GetMessageW(out var message, 0, 0, 0)) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessageW(ref message);
            }
            if (result < 0) RecordCallbackError(new Win32Exception(Marshal.GetLastPInvokeError(), "Drag hook message loop failed."));
        }
        finally
        {
            var hook = Interlocked.Exchange(ref _hook, 0);
            if (hook != 0 && !UnhookWindowsHookEx(hook))
                RecordCallbackError(new Win32Exception(Marshal.GetLastPInvokeError(), "Could not remove drag release hook."));
            if (previousDpiContext != 0 && SetThreadDpiAwarenessContext(previousDpiContext) == 0)
                RecordCallbackError(new Win32Exception(Marshal.GetLastPInvokeError(), "Could not restore drag hook thread DPI context."));
        }
    }

    private void StopHook()
    {
        if (_hookThread == null) return;
        Volatile.Write(ref _stopRequested, 1);
        if (_hookThread.IsAlive)
        {
            if (_hookThreadId != 0 && !PostThreadMessageW(_hookThreadId, 0x0012, 0, 0) && _hookThread.IsAlive)
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not stop drag hook thread.");
            if (!_hookThread.Join(1000)) throw new TimeoutException("Drag hook thread did not stop within one second.");
        }
        _hookThread = null;
    }

    private void Validate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireOwnerThread();
        CheckCallbackError();
    }
    private void RecordCallbackError(Exception error) => Interlocked.CompareExchange(ref _callbackError, error, null);
    private void CheckCallbackError()
    {
        var error = Interlocked.Exchange(ref _callbackError, null);
        if (error != null) throw new InvalidOperationException("Native drag release guard failed.", error);
    }
    private void RequireOwnerThread()
    {
        if (GetCurrentThreadId() != _ownerThread) throw new InvalidOperationException("Use the drag guard on its window thread.");
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint(int x, int y) { public int X = x, Y = y; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Hwnd; public uint Id; public nuint WParam; public nint LParam; public uint Time; public NativePoint Point; public uint Private; }
    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);
    private delegate nint HookProc(int code, nuint message, nint data);
    [DllImport("comctl32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? module);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int id, HookProc callback, nint module, uint thread);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nuint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostMessageW(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostThreadMessageW(uint thread, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern int GetMessageW(out Message message, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PeekMessageW(out Message message, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref Message message);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint GetWindowDpiAwarenessContext(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint hwnd);
}

internal sealed class DragReleaseSequence
{
    private readonly record struct ReleaseSample(Point Point, long Timestamp);
    private sealed record State(long Generation, uint UpMessage, bool Waiting, bool EngineDown, ReleaseSample? Released);
    private State _state = new(0, 0, false, false, null);
    public bool Waiting => Volatile.Read(ref _state).Waiting;
    public bool AwaitingEngineRelease { get { var state = Volatile.Read(ref _state); return !state.Waiting && state.EngineDown; } }
    public bool Expects(uint message) { var state = Volatile.Read(ref _state); return state.Waiting && state.UpMessage == message; }
    public void Arm(long generation, uint upMessage) => Volatile.Write(ref _state, new(generation, upMessage, true, true, null));
    public bool Observe(uint message, Point? point, out long generation)
        => Observe(message, point, Stopwatch.GetTimestamp(), out generation);

    public bool Observe(uint message, Point? point, long timestamp, out long generation)
    {
        generation = 0;
        while (true)
        {
            var current = Volatile.Read(ref _state);
            if (!current.Waiting || message != current.UpMessage) return false;
            var sample = point is { } position ? new ReleaseSample(position, timestamp) : (ReleaseSample?)null;
            if (!ReferenceEquals(Interlocked.CompareExchange(ref _state, current with { Waiting = false, Released = sample }, current), current)) continue;
            generation = current.Generation;
            return true;
        }
    }
    public bool Acknowledge(long generation)
    {
        while (true)
        {
            var current = Volatile.Read(ref _state);
            if (current.Generation != generation || !current.EngineDown) return false;
            if (ReferenceEquals(Interlocked.CompareExchange(ref _state, current with { EngineDown = false }, current), current)) return true;
        }
    }
    public bool Cancel(bool keepWaiting)
    {
        while (true)
        {
            var current = Volatile.Read(ref _state);
            var next = current with { EngineDown = false, Waiting = current.Waiting && keepWaiting };
            if (ReferenceEquals(Interlocked.CompareExchange(ref _state, next, current), current)) return current.EngineDown;
        }
    }
    public bool Take(out Point point)
        => Take(out _, out point);

    public bool Take(out long generation, out Point point)
        => Take(out generation, out point, out _);

    public bool Take(out long generation, out Point point, out long timestamp)
    {
        timestamp = 0;
        generation = 0;
        point = default;
        while (true)
        {
            var current = Volatile.Read(ref _state);
            if (current.Released is not { } released) return false;
            if (!ReferenceEquals(Interlocked.CompareExchange(ref _state, current with { Released = null }, current), current)) continue;
            point = released.Point;
            timestamp = released.Timestamp;
            generation = current.Generation;
            return true;
        }
    }
}
