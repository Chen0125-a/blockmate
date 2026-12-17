using DesktopPet.Animation;
using Godot;

namespace DesktopPet;

public partial class Probe
{
    // Keep 240 Hz solver time independent from the display. Only change the
    // presentation budget at state boundaries, never the gesture velocity.
    private int _interactiveFps = ProbeConfig.FramesPerSecond;
    private int _currentFps;
    private double _quietSeconds, _refreshCountdown;
    private long _phaseStart;
    private int _phaseCap;
    private string? _phaseOwner;
    private readonly List<double> _phaseIntervals = new(240);

    private void PacePresentation(double dt, double interval)
    {
        _refreshCountdown -= dt;
        if (!_hidden && _refreshCountdown <= 0)
        {
            float refresh = DisplayServer.ScreenGetRefreshRate(GetWindow().CurrentScreen);
            _interactiveFps = float.IsFinite(refresh)
                ? Math.Clamp((int)Math.Round(refresh), ProbeConfig.FramesPerSecond, 120)
                : ProbeConfig.FramesPerSecond;
            _refreshCountdown = 3;
        }

        bool interactive = LoopOwnsPose || (SeatActive && SeatMoving) || (Peeking && (_peekTime < 1 || _peekReturn));
        bool quiet = !interactive && _autonomyPreviewSkin != null && !_releaseMenu.Busy &&
            !SeatActive && !Peeking && !_autonomy.WatchingPointer && _motion.State == PetState.Idle;
        _quietSeconds = quiet ? _quietSeconds + dt : 0;
        int limit = _hidden ? ProbeConfig.HiddenFramesPerSecond :
            interactive ? _interactiveFps :
            _quietSeconds > .75 ? 30 : ProbeConfig.FramesPerSecond;
        if (_currentFps != limit)
        {
            Engine.MaxFps = limit;
            _currentFps = limit;
        }
        if (_loopEvidence) MeasurePhase(interval);
    }

    private void MeasurePhase(double interval)
    {
        string owner = _hidden ? "hidden" : LoopOwner;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        // This interval began with the previous frame, including the one
        // spanning a handoff (grab, release or recovery).
        if (_phaseOwner != null && interval > 0) _phaseIntervals.Add(interval * 1000);
        if (_phaseOwner != owner || _phaseCap != _currentFps || System.Diagnostics.Stopwatch.GetElapsedTime(_phaseStart, now).TotalSeconds >= 5)
        {
            if (_phaseIntervals.Count != 0)
            {
                double last = _phaseIntervals[^1];
                _phaseIntervals.Sort();
                int n = _phaseIntervals.Count;
                _log!.Write("frame-phase", new {
                    owner = _phaseOwner, frames = n, cap = _phaseCap,
                    p50Ms = _phaseIntervals[n / 2], p95Ms = _phaseIntervals[(int)(.95 * n)],
                    endIntervalMs = last, lateFrames = _phaseIntervals.Count(x => x > 1500d / _phaseCap),
                    worstMs = _phaseIntervals[^1], over33Ms = _phaseIntervals.Count(x => x > 1000d / 30)
                });
                _phaseIntervals.Clear();
            }
            _phaseOwner = owner;
            _phaseStart = now;
        }
        _phaseCap = _currentFps;
    }
}
