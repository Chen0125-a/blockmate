using DesktopPet.Windows;
using Godot;
using System.Diagnostics;

namespace DesktopPet;

public partial class Probe
{
    private readonly WindowsPetMenu _releaseMenu = new();
    private EventWaitHandle? _requestedShutdown;
    private string _menuSource = "";
    private ulong _menuProcessFrame, _menuPhysicsFrame;
    private int _activePhysicsRate;
    private double _lastFrameClockReport = double.NegativeInfinity;

    private void DiscardStaleFrame(double delta, double wallSeconds)
    {
        const string reason = "long-frame-or-resume";
        EndInteraction(reason);
        InvalidatePhysics(reason);
        SuspendAutonomy(reason);
        _pendingManualDirection = null;
        _seatQueuedCommand = 0;
        _walkSkipFrame = true;
        // Service visibility and shutdown on this frame even when its delta is invalid.
        _desktopPollTime = ProbeConfig.DesktopPollSeconds;
        double now = _lifetime.Elapsed.TotalSeconds;
        if (!_loopEvidence && now - _lastFrameClockReport < 60) return;
        _lastFrameClockReport = now;
        _log!.Write("frame-clock-reset", new {
            deltaSeconds = double.IsFinite(delta) ? (double?)delta : null, wallSeconds,
            classification = !double.IsFinite(delta) ? "nonfinite" : delta < 0 ? "negative" :
                delta > ProbeConfig.PhysicsStallSeconds ? "long-engine-frame" : "wall-clock-stall"
        });
    }

    private void ShowPetMenu(Vector2 screen, bool tray = false)
    {
        if (!OperatingSystem.IsWindows() || _quitting || _releaseMenu.Busy || _loopGesture != 0) return;
        if (!_releaseMenu.Open(new(tray, _autonomy.Enabled, _userHidden, LoopOwnsPose, File.Exists(ProductLauncher),SeatActive?_seatStyle:0,Peeking,DisplayServer.GetScreenCount()>1),
            (int)Math.Round(screen.X), (int)Math.Round(screen.Y))) return;
        _menuProcessFrame = Engine.GetProcessFrames();
        _menuPhysicsFrame = Engine.GetPhysicsFrames();
        _menuSource = tray ? "tray" : "pet";
        _log?.Write("menu-open", new { source = _menuSource, owner = LoopOwner });
    }

    private string ProductLauncher => Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, "Blockmate.exe");

    private static Image LoadResidentIcon(string? previewSkinPath)
    {
        var brand = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, "assets", "blockmate.png");
        if (File.Exists(brand)) return Image.LoadFromFile(brand);
        // Standalone host-fixture builds carry just the external preview skin.
        if (previewSkinPath != null && File.Exists(previewSkinPath))
        {
            using var skin = Image.LoadFromFile(previewSkinPath);
            using var face = skin.GetRegion(new Rect2I(8, 8, 8, 8));
            face.Resize(48, 48, Image.Interpolation.Nearest);
            var tile = Image.CreateEmpty(64, 64, false, Image.Format.Rgba8);
            tile.Fill(new Color("123a38"));
            tile.BlitRect(face, new Rect2I(0, 0, 48, 48), new Vector2I(8, 8));
            return tile;
        }
        throw new FileNotFoundException("缺少桌宠图标", brand);
    }

    private void OpenSettings()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(ProductLauncher)
                { UseShellExecute = false, ArgumentList = { "--settings" } });
            _log?.Write("settings-open", new { source = "tray" });
        }
        catch (Exception error)
        {
            _log?.Write("menu-action-failed", new { command = 22, error = error.Message });
            if (_tray != null) _tray.Tooltip = "设置无法启动，请从开始菜单重新打开 Blockmate";
        }
    }

    private void DispatchPetMenu()
    {
        var result = _releaseMenu.TakeResult();
        if (result == null) return;
        int command = result.Command;
        _log?.Write("menu-close", new { source = _menuSource, command, result.Error, renderFrames = Engine.GetProcessFrames() - _menuProcessFrame,
            physicsFrames = Engine.GetPhysicsFrames() - _menuPhysicsFrame, owner = LoopOwner });
        if (command == 0) return;
        if (command == 22) { OpenSettings(); return; }
        if (command == 4) { SetUserHidden(!_userHidden); return; }
        if (command == 9) { Quit("tray-exit"); return; }
        if(command==35){if(_userHidden)SetUserHidden(false);TogglePeek();return;}
        if(command==36){MovePetToNextDisplay();return;}
        if (LoopOwnsPose || Peeking) return;
        _pendingManualDirection = null;
        if (command is >=31 and <=34) { RequestSeat(command==34?0:command-30); return; }
        if (SeatActive) {
            if (command==21) { SetAutonomy(!_autonomy.Enabled); if(!_autonomy.Enabled) return; }
            RequestSeat(0); _seatQueuedCommand=command; return;
        }
        if (command == 21) { SetAutonomy(!_autonomy.Enabled); return; }
        DisableAutonomy("manual-command");
        if (command == 12) RequestManualWalk(-1);
        if (command == 10) RequestManualWalk(1);
        if (command == 11) RequestWalkStop("tray-request");
    }
}
