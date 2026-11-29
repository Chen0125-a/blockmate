using DesktopPet.Animation;
using DesktopPet.Physics;
using DesktopPet.Rendering;
using DesktopPet.Windows;
using Godot;
using System.Diagnostics;
using Point = System.Drawing.Point;

namespace DesktopPet;

// Desktop orchestration only. PetMotion remains the sole writer of body pose;
// this mode does not own or initialise any of the experimental ragdoll bodies.
public partial class Probe
{
    private readonly int _autonomySeed = Random.Shared.Next();
    private AutonomousActivity _autonomy = new(1);
    private readonly AutonomousGaze _autonomyGaze = new();
    private bool _autonomyPose, _autonomySuspended;
    private long _autonomyDecision = -1;
    private int? _pendingManualDirection;
    private ImageTexture? _autonomyPreviewSkin;
    private PopupMenu? _autonomyMenu;

    private void BuildAutonomyMenu()
    {
        if (_autonomyPreviewSkin == null) return;
        _autonomyMenu = new PopupMenu { Name = "ActivityMenu", ForceNative = true, PreferNativeMenu = true };
        AddChild(_autonomyMenu);
        _autonomyMenu.AddCheckItem("自主活动：散步、观察、休息", 21);
        _autonomyMenu.AddSeparator();
        _autonomyMenu.AddItem("向左走", 12);
        _autonomyMenu.AddItem("向右走", 10);
        _autonomyMenu.AddItem("停下来，面向我", 11);
        _autonomyMenu.AddCheckItem("隐藏桌宠（托盘可恢复）", 4);
        _autonomyMenu.AddSeparator();
        _autonomyMenu.AddItem("退出桌宠", 9);
        _autonomyMenu.IdPressed += id =>
        {
            try
            {
                if (LoopOwnsPose && id is not (4 or 9)) return;
                _pendingManualDirection = null;
                if (id is not (21 or 4 or 9)) DisableAutonomy("manual-command");
                if (id == 21) SetAutonomy(!_autonomy.Enabled);
                else if (id == 12) RequestManualWalk(-1);
                else if (id == 10) RequestManualWalk(1);
                else if (id == 11) RequestWalkStop("tray-request");
                else if (id == 4) SetUserHidden(!_userHidden);
                else if (id == 9) Quit("tray-exit");
            }
            catch (Exception error) { Fail(error); }
        };
    }

    // Explicit local reference, outside the PCK. No silent fallback to the old
    // placeholder, and no change to the distribution status of reference art.
    private void LoadAutonomyPreviewSkin(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var file = new FileInfo(fullPath);
        if (!file.Exists || file.Length > 65536) throw new ArgumentException("Preview skin must be a local 64x64 PNG under 64 KiB.");
        var bytes = File.ReadAllBytes(fullPath);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        using var pixels = DecodeSelection(bytes);
        _autonomyPreviewSkin = ImageTexture.CreateFromImage(pixels);
        _log!.Write("preview-skin", new { path = fullPath,
            sha256 = hash,
            width = 64, height = 64, scope = "local-appearance-preview" });
        WatchUserSkin(bytes);
    }

    private void SetAutonomy(bool enabled)
    {
        _pendingManualDirection = null;
        if (!enabled) { DisableAutonomy("user-paused"); return; }
        if (_autonomyPreviewSkin == null)
        {
            _log!.Write("autonomy-rejected", new { reason = "explicit-preview-skin-required" });
            _tray!.Tooltip = "请从开始菜单打开Blockmate";
            return;
        }
        var snapshot = _desktop!.Read();
        if (snapshot.WorkArea.Width < Math.Max(2 * FrontEdgeClearancePixels + 1, (2*SteveView.PixelsPerUnit) + 2)
            || snapshot.WorkArea.Height < (2*SteveView.PixelsPerUnit) + 2
            || snapshot.ClientBounds.Height < (2*SteveView.PixelsPerUnit) + ProbeConfig.GroundInsetPixels)
        {
            _log!.Write("autonomy-rejected", new { reason = "work-area-too-small" });
            return;
        }
        if (_view is not SteveView || !_walking || _walkPaused || snapshot.ClientBounds.Bottom != snapshot.WorkArea.Bottom)
        {
            _candidateRendering = false;
            SetMode(6);
            snapshot = _desktop.Read();
            _walking = true;
            _walkPaused = false;
            var half = snapshot.ClientBounds.Width / 2;
            var clearance = (int)Math.Ceiling(FrontEdgeClearancePixels);
            var center = Math.Clamp(snapshot.ClientBounds.Left + half,
                snapshot.WorkArea.Left + clearance, snapshot.WorkArea.Right - clearance);
            ApplyWalkPose();
            _walkOrigin = MoveViewClient(new Point(center - half, snapshot.WorkArea.Bottom - snapshot.ClientBounds.Height));
            _autonomy = new(_autonomySeed);
            _autonomyGaze.Reset();
        }
        _view!.Rotating = false;
        _menu!.SetItemChecked(_menu.GetItemIndex(3), false);
        _autonomyPose = true;
        _autonomySuspended = false;
        _autonomy.SetEnabled(true, _motion);
        _menu.SetItemChecked(_menu.GetItemIndex(21), true);
        _walkSkipFrame = true;
        LogAutonomy("enabled");
    }

    private void DisableAutonomy(string reason)
    {
        if (!_autonomy.Enabled) return;
        _autonomy.SetEnabled(false, _motion);
        _menu?.SetItemChecked(_menu.GetItemIndex(21), false);
        LogAutonomy(reason);
    }

    private void SuspendAutonomy(string reason)
    {
        if (!_autonomy.Enabled || _autonomySuspended) return;
        _autonomy.Suspend(_motion);
        _autonomySuspended = true;
        _walkSkipFrame = true;
        LogAutonomy(reason);
    }

    private void ResumeAutonomyAfterPlacement()
    {
        // Placement is a host safety gate, not an autonomous-intent gate.
        // In the preview, returning a paused/manual pet to the safe floor must
        // also allow future walk commands. Keep legacy diagnostic latches intact.
        if (_autonomyPreviewSkin == null || !_walking || !_walkPaused) return;
        var s = _desktop!.Read();
        var center = s.ClientBounds.Left + s.ClientBounds.Width / 2.0;
        var left = center - s.WorkArea.Left - FrontEdgeClearancePixels;
        var right = s.WorkArea.Right - center - FrontEdgeClearancePixels;
        if (s.ClientBounds.Bottom != s.WorkArea.Bottom || Math.Min(left, right) < 0 ||
            _motion.State != PetState.Idle && (_motion.Direction > 0 ? right : left) < StoppingRoomPixels) return;
        _walkPaused = false;
        _walkSkipFrame = true;
        LogAutonomy("returned-to-safe-floor");
    }

    private void RequestManualWalk(int direction)
    {
        if (_autonomyPose && _walking && !_walkPaused && _motion.State != PetState.Idle)
        {
            _motion.Stop();
            _pendingManualDirection = direction; // One latest command, never a queue of old trips.
            return;
        }
        BeginWalk(direction, false);
    }

    private void CompleteManualWalkRequest()
    {
        if (_pendingManualDirection is not { } direction || _motion.State != PetState.Idle ||
            _hidden || _menuOpen || _pressed || _drag.Active || _releaseGuard!.IsArmed || _walkPaused) return;
        _pendingManualDirection = null;
        BeginWalk(direction, false);
    }

    private void AdvanceAutonomy(double delta)
    {
        if (!_autonomyPose || !_walking || _view is not SteveView) return;
        var blocked = _hidden || _menuOpen || _pressed || _drag.Active || _releaseGuard!.IsArmed || _walkPaused;
        if (blocked || delta > .25)
        {
            SuspendAutonomy(blocked ? "interaction-or-environment" : "long-frame");
            _walkSkipFrame = true;
            return;
        }
        if (_autonomySuspended)
        {
            _autonomySuspended = false;
            _walkSkipFrame = true;
            LogAutonomy("resumed-with-cooldown");
            return;
        }
        if (_walkSkipFrame) return;
        // Desktop/work-area discovery stays on the host's 250ms polling path.
        // Between polls our existing walk owner is the sole writer of position.
        var snapshot = _desktopSnapshot!.Value;
        var center = _walkOrigin.X + Math.Floor(_motion.Pose.X * SteveView.PixelsPerUnit) + snapshot.ClientBounds.Width / 2.0;
        if (_autonomy.Enabled)
            _autonomy.Advance(delta, _motion, center - snapshot.WorkArea.Left - FrontEdgeClearancePixels,
                snapshot.WorkArea.Right - center - FrontEdgeClearancePixels, SteveView.PixelsPerUnit);
        var attending = _autonomy.WatchingPointer && _motion.State == PetState.Idle;
        var headY = _walkOrigin.Y + snapshot.ClientBounds.Height - ProbeConfig.GroundInsetPixels - (1.75 + _motion.Pose.Y) * SteveView.PixelsPerUnit;
        if (attending && _desktop!.TryGetCursor(out var pointer) &&
            AutonomousGaze.InRange(pointer.X - center, pointer.Y - headY))
            _autonomyGaze.Advance(delta, pointer.X - center, pointer.Y - headY, true);
        else
        {
            var look = _autonomy.Look(_motion);
            _autonomyGaze.LookAt(delta, look.Yaw, look.Pitch);
        }
        if (_autonomyDecision != _autonomy.DecisionSerial)
        {
            _autonomyDecision = _autonomy.DecisionSerial;
            LogAutonomy("activity-change");
        }
    }

    private CharacterPose AutonomousPose()
    {
        var pose = CharacterPose.FromLegacy(_motion.Pose);
        return _autonomyPose ? pose with { Head = new(_autonomyGaze.Pitch, _autonomyGaze.Yaw, 0) } : pose;
    }

    private object AutonomySnapshot() => new { enabled = _autonomy.Enabled, activity = _autonomy.Activity.ToString(),
        suspended = _autonomySuspended, seed = _autonomySeed, decision = _autonomy.DecisionSerial,
        headYaw = _autonomyGaze.Yaw, headPitch = _autonomyGaze.Pitch, bodyOwner = "existing-animation", physicalHandoff = false };

    private void LogAutonomy(string reason)
    {
        _log?.Write("autonomy", new { reason, state = AutonomySnapshot(), motion = _motion.State.ToString(), x = _motion.Pose.X });
        if (_tray != null) _tray.Tooltip = _autonomy.Enabled && _walkPaused
            ? "活动已暂停：拖回任务栏上方，或右键关闭后重新开启自主活动"
            : _autonomy.Enabled
            ? "Blockmate · 自主活动中，单击托盘图标打开应用菜单"
            : "Blockmate · 自主活动已暂停，右键角色可恢复";
    }

}
