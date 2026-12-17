using Godot;
using DesktopPet.Diagnostics;
using DesktopPet.Rendering;
using DesktopPet.Windows;
using DesktopPet.Input;
using DesktopPet.Animation;
using DesktopPet.Physics;
using DesktopPet.JointPreview;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Point = System.Drawing.Point;

namespace DesktopPet;

public partial class Probe : Node
{
    private ProbeLog? _log;
    private WindowRegion? _region;
    private DesktopEnvironment? _desktop;
    private DragReleaseGuard? _releaseGuard;
    private readonly DragSession _drag = new(ProbeConfig.DragThresholdPixels);
    private readonly GrabSession _grabSession = new();
    private GrabTrajectory? _trajectory;
    private PhysicsGrabDriver? _physicsGrab;
    private bool _grabDiagnostics;
    private IDesktopView? _view;
    private World3D? _physicsWorld;
    private StatusIndicator? _tray;
    private PopupMenu? _menu;
    private bool _clipped = true;
    private bool _quitting;
    private int _lastHealthMinute = -1;
    private bool _menuOpen => false; // Release menu runs independently of simulation.
    private bool _pressed;
    private bool _userHidden;
    private bool _hidden;
    private DesktopSnapshot? _desktopSnapshot;
    private double _desktopPollTime;
    private bool _regionDirty = true;
    private double _sampleTime;
    private long _physicsTickStamp=Stopwatch.GetTimestamp();
    private double _physicsTraceTime;
    private int _physicsTraceSamples;
    private readonly Stopwatch _lifetime = Stopwatch.StartNew();
    private double _quitAfter;
    private long _downCount;
    private long _upCount;
    private readonly List<double> _frameMs = new();
    private readonly List<double> _wallFrameMs = new();
    private long _renderFrameStamp;
    private bool _walking;
    private bool _walkPaused;
    private bool _walkSkipFrame;
    private readonly PetMotion _motion = new();
    private Point _walkOrigin;
    private bool _picking;
    private bool _candidateRendering;

    public override void _Ready()
    {
        try
        {
            _log = new ProbeLog();
            _autonomy = new(_autonomySeed);
            if (DisplayServer.GetName() != "Windows") throw new PlatformNotSupportedException("Run the probe in a real Windows window; headless cannot validate this stage.");
            Engine.MaxFps = ProbeConfig.FramesPerSecond;
            _activePhysicsRate = Engine.PhysicsTicksPerSecond;
            // Native release ownership must advance with each Windows message.
            // Deferring an old up until after a new native down can cancel the new gesture.
            Godot.Input.UseAccumulatedInput = false;
            if (ProjectSettings.GetSetting("input_devices/buffering/agile_event_flushing", false).AsBool())
                throw new InvalidOperationException("The desktop input probe requires immediate input dispatch.");
            var window = GetWindow();
            if (OperatingSystem.IsWindows())
                _requestedShutdown = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Blockmate.Quit." + System.Environment.ProcessId);
            var clientSize = window.Size;
            var hwnd = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle, window.GetWindowId());
            _log.Write("window-before-style", ProbeLog.WindowFocus(hwnd, window));
            if (!window.Unfocusable) throw new InvalidOperationException("NoFocus must be enabled before configuring the desktop window.");
            // Godot 4.7.2 applies initial Borderless before NoFocus. Deferring styles
            // prevents that initialization path from showing an activatable window.
            window.Borderless = true;
            window.Unresizable = true;
            window.AlwaysOnTop = true;
            // Removing the frame can enlarge the client area; keep the requested size.
            window.Size = clientSize;
            window.TransparentBg = true;
            ResidentShell.ConfigureWindow(hwnd);
            window.CloseRequested += () => Quit("window-close");
            window.SizeChanged += () => { EndInteraction("viewport-size-change"); InvalidatePhysics("viewport-size-change"); _regionDirty = true; ClearPickFeedback(); };
            _log.Write("window-after-style", ProbeLog.WindowFocus(hwnd, window));
            _region = new WindowRegion(hwnd);
            _desktop = new DesktopEnvironment(hwnd);
            _releaseGuard = new DragReleaseGuard(hwnd);
            _desktop.MoveClient(_desktop.Read().ClientBounds.Location);
            var standalone = OS.GetCmdlineUserArgs().Length == 0;
            var initialMode = standalone ? 6 : 2;
            var rotate = false;
            var walk = false;
            var autonomous = standalone;
            string? previewSkinPath = standalone
                ? Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, "assets", "default.png") : null;
            var pick = false;
            var grab = false;
            var physics = false;
            foreach (var argument in OS.GetCmdlineUserArgs())
            {
                if (argument == "--alpha") initialMode = 0;
                else if (argument == "--single") initialMode = 1;
                else if (argument == "--character") initialMode = 6;
                else if (argument == "--candidate") { initialMode = 6; _candidateRendering = true; }
                else if (argument == "--rotate") rotate = true;
                else if (argument == "--walk") walk = true;
                else if (argument == "--autonomous") { autonomous = true; initialMode = 6; }
                else if (argument.StartsWith("--preview-skin=")) previewSkinPath = argument[15..];
                else if (argument == "--pick") { initialMode = 6; pick = true; }
                else if (argument == "--grab") { initialMode = 6; grab = true; }
                else if (argument is "--physics" or "--physics-grab" or "--ragdoll" or "--ragdoll-seams")
                {
                    if (physics) throw new ArgumentException("Choose a single physics mode.");
                    initialMode=argument switch { "--physics" => 15, "--physics-grab" => 16, "--ragdoll" => 17, _ => 18 };
                    physics=true;
                }
                else if (argument.StartsWith("--quit-after=") && double.TryParse(argument[13..], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds > 0) _quitAfter = seconds;
                else throw new ArgumentException($"Unknown or invalid probe argument: {argument}");
            }
            if (autonomous && (pick || walk || grab || physics || _candidateRendering || rotate))
                throw new ArgumentException("Autonomous mode uses the desktop character without diagnostic modes.");
            if (autonomous && previewSkinPath == null)
                throw new ArgumentException("A1 requires its explicit local preview skin. Use the autonomy launcher; the old placeholder is not a fallback.");
            if (previewSkinPath != null)
            {
                if (!autonomous) throw new ArgumentException("--preview-skin requires --autonomous.");
                LoadAutonomyPreviewSkin(previewSkinPath);
            }
            if ((pick ? 1 : 0) + (walk ? 1 : 0) + (grab ? 1 : 0) + (physics ? 1 : 0) > 1)
                throw new ArgumentException("Use one mode: --pick, --grab, --walk, --physics, --physics-grab, --ragdoll or --ragdoll-seams.");
            if (_candidateRendering && (grab || physics || initialMode != 6))
                throw new ArgumentException("--candidate supports character display, --walk or --pick; it has no physical or legacy grab binding.");
            _view = initialMode == 6 ? CreateCharacterView() : new CubeView(this);
            _view.Rotating = rotate;
            BuildTray(hwnd, previewSkinPath);
            _view.Step(0);
            GetWindow().Title = "Blockmate";
            _log.Write("startup", new { godot = Engine.GetVersionInfo().ToString(), runtime = RuntimeInformation.FrameworkDescription,
                os = RuntimeInformation.OSDescription, processId = System.Environment.ProcessId, hwnd = (long)hwnd,
                gpu = RenderingServer.GetVideoAdapterName(), driver = RenderingServer.GetCurrentRenderingDriverName(),
                renderer = RenderingServer.GetCurrentRenderingMethod(), window = _region.Snapshot,
                viewport = GetViewport().GetVisibleRect().Size.ToString(), resources = ProbeLog.Resources() });
            SetMode(initialMode);
            UpdateDesktop();
            if (walk) StartWalk();
            if (pick) SetPicking(true);
            if (grab) SetGrabbing(true);
            if (autonomous) SetAutonomy(true);
        }
        catch (Exception error) { Fail(error); }
    }

    private void BuildTray(nint hwnd, string? previewSkinPath)
    {
        _menu = new PopupMenu { Name = "ProbeMenu", ForceNative = true, PreferNativeMenu = true };
        AddChild(_menu);
        _menu.AddCheckItem("自主活动：散步 / 观察 / 休息", 21);
        _menu.AddSeparator();
        _menu.AddItem("1. Alpha only (NO input region)", 0);
        _menu.AddItem("2. Single cube + input region", 1);
        _menu.AddItem("3. Two cubes + gap", 2);
        _menu.AddItem("4. Steve standing", 6);
        _menu.AddItem("候选网格显示（仅点击诊断）", 19);
        _menu.AddItem("回退旧六块显示", 20);
        _menu.AddItem("向右走（当前位置）", 10);
        _menu.AddItem("向左走（当前位置）", 12);
        _menu.AddItem("收步并面向我", 11);
        _menu.AddItem("从左侧演示往返", 8);
        _menu.AddItem("Steve: front / side / back", 7);
        _menu.AddCheckItem("部位命中诊断（不拖动）", 13);
        _menu.AddCheckItem("抓取会话诊断（无物理）", 14);
        _menu.AddItem("单刚体落下／重播（无抓取）", 15);
        _menu.AddItem("单刚体提起／甩出验证（非史蒂夫）", 16);
        _menu.AddItem("六部件三维落地／重播（暂不抓取）", 17);
        _menu.AddItem("颈髋接缝预览／重播（暂不抓取）", 18);
        _menu.AddSeparator();
        _menu.AddCheckItem("Rotate model", 3);
        _menu.AddCheckItem("Hide model (keep tray)", 4);
        _menu.AddItem("Reset to primary screen", 5);
        _menu.AddSeparator();
        _menu.AddItem("Exit probe", 9);
        _menu.IdPressed += id => {
            try
            {
                _pendingManualDirection = null;
                if (id is not (21 or 4 or 9)) DisableAutonomy("manual-command");
                if (id == 21) SetAutonomy(!_autonomy.Enabled);
                else if (id == 9) Quit("tray-exit");
                else if (id == 19) SetCandidateRendering(true);
                else if (id == 20) SetCandidateRendering(false);
                else if (id == 8) StartWalk();
                else if (id == 10) RequestManualWalk(1);
                else if (id == 12) RequestManualWalk(-1);
                else if (id == 11) RequestWalkStop("tray-request");
                else if (id == 13) SetPicking(!_picking);
                else if (id == 14) SetGrabbing(!_grabDiagnostics);
                else if (id == 4) SetUserHidden(!_userHidden);
                else if (id == 5)
                {
                    EndInteraction("reset-position");
                    ClearPickFeedback();
                    var snapshot = _desktop!.Read();
                    _desktop.MoveClient(new Point(snapshot.WorkArea.Left + (snapshot.WorkArea.Width - snapshot.ClientBounds.Width) / 2,
                        snapshot.WorkArea.Top + (snapshot.WorkArea.Height - snapshot.ClientBounds.Height) / 2));
                    _log!.Write("position-reset", new { origin = _desktop.Read().ClientBounds.Location });
                    RebaseWalk("position-reset");
                }
                else if (id == 3 && _view != null)
                {
                    EndInteraction("rotation-change");
                    if (_walking) SetMode(6);
                    ClearPickFeedback();
                    _view.Rotating = !_view.Rotating;
                    _menu.SetItemChecked(_menu.GetItemIndex(3), _view.Rotating);
                    _log!.Write("rotation", new { enabled = _view.Rotating });
                }
                else if (id == 7)
                {
                    if (_view is not ICharacterView || _walking) SetMode(6);
                    EndInteraction("character-view-change");
                    _view!.Rotating = false;
                    _menu.SetItemChecked(_menu.GetItemIndex(3), false);
                    _characterYaw = (_characterYaw + 90) % 360;
                    ((ICharacterView)_view).SetYaw(_characterYaw);
                    ClearPickFeedback();
                    _regionDirty = true;
                    _log!.Write("character-view", new { yaw = _characterYaw });
                }
                else SetMode((int)id);
            }
            catch (Exception error) { Fail(error); }
        };
        // Distribution includes the same artwork as the launcher's embedded icon.
        using var icon = LoadResidentIcon(previewSkinPath);
        DisplayServer.SetIcon(icon);
        _tray = new StatusIndicator { Name = "Tray", Icon = ImageTexture.CreateFromImage(icon),
            Tooltip = "Blockmate · 单击打开应用菜单", Visible = true };
        AddChild(_tray);
        // Do not bind StatusIndicator.Menu: it opens the native menu before our
        // code can preserve the foreground window, leaving the no-focus pet active.
        _tray.Pressed += (button, screen) => {
            if (_quitting || _releaseMenu.Busy) return;
            if (button == (long)MouseButton.Left || button == (long)MouseButton.Right)
                ShowPetMenu(screen, tray: true);
        };
        _menu.SetItemChecked(_menu.GetItemIndex(3), _view!.Rotating);
        BuildAutonomyMenu();
    }

    private float _characterYaw;

    private void SetGrabbing(bool enabled)
    {
        if (enabled && _candidateRendering)
            throw new InvalidOperationException("Return to the old six-box display before using its grab diagnostic.");
        EndInteraction("grab-mode-change");
        if (enabled)
        {
            SetMode(6);
            _view!.Rotating = false;
            _menu!.SetItemChecked(_menu.GetItemIndex(3), false);
        }
        _grabDiagnostics = enabled;
        _menu!.SetItemChecked(_menu.GetItemIndex(14), enabled);
        ClearPickFeedback();
        _log!.Write("grab-mode", new { enabled, physicalBinding = "none", poseOwner = "animation" });
    }

    private void BeginGrab(Vector2 position)
    {
        // Drain before arming: a completed A may still own a queued release when B arrives.
        DrainGrabRelease();
        if (_grabSession.Current.HasValue || _releaseGuard!.IsArmed) return;
        if (PickPart(position) is not { } picked) return;
        if (!_releaseGuard.Begin())
        {
            ClearPickFeedback();
            _log!.Write("grab-rejected", new { reason = "no-owned-native-down-or-release-guard-not-ready" });
            return;
        }
        var id = _releaseGuard.NativeGestureId;
        if (!_grabSession.Begin(id, picked.Hit, picked.Pointer))
        {
            ClearPickFeedback();
            _releaseGuard.Cancel(id, _desktop!.IsPrimaryButtonDown());
            _log!.Write("grab-rejected", new { id, reason = "duplicate-or-stale-native-gesture" });
            return;
        }
        var anchor = _grabSession.Current!.Value;
        var mapping = ScreenSceneMap.Capture(((SteveView)_view!).Camera, anchor,
            _desktop!.Read().ClientBounds.Size, GetViewport().GetVisibleRect().Size);
        _trajectory = new GrabTrajectory(anchor, mapping);
        LogGrab("grab-begin", anchor, "owned-down");
        _tray!.Tooltip = $"会话 {id}：{picked.Hit.PartId}\n固定局部点 {picked.Hit.MeshLocalPoint}\n正在记录轨迹；无受力、无拖动";
        SampleGrab();
    }

    private void DrainGrabRelease()
    {
        if (_releaseGuard!.TryTakeRelease(out var id, out var point, out var timestamp))
            FinishGrab(id, "guard-release", false, point, timestamp);
    }

    private void UpdateGrab()
    {
        DrainGrabRelease();
        var buttonDown = _desktop!.IsPrimaryButtonDown();
        if (!buttonDown) CompletePolledGrabRelease();
        else if (_grabSession.Current.HasValue) SampleGrab();
        if (!_grabSession.Current.HasValue && _releaseGuard!.IsArmed && !buttonDown)
            _releaseGuard.Cancel(_releaseGuard.NativeGestureId, false);
    }

    private void CompletePolledGrabRelease()
    {
        // The hook can publish between the first drain and the physical-button
        // query. Prefer that paired endpoint before falling back to unknown up.
        DrainGrabRelease();
        if (_grabSession.Current is { } anchor) EndGrab(anchor.Id, "button-up-poll", false);
    }

    private void SampleGrab()
    {
        if (!_desktop!.TryGetCursor(out var point)) { EndInteraction("cursor-unavailable"); return; }
        _trajectory?.Record(point, Stopwatch.GetTimestamp());
    }

    private void EndGrab(long expectedId, string reason, bool keepWaiting) =>
        FinishGrab(expectedId, reason, keepWaiting, null, 0);

    private void FinishGrab(long expectedId, string reason, bool keepWaiting, Point? releasePoint, long timestamp)
    {
        // Clear ownership BEFORE Cancel, which can synchronously dispatch an engine up.
        if (_grabSession.End(expectedId) is not { } anchor) return;
        var trajectory = _trajectory;
        _trajectory = null;
        ClearPickFeedback();
        _releaseGuard!.Cancel(expectedId, keepWaiting);
        LogGrab("grab-end", anchor, reason);
        if (trajectory == null) return;
        var result = trajectory.Finish(reason, releasePoint, timestamp);
        _log!.Write("grab-trajectory", result.LogData);
        var unavailable = result.Estimate.Reason switch {
            "untrusted-release-endpoint" => "已取消或没有可靠松手末点",
            "insufficient-samples" or "insufficient-span" => "有效采样不足，请按住移动片刻再松开",
            "sampling-gap" => "采样间隔过长",
            "pointer-jump" => "检测到鼠标位置跳变",
            _ => "采样数据异常，请查看日志"
        };
        if (_tray != null && _grabDiagnostics)
            _tray.Tooltip = result.Estimate.Valid
                ? $"松手估速 {result.Estimate.Velocity.Length():F0} 像素/秒{(result.Estimate.Clamped ? "（已限幅）" : "")}\n仅诊断，没有施力"
                : $"本次估速不可用：{unavailable}\n仅诊断，没有施力";
    }

    private void LogGrab(string kind, GrabAnchor anchor, string reason)
    {
        static float[] V3(Vector3 p) => [p.X, p.Y, p.Z];
        _log!.Write(kind, new { sessionId = anchor.Id, partId = anchor.Hit.PartId, reason,
            meshLocalPoint = V3(anchor.Hit.MeshLocalPoint), pivotLocalPoint = V3(anchor.Hit.PivotLocalPoint),
            pressScreenPixels = new[] { anchor.PressPoint.Screen.X, anchor.PressPoint.Screen.Y },
            physicalBinding = "none", massCenter = (object?)null, poseOwner = "animation",
            guardArmed = _releaseGuard!.IsArmed, foreground = ProbeLog.Foreground });
    }

    private void SetPicking(bool enabled)
    {
        EndInteraction("pick-mode-change");
        if (enabled)
        {
            SetMode(6);
            _view!.Rotating = false;
            _menu!.SetItemChecked(_menu.GetItemIndex(3), false);
        }
        _picking = enabled;
        _menu!.SetItemChecked(_menu.GetItemIndex(13), enabled);
        ClearPickFeedback();
        _log!.Write("pick-mode", new { enabled, physicalBinding = "none", poseOwner = "animation" });
    }

    private void ClearPickFeedback()
    {
        if (_view is ICharacterView character) character.ClearPick();
        if (_tray != null) _tray.Tooltip = _grabDiagnostics
            ? "抓取轨迹诊断：按住记录、松开估速；无受力、无拖动"
            : _view is CandidateSteveView ? "候选显示：单击闪绿并记录真实表面；无拖拽/物理，托盘可回退旧显示"
            : _picking
            ? "部位命中诊断：按下取样，绿色部件／黄色落点；不拖动、无物理绑定"
            : _physicsGrab != null ? "单盒物理验证：按住方块移动提起，松手释放；右键托盘重播／退出"
            : _view is RagdollView { LimitedSeams:true } ? "颈髋接缝预览：有限弯曲，暂不抓取；右键托盘重播／退出"
            : _view is RagdollView ? "六部件三维验证：低速落地，暂不抓取；右键托盘重播／退出"
            : _view is PhysicsDesktopView ? "单刚体物理验证：自动落下，无鼠标抓取；右键托盘重播／退出"
            : "Blockmate · 单击打开应用菜单";
    }

    private ICharacterView CreateCharacterView() => _candidateRendering ? new CandidateSteveView(this) : new SteveView(this, _autonomyPreviewSkin) {TorsoProfile=_wearProfile};

    private void SetCandidateRendering(bool enabled)
    {
        _candidateRendering = enabled;
        SetMode(6);
        ClearPickFeedback();
        _log!.Write("character-rendering", new { candidate = enabled, skin = "self-made-assets/steve/skin.png", physicalBinding = "none" });
    }

    // Visible surface coordinates are intentionally not converted to the old
    // PartHit box/pivot or a physical COM. Those contracts belong to a later stage.
    private SurfaceHit? PickCandidateSurface(Vector2 viewportPoint)
    {
        if (_view is not CandidateSteveView candidate || _hidden || _menuOpen) return null;
        var snapshot = _desktop!.Read();
        if (!snapshot.InputDesktopAvailable || snapshot.ForegroundFullscreenOnPrimary) return null;
        var viewportSize = GetViewport().GetVisibleRect().Size;
        var pointer = PointerCoordinates.FromViewport(viewportPoint, snapshot.ClientBounds, viewportSize);
        var hit = candidate.Pick(viewportPoint, snapshot.ClientBounds.Size, viewportSize);
        candidate.ClearPick();
        static float[] V3(Vector3 p) => [p.X, p.Y, p.Z];
        _log!.Write("surface-pick", new { hit = hit.HasValue,
            viewportPoint = new[] { pointer.Viewport.X, pointer.Viewport.Y },
            screenPointPixels = new[] { pointer.Screen.X, pointer.Screen.Y },
            surface = hit is { } h ? new { h.PieceId, h.BodyPartId, h.TriangleIndex,
                meshLocalPoint = V3(h.MeshLocalPoint), scenePoint = V3(h.ScenePoint), sceneNormal = V3(h.SceneNormal) } : null,
            physicalBinding = "none", massCenter = (object?)null, poseOwner = "animation", foreground = ProbeLog.Foreground });
        if (hit is { } selected)
        {
            candidate.Flash(viewportPoint);
            _tray!.Tooltip = $"命中 {selected.BodyPartId} / {selected.PieceId} 面 {selected.TriangleIndex}\n仅表面诊断，无抓取约束";
        }
        return hit;
    }

    private (PartHit Hit, PointerCoordinates Pointer)? PickPart(Vector2 viewportPoint)
    {
        var snapshot = _desktop!.Read(); // Do not use the 250ms desktop polling cache.
        if (!snapshot.InputDesktopAvailable || snapshot.ForegroundFullscreenOnPrimary) return null;
        var viewportSize = GetViewport().GetVisibleRect().Size;
        var pointer = PointerCoordinates.FromViewport(viewportPoint, snapshot.ClientBounds, viewportSize);
        var character = (SteveView)_view!;
        var hit = character.Pick(viewportPoint, snapshot.ClientBounds.Size, viewportSize);
        character.ShowPick(hit);
        static float[] V3(Vector3 p) => [p.X,p.Y,p.Z];
        static float[] V2(Vector2 p) => [p.X,p.Y];
        _log!.Write("part-pick", new { hit = hit.HasValue,
            viewportPoint = V2(pointer.Viewport), clientPointPixels = V2(pointer.Client), screenPointPixels = V2(pointer.Screen),
            clientBounds = snapshot.ClientBounds, viewportSize = V2(viewportSize), dpi = snapshot.WindowDpi,
            part = hit is { } h ? new { id = h.PartId, meshLocalPoint = V3(h.MeshLocalPoint),
                pivotLocalPoint = V3(h.PivotLocalPoint), scenePoint = V3(h.ScenePoint), sceneNormal = V3(h.SceneNormal),
                sceneGeometricCenter = V3(h.SceneGeometricCenter) } : null,
            physicalBinding = "none", massCenter = (object?)null, poseOwner = "animation",
            coordinateNote = "scene units; mesh local origin at box center, pivot local at neck/shoulder/hip; geometric center is NOT mass COM",
            foreground = ProbeLog.Foreground });
        if (hit is { } selected)
            _tray!.Tooltip = $"命中 {selected.PartId}\n网格局部点 {selected.MeshLocalPoint}\n无物理绑定；绿色为部件，黄色为表面落点";
        else ClearPickFeedback(); // Native polygon rounding may deliver a pixel just outside the exact surface.
        return hit is { } result ? (result, pointer) : null;
    }

    private void SetMode(int mode)
    {
        if (mode is not (0 or 1 or 2 or 6 or 15 or 16 or 17 or 18)) throw new ArgumentOutOfRangeException(nameof(mode));
        var snapshot = _desktop!.Read();
        // Reject before destroying the old view; the tray must remain usable.
        if (mode is 15 or 16 or 17 or 18 && !EnsurePhysicsWorkArea(snapshot)) return;
        DisableAutonomy("mode-change");
        _pendingManualDirection = null;
        _autonomyPose = false;
        _autonomyGaze.Reset();
        EndInteraction("mode-change");
        _physicsGrab=null;
        _picking = false;
        _grabDiagnostics = false;
        _menu!.SetItemChecked(_menu.GetItemIndex(13), false);
        _menu.SetItemChecked(_menu.GetItemIndex(14), false);
        ClearPickFeedback();
        _walking = false;
        _walkPaused = false;
        _walkSkipFrame = false;
        _motion.Reset();
        _clipped = mode != 0;
        if (_view == null || mode is 15 or 16 or 17 or 18 || _view is PhysicsDesktopView
            || (mode == 6) != (_view is ICharacterView)
            || mode == 6 && _candidateRendering != (_view is CandidateSteveView))
        {
            var rotating = _view?.Rotating ?? false;
            _view?.Dispose();
            _view = null; // A failed replacement must not leave an already-disposed view for shutdown.
            var world = mode is 15 or 16 or 17 or 18 ? _physicsWorld ??= new World3D() : null;
            _view = mode is 17 or 18 ? new RagdollView(this,snapshot.WorkArea,limitedSeams:mode==18,sharedWorld:world)
                : mode is 15 or 16 ? new PhysicsView(this,snapshot.WorkArea,world) : mode == 6 ? CreateCharacterView() : new CubeView(this);
            if (mode==16) _physicsGrab=new PhysicsGrabDriver((PhysicsView)_view);
            _view.Rotating = rotating;
            _characterYaw = 0;
            if (mode is 15 or 16 or 17 or 18) _desktopSnapshot = snapshot;
        }
        if (_view is CubeView cubes) cubes.TwoCubes = mode != 1;
        if (_view is ICharacterView character) character.SetYaw(_characterYaw);
        _view.Step(0);
        // Diagnostic rotation can have a different silhouette. Return its full
        // viewport to the work area when leaving the bounded walking controller.
        _desktop!.MoveClient(_desktop.Read().ClientBounds.Location);
        if (!_clipped && !_hidden) _region!.Clear();
        _regionDirty = true;
        _menu.SetItemDisabled(_menu.GetItemIndex(3),mode is 15 or 16 or 17 or 18);
        _menu.SetItemDisabled(_menu.GetItemIndex(14), _candidateRendering);
        if (_view is PhysicsDesktopView bodyView)
        {
            _physicsTickStamp=Stopwatch.GetTimestamp();
            _physicsTraceTime=0; _physicsTraceSamples=0;
            SynchronizePhysicsWindow(bodyView);
            UpdateDesktop();
            bodyView.SetPaused(_hidden || _menuOpen);
            _log!.Write("physics-start",bodyView.Snapshot());
            ClearPickFeedback();
        }
        else UpdateDesktop(); // Leaving an invalid physics field can restore visibility.
        _log!.Write("mode", new { mode, clipped = _clipped, twoCubes = _view is CubeView { TwoCubes: true },
            character = _view is ICharacterView, candidate = _view is CandidateSteveView, rotating = _view.Rotating });
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_quitting) return;
        var now=Stopwatch.GetTimestamp();
        var elapsed=(now-_physicsTickStamp)/(double)Stopwatch.Frequency;
        _physicsTickStamp=now;
        // Godot caps rendered delta after a stall. Inspect wall time before the
        // next solver step, rather than trusting that capped animation delta.
        try
        {
            if (elapsed>ProbeConfig.PhysicsStallSeconds && _view is PhysicsDesktopView { Paused:false })
                InvalidatePhysics("physics-wall-clock-stall");
            if (_view is RagdollView { LimitedSeams:true, Paused:false } ragdoll
                && ragdoll.MaximumSeamEnvelope() > ProbeConfig.RagdollSeamBand)
                InvalidatePhysics("ragdoll-seam-envelope-exceeded");
            if (elapsed > ProbeConfig.PhysicsStallSeconds && _loopGesture != 0)
                EndLoopGesture("physics-wall-clock-stall");
            StepLoopPhysics(delta);
            UpdatePhysicsGrab(delta);
        }
        catch(Exception error) { Fail(error); }
    }

    public override void _Process(double delta)
    {
        if (_quitting || _view == null || _region == null) return;
        try
        {
            DispatchPetMenu();
            if (_quitting) return;
            var renderStamp = Stopwatch.GetTimestamp();
            var wallSeconds = _renderFrameStamp == 0 ? 0 : (renderStamp - _renderFrameStamp) / (double)Stopwatch.Frequency;
            _renderFrameStamp = renderStamp;
            if (wallSeconds > 0) _wallFrameMs.Add(wallSeconds * 1000);
            if (_autonomyPose && wallSeconds > .25)
            {
                SuspendAutonomy("wall-clock-stall");
                _walkSkipFrame = true;
            }
            bool skipActivity = !double.IsFinite(delta) || delta < 0 ||
                delta > ProbeConfig.PhysicsStallSeconds || wallSeconds > ProbeConfig.PhysicsStallSeconds;
            if (skipActivity)
            {
                DiscardStaleFrame(delta, wallSeconds);
                delta = 0;
            }
            _desktopPollTime += delta;
            if (_desktopPollTime >= ProbeConfig.DesktopPollSeconds)
            {
                if (_requestedShutdown?.WaitOne(0) == true) { Quit("maintenance-exit"); return; }
                UpdateDesktop();
                _desktopPollTime = 0;
            }
            if (LoopOwnsPose) RenderLoopPose();
            else if (_view is PhysicsDesktopView physicsView)
            {
                if (physicsView.Invalidated && !_hidden) UpdateDesktop();
                if (!_hidden) SynchronizePhysicsWindow(physicsView);
                if (!_hidden && !physicsView.Paused && _physicsTraceSamples<ProbeConfig.PhysicsTraceSampleCount)
                {
                    _physicsTraceTime+=delta;
                    if(_physicsTraceTime>=ProbeConfig.PhysicsTraceIntervalSeconds)
                    {
                        _log!.Write("physics-motion",physicsView.Snapshot());
                        if (_physicsGrab?.SessionId != null) _log.Write("physics-grab-motion",_physicsGrab.Snapshot());
                        _physicsTraceTime=0; _physicsTraceSamples++;
                    }
                }
                // Do not open a moving-window drag, but preserve old owed-up cleanup.
                if (_physicsGrab == null && _releaseGuard!.IsArmed && !_desktop!.IsPrimaryButtonDown()) _releaseGuard.Cancel(false);
            }
            else if (_grabDiagnostics) UpdateGrab();
            else UpdateDrag();
            if (!skipActivity && !LoopOwnsPose && !AdvancePeek(delta) && !AdvanceSeat(delta))
            {
                AdvanceAutonomy(delta);
                AdvanceWalk(delta);
                CompleteManualWalkRequest();
            }
            SampleLoopTarget(delta);
            // A stable silhouette keeps the grabbed point attached during this input probe.
            var rotating = _view.Rotating;
            var held = _pressed || _grabSession.Current.HasValue;
            if (held || _hidden) _view.Rotating = false;
            _view.Step(_hidden ? 0 : delta);
            _view.Rotating = rotating;
            if (!_hidden && (_regionDirty || _view is PhysicsDesktopView || _clipped && rotating && !held)) RebuildRegion();
            PacePresentation(delta, wallSeconds);
            _frameMs.Add(delta * 1000);
            _sampleTime += delta;
            if (_sampleTime >= ProbeConfig.SampleSeconds)
            {
                if ((int)(_lifetime.Elapsed.TotalSeconds / 60) != _lastHealthMinute)
                {
                    _lastHealthMinute = (int)(_lifetime.Elapsed.TotalSeconds / 60);
                    _log!.Write("health", new { hidden = _hidden, owner = LoopOwner, resources = ProbeLog.Resources() });
                }
                _frameMs.Sort();
                _wallFrameMs.Sort();
                _log!.Write("sample", new { frames = _frameMs.Count, p50Ms = _frameMs[_frameMs.Count / 2],
                    p95Ms = _frameMs[(int)(_frameMs.Count * 0.95)], maxMs = _frameMs[^1], region = _region.Snapshot,
                    wallFrames = _wallFrameMs.Count,
                    wallP50Ms = _wallFrameMs.Count > 0 ? _wallFrameMs[_wallFrameMs.Count / 2] : 0,
                    wallP95Ms = _wallFrameMs.Count > 0 ? _wallFrameMs[(int)(_wallFrameMs.Count * .95)] : 0,
                    wallMaxMs = _wallFrameMs.Count > 0 ? _wallFrameMs[^1] : 0,
                    downCount = _downCount, upCount = _upCount, hidden = _hidden, rotating = _view.Rotating,
                    dragActive = _drag.Active, guardArmed = _releaseGuard!.IsArmed,
                    grabSessionId = _grabSession.Current?.Id,
                    physics = (_view as PhysicsDesktopView)?.Snapshot(),
                    physicsGrab = _physicsGrab?.Snapshot(),
                    autonomy = AutonomySnapshot(),
                    motion = _walking ? new { state = _motion.State.ToString(), _motion.Direction, _motion.Patrol, _motion.Pose } : null,
                    resources = ProbeLog.Resources() });
                _frameMs.Clear();
                _wallFrameMs.Clear();
                _sampleTime = 0;
            }
            // Godot can cap delta while hidden; diagnostic deadlines use wall time.
            if (_quitAfter > 0 && _lifetime.Elapsed.TotalSeconds >= _quitAfter) Quit("timed-smoke-check");
        }
        catch (Exception error) { Fail(error); }
    }

    private void BeginPhysicsGrab(Vector2 position)
    {
        DrainPhysicsGrabRelease();
        if (_physicsGrab == null) return;
        if (_view is not PhysicsView { Paused:false, Invalidated:false } view)
        {
            // Invalidation precedes the next visibility poll. A down arriving
            // in that gap still belongs to Godot and needs its matching cleanup.
            _releaseGuard!.Cancel(false);
            return;
        }
        if (_physicsGrab.SessionId.HasValue || _releaseGuard!.IsArmed) return;
        var desktop=_desktop!.Read();
        var hit=PartPicker.Pick(view.Camera,[view.Mesh],position);
        if (!desktop.InputDesktopAvailable || desktop.ForegroundFullscreenOnPrimary || hit == null || !_releaseGuard.Begin())
        { _releaseGuard.Cancel(false); return; }
        var pointer=PointerCoordinates.FromViewport(position,desktop.ClientBounds,GetViewport().GetVisibleRect().Size);
        var id=_releaseGuard.NativeGestureId;
        if (!_physicsGrab.Begin(id,hit.Value.ScenePoint,pointer.Screen))
        { _releaseGuard.Cancel(id,false); return; }
        _physicsTraceSamples=0; _physicsTraceTime=0;
        _log!.Write("physics-grab-begin",_physicsGrab.Snapshot());
    }

    private void DrainPhysicsGrabRelease()
    {
        if (_releaseGuard!.TryTakeRelease(out var id,out _,out _))
            FinishPhysicsGrab(id,"guard-release",false);
    }

    private void UpdatePhysicsGrab(double delta)
    {
        if (_physicsGrab == null) return;
        // GetAsyncKeyState returning zero can mean an unavailable input desktop,
        // not a genuine release. Check availability before interpreting it.
        if (!EnsurePhysicsInputDesktop(_desktop!.IsInputDesktopAvailable())) return;
        DrainPhysicsGrabRelease();
        var down=_desktop!.IsPrimaryButtonDown();
        if (!down)
        {
            DrainPhysicsGrabRelease(); // Prefer a paired up published during the button read.
            if (_physicsGrab.SessionId is { } released) FinishPhysicsGrab(released,"button-up-poll",false);
            if (_releaseGuard!.IsArmed) _releaseGuard.Cancel(_releaseGuard.NativeGestureId,false);
            return;
        }
        if (_physicsGrab.SessionId is not { } id) return;
        if (_hidden || _menuOpen || _view is not PhysicsView { Paused:false }
            || !_desktop.TryGetCursor(out var point))
        { FinishPhysicsGrab(id,"input-or-view-unavailable",true); return; }
        var wasDragging=_physicsGrab.Dragging;
        _physicsGrab.Step(new Vector2(point.X,point.Y),delta);
        if (_physicsGrab.Fault != null)
        {
            _releaseGuard!.Cancel(id,true);
            _log!.Write("physics-grab-cancel",new { id, reason=_physicsGrab.Fault, state=_physicsGrab.Snapshot() });
        }
        else if (!wasDragging && _physicsGrab.Dragging)
            _log!.Write("physics-grab-active",_physicsGrab.Snapshot());
    }

    private void FinishPhysicsGrab(long id,string reason,bool keepWaiting)
    {
        if (_physicsGrab?.SessionId != id) return;
        var before=_physicsGrab.Snapshot();
        _physicsGrab.End(id); // Clear owner before native cleanup can reenter _Input.
        _releaseGuard!.Cancel(id,keepWaiting);
        _log!.Write("physics-grab-end",new { id, reason, before, after=_physicsGrab.Snapshot() });
    }

    private void SynchronizePhysicsWindow(PhysicsDesktopView view)
    {
        var size = _desktop!.Read().ClientBounds.Size;
        var actual = _desktop.MoveClient(view.DesiredClientOrigin(size));
        view.ConfigureClient(new System.Drawing.Rectangle(actual,size));
    }

    private void InvalidatePhysics(string reason)
    {
        if (_view is not PhysicsDesktopView view || view.Invalidated) return;
        EndInteraction(reason);
        view.Invalidate();
        _log!.Write("physics-invalidated",new { reason, state=view.Snapshot() });
        if (_tray != null) _tray.Tooltip="物理验证已安全暂停；右键托盘重新选择对应物理模式";
    }

    private bool EnsurePhysicsInputDesktop(bool available)
    {
        if (available) return true;
        InvalidatePhysics("input-desktop-unavailable");
        _releaseGuard!.Cancel(false); // No release observer may survive a lost desktop.
        UpdateDesktop();
        return false;
    }

    private bool EnsurePhysicsWorkArea(DesktopSnapshot snapshot)
    {
        if (snapshot.WorkArea.Width >= ProbeConfig.PhysicsMinimumWorkAreaPixels
            && snapshot.WorkArea.Height >= ProbeConfig.PhysicsMinimumWorkAreaPixels) return true;
        if (_view is PhysicsDesktopView) InvalidatePhysics("physics-work-area-too-small");
        // A rejected switch from a nonphysics view keeps that mode intact.
        UpdateDesktop();
        _tray!.Tooltip="工作区不足384×384，未启动物理；扩大工作区后右键托盘重播";
        _log!.Write("physics-mode-rejected",new { reason="work-area-too-small", workArea=snapshot.WorkArea,
            minimumPixels=ProbeConfig.PhysicsMinimumWorkAreaPixels });
        return false;
    }

    private void StartWalk()
    {
        SetMode(6);
        _view!.Rotating = false;
        _menu!.SetItemChecked(_menu.GetItemIndex(3), false);
        var snapshot = _desktop!.Read();
        _walkPaused = false;
        _walkSkipFrame = true;
        _walking = true;
        ApplyWalkPose();
        var inset = (int)Math.Ceiling(FrontEdgeClearancePixels);
        _walkOrigin = MoveViewClient(new Point(snapshot.WorkArea.Left + inset - snapshot.ClientBounds.Width / 2,
            snapshot.WorkArea.Bottom - snapshot.ClientBounds.Height));
        _log!.Write("walk-start", new { origin = _walkOrigin, heightPixels = ProbeConfig.CharacterHeightPixels,
            note = "front stance; alternating boundary patrol with planted-corner turns" });
        BeginWalk(1, patrol: true);
    }

    private void StartWalkingHere() => BeginWalk(1, patrol: false);

    private void StartWalkingLeft() => BeginWalk(-1, patrol: false);

    private static double FrontEdgeClearancePixels =>
        TurnMotion.FrontPatrolHalfWidth * SteveView.PixelsPerUnit + ProbeConfig.CharacterEdgePaddingPixels;

    private static double StoppingRoomPixels =>
        WalkMotion.MaximumStoppingDistance * SteveView.PixelsPerUnit + ProbeConfig.CharacterEdgePaddingPixels;

    private void BeginWalk(int direction, bool patrol)
    {
        if (_walking && (_walkPaused || _motion.State != PetState.Idle)) return;
        var snapshot = _desktop!.Read();
        var center = snapshot.ClientBounds.Left + snapshot.ClientBounds.Width / 2.0;
        var leftRoom = center - snapshot.WorkArea.Left - FrontEdgeClearancePixels;
        var rightRoom = snapshot.WorkArea.Right - center - FrontEdgeClearancePixels;
        if (snapshot.ClientBounds.Bottom != snapshot.WorkArea.Bottom
            || (direction > 0 ? rightRoom : leftRoom) < StoppingRoomPixels
            || Math.Min(leftRoom, rightRoom) < 0)
        {
            _log!.Write("walk-start-rejected", new { direction, reason = "place-on-floor-with-turn-and-stop-room-or-replay" });
            return;
        }
        if (!_walking)
        {
            SetMode(6);
            _walkOrigin = snapshot.ClientBounds.Location;
            _walking = true;
        }
        _view!.Rotating = false;
        _menu!.SetItemChecked(_menu.GetItemIndex(3), false);
        if (_autonomyPose && !_autonomy.Enabled)
            _motion.AdoptHeadPose(_autonomyGaze.Yaw, _autonomyGaze.Pitch);
        if (!_motion.Start(direction, patrol)) return;
        _autonomyPose = false;
        _walkSkipFrame = true;
        ApplyWalkPose();
        LogWalkState("start");
    }

    private void RequestWalkStop(string reason)
    {
        if (!_walking) return;
        // Stop also cancels the next patrol departure while already idle.
        _motion.Stop();
        LogWalkState(reason);
    }

    private void ApplyWalkPose()
    {
        var pixels = _motion.Pose.X * SteveView.PixelsPerUnit;
        ((ICharacterView)_view!).ApplyNamedPose(AutonomousPose(), pixels - Math.Floor(pixels));
        _regionDirty = true;
    }

    private Point MoveViewClient(Point desired)
    {
        if (!_walking || _view is not ICharacterView) return _desktop!.MoveClient(desired);
        // Only transparent side padding may leave the screen. Derive the native
        // movement constraint from the same current geometry as hit testing;
        // keep vertical clamping unchanged so the taskbar remains the floor.
        var size = _region!.Snapshot.ClientSize;
        var polygons = _view.Project(size, GetViewport().GetVisibleRect().Size);
        int min = int.MaxValue, max = int.MinValue;
        foreach (var polygon in polygons)
        foreach (var point in polygon)
        {
            min = Math.Min(min, point.X);
            max = Math.Max(max, point.X);
        }
        if (min > max) return _desktop!.MoveClient(desired);
        int left = Math.Max(0, min - ProbeConfig.CharacterEdgePaddingPixels);
        int right = Math.Min(size.Width, max + ProbeConfig.CharacterEdgePaddingPixels + 1);
        return _desktop!.MoveClientWithHorizontalContent(desired, left, right);
    }

    private void LogWalkState(string reason) => _log!.Write("walk-state", new { reason,
        state = _motion.State.ToString(), gait = _motion.GaitState.ToString(), _motion.Direction, _motion.Patrol, _motion.Pose });

    private void AdvanceWalk(double delta)
    {
        if (!_walking || _walkPaused) return;
        if (_hidden || _menuOpen || _pressed || _drag.Active || _releaseGuard!.IsArmed)
        { _walkSkipFrame = true; return; }
        // Native menus can block processing. Never integrate their elapsed time,
        // nor the first frame after a drag/hidden interval, as walking distance.
        if (_walkSkipFrame) { _walkSkipFrame = false; return; }
        var bounds = _desktopSnapshot!.Value;
        var minCenter = bounds.WorkArea.Left + FrontEdgeClearancePixels;
        var maxCenter = bounds.WorkArea.Right - FrontEdgeClearancePixels;
        if (!double.IsFinite(delta) || delta < 0 || delta > 1)
            throw new ArgumentOutOfRangeException(nameof(delta), "Walk delta must be finite and between zero and one second.");
        // A long rendered frame can finish Turning and begin a faster gait.
        // Recheck its planted stopping endpoint before each bounded advance,
        // including the first substep after that state transition. The actual
        // window, mesh and input region are still updated only once per frame.
        var substeps = Math.Max(1, (int)Math.Ceiling(delta * ProbeConfig.FramesPerSecond));
        var step = delta / substeps;
        for (var i = 0; i < substeps; i++)
        {
            if (_motion.State is PetState.Starting or PetState.Walking)
            {
                var nextStopCenter = _walkOrigin.X + bounds.ClientBounds.Width / 2.0
                    + _motion.PredictFrontStopX(step + 1.0 / ProbeConfig.FramesPerSecond) * SteveView.PixelsPerUnit;
                if (nextStopCenter < minCenter || nextStopCenter > maxCenter)
                {
                    _motion.BoundaryStop();
                    LogWalkState("approaching-character-edge");
                }
            }
            var previousState = _motion.State;
            var previousDirection = _motion.Direction;
            _motion.Advance(step);
            if (_motion.State != previousState || _motion.Direction != previousDirection) LogWalkState("transition-complete");
        }
        var pose = _motion.Pose;
        var pixels = pose.X * SteveView.PixelsPerUnit;
        var wholePixels = (int)Math.Floor(pixels);
        var desired = new Point(checked(_walkOrigin.X + wholePixels), _walkOrigin.Y);
        ApplyWalkPose(); // Move and native hit region must use this frame's geometry.
        var actual = MoveViewClient(desired);
        if (actual != desired)
        {
            ApplyWalkPose();
            RebaseWalk("native-clamp", pause: true);
            return;
        }
    }

    private void RebaseWalk(string reason, bool pause = false)
    {
        if (!_walking) return;
        var snapshot = _desktop!.Read();
        var pixels = _motion.Pose.X * SteveView.PixelsPerUnit;
        var previousLeft = _walkOrigin.X + (int)Math.Floor(pixels);
        var displacement = snapshot.ClientBounds.Left - previousLeft;
        var movedTowardEdge = displacement * _motion.Direction > 0;
        _walkOrigin = new Point(snapshot.ClientBounds.Left - (int)Math.Floor(pixels), snapshot.ClientBounds.Top);
        // This phase has no falling/landing. Manual placement above the floor
        // freezes the demonstration until Replay, rather than walking in midair.
        var center = snapshot.ClientBounds.Left + snapshot.ClientBounds.Width / 2.0;
        var leftRoom = center - snapshot.WorkArea.Left - FrontEdgeClearancePixels;
        var rightRoom = snapshot.WorkArea.Right - center - FrontEdgeClearancePixels;
        var remaining = _motion.Direction > 0 ? rightRoom : leftRoom;
        var turnRoom = Math.Min(leftRoom, rightRoom);
        var unsafePlacement = movedTowardEdge && remaining < StoppingRoomPixels
            || displacement != 0 && turnRoom < 0;
        _walkPaused |= pause || snapshot.ClientBounds.Bottom != snapshot.WorkArea.Bottom
            // A stationary click also ends a drag session. Preserve a stop that
            // already reserved enough space; only new placement can invalidate it.
            || (_motion.State != PetState.Idle || _motion.Patrol) && unsafePlacement;
        _walkSkipFrame = true;
        _log!.Write("walk-rebase", new { reason, origin = _walkOrigin, _motion.Pose.X, _motion.Direction, paused = _walkPaused });
    }

    public override void _Input(InputEvent input)
    {
        if (_quitting || input is not InputEventMouseButton button) return;
        try
        {
            if (button.ButtonIndex == MouseButton.Left)
            {
                if (button.Pressed) _downCount++;
                else _upCount++;
            }
            if (_releaseMenu.Busy && button.ButtonIndex == MouseButton.Left && button.Pressed) return;
            if (LoopInput(button)) return;
            if (button.ButtonIndex == MouseButton.Right && button.Pressed && _view is SteveView)
            {
                ShowPetMenu(PointerCoordinates.FromViewport(button.Position, _desktop!.Read().ClientBounds, GetViewport().GetVisibleRect().Size).Screen);
                return;
            }
            if (_view is PhysicsDesktopView)
            {
                if (_physicsGrab != null && button.ButtonIndex == MouseButton.Left)
                {
                    DrainPhysicsGrabRelease();
                    if (button.Pressed)
                    {
                        if (!_hidden && !_menuOpen) BeginPhysicsGrab(button.Position);
                        else _releaseGuard!.Cancel(false);
                    }
                    else FinishPhysicsGrab(_releaseGuard!.LastReleasedGestureId,"window-release",false);
                    return;
                }
                // This diagnostic has no held gesture. Godot has already seen the
                // native down; release its input/capture after dispatch unwinds.
                if (button.ButtonIndex == MouseButton.Left && button.Pressed) _releaseGuard!.Cancel(false);
                return;
            }
            // Log arrival before cleanup can synchronously reenter with an owned up.
            _log!.Write("mouse", new { button = button.ButtonIndex.ToString(), button.Pressed, button.DoubleClick,
                x = button.Position.X, y = button.Position.Y, foreground = ProbeLog.Foreground,
                downCount = _downCount, upCount = _upCount, clipped = _clipped });
            if (_view is CandidateSteveView)
            {
                if (button.ButtonIndex == MouseButton.Left && button.Pressed)
                {
                    PickCandidateSurface(button.Position);
                    // No held gesture in this stage. Release native capture after
                    // dispatch, including a later physical up outside the region.
                    _releaseGuard!.Cancel(false);
                }
                return;
            }
            if (_grabDiagnostics)
            {
                if (button.ButtonIndex != MouseButton.Left) return;
                DrainGrabRelease();
                if (button.Pressed)
                {
                    if (!_hidden && !_menuOpen && !_grabSession.Current.HasValue && !_releaseGuard!.IsArmed)
                        BeginGrab(button.Position);
                }
                else EndGrab(_releaseGuard!.LastReleasedGestureId, "window-release", false);
                return;
            }
            if (_picking)
            {
                // This stage samples DOWN only. There is no held gesture, capture,
                // or new release hook; an up outside the silhouette cannot stick it.
                if (button.ButtonIndex == MouseButton.Left && button.Pressed && !_hidden && !_menuOpen
                    && !_releaseGuard!.IsArmed) PickPart(button.Position);
                return;
            }
            if (button.ButtonIndex == MouseButton.Left)
            {
                _pressed = button.Pressed;
                if (button.Pressed)
                {
                    _view!.Flash(button.Position);
                    if (_clipped && !_hidden && !_menuOpen && !_drag.Active) BeginDrag(button.Position);
                }
                else
                {
                    if (_releaseGuard!.TryTakeRelease(out var releasePoint) && _drag.Move(releasePoint) is { } finalOrigin)
                        MoveViewClient(finalOrigin);
                    EndInteraction("window-release");
                }
            }
        }
        catch (Exception error) { Fail(error); }
    }

    private void SetUserHidden(bool hidden)
    {
        if (hidden) SuspendAutonomy("hidden");
        _userHidden = hidden;
        _menu!.SetItemChecked(_menu.GetItemIndex(4), hidden);
        UpdateDesktop();
    }

    private void UpdateDesktop()
    {
        var snapshot = _desktop!.Read();
        var changed = !_desktopSnapshot.HasValue || snapshot.MonitorBounds != _desktopSnapshot.Value.MonitorBounds
            || snapshot.WorkArea != _desktopSnapshot.Value.WorkArea || snapshot.WindowDpi != _desktopSnapshot.Value.WindowDpi
            || snapshot.ClientBounds.Size != _desktopSnapshot.Value.ClientBounds.Size;
        if (changed)
        {
            EndInteraction("desktop-geometry-change");
            if (_desktopSnapshot.HasValue) InvalidatePhysics("desktop-geometry-change");
            ClearPickFeedback();
            // In unusually small work areas shrink this diagnostic viewport, keeping
            // its square camera aspect. Do not leave an oversized input window behind.
            var side = Math.Min(512, Math.Min(snapshot.WorkArea.Width, snapshot.WorkArea.Height));
            if (side>0 && (snapshot.ClientBounds.Width!=side || snapshot.ClientBounds.Height!=side))
                GetWindow().Size = new Vector2I(side, side);
            SteveView.PixelsPerUnit=FitDesktopScale(snapshot.WorkArea.Width,snapshot.WorkArea.Height);
            if(_view is SteveView fitted) fitted.UpdateLoopCamera(side);
            var place=snapshot.ClientBounds.Location;
            if(_desktopSnapshot is {} prior && prior.ClientBounds.Bottom==prior.WorkArea.Bottom)
                place.Y=snapshot.WorkArea.Bottom-side;
            _desktop.MoveClient(place);
            snapshot=_desktop.Read();
            RebaseWalk("desktop-geometry-change", pause: true);
            CancelLoopForEnvironment("desktop-geometry-change");
            _regionDirty = true;
            _log!.Write("desktop-change", snapshot);
        }
        _desktopSnapshot = snapshot;
        var hidden = _userHidden || !snapshot.InputDesktopAvailable || snapshot.ForegroundFullscreenOnPrimary
            || _view is PhysicsDesktopView { Invalidated:true };
        if (hidden == _hidden) return;
        EndInteraction(hidden ? "hide-or-desktop-unavailable" : "restore");
        ClearPickFeedback();
        _walkSkipFrame = true;
        _hidden = hidden;
        if (hidden)
        {
            (_view as PhysicsDesktopView)?.SetPaused(true);
            _physicsTickStamp=Stopwatch.GetTimestamp();
            _region!.Apply([]);
            _desktop.SetVisible(false);
            CancelLoopForEnvironment("hidden");
            RenderingServer.RenderLoopEnabled = false;
        }
        else
        {
            // Build the new silhouette before showing; a stale region can block
            // old pixels or crop the first restored frame after a resize.
            if (_view is PhysicsDesktopView physicsView) SynchronizePhysicsWindow(physicsView);
            _view!.Step(0);
            RebuildRegion();
            RenderingServer.RenderLoopEnabled = true;
            _desktop.SetVisible(true);
            _physicsTickStamp=Stopwatch.GetTimestamp();
            (_view as PhysicsDesktopView)?.SetPaused(_menuOpen);
        }
        Engine.PhysicsTicksPerSecond = hidden ? ProbeConfig.HiddenFramesPerSecond : _activePhysicsRate;
        _quietSeconds = 0;
        _refreshCountdown = 0;
        _frameMs.Clear();
        _wallFrameMs.Clear();
        _sampleTime = 0;
        _log!.Write("visibility", new { hidden, userHidden = _userHidden, snapshot.ForegroundFullscreenOnPrimary,
            snapshot.InputDesktopAvailable, renderEnabled = RenderingServer.RenderLoopEnabled, foreground = ProbeLog.Foreground });
    }

    private void RebuildRegion()
    {
        var snapshot = _region!.Refresh();
        if (_clipped) _region.Apply(_view!.Project(snapshot.ClientSize, GetViewport().GetVisibleRect().Size));
        else _region.Clear();
        _regionDirty = false;
    }

    private void BeginDrag(Vector2 eventPosition)
    {
        var snapshot = _desktop!.Read();
        if (!snapshot.InputDesktopAvailable || !_desktop.IsPrimaryButtonDown() || !_releaseGuard!.Begin())
        {
            _releaseGuard!.Cancel(false); // A very short native click may already have released outside the window.
            _log!.Write("drag-rejected", new { snapshot.InputDesktopAvailable, reason = "release-guard-not-ready-or-button-up" });
            return;
        }
        var viewport = GetViewport().GetVisibleRect().Size;
        var pointer = PointerCoordinates.FromViewport(eventPosition, snapshot.ClientBounds, viewport);
        // Preserve integer-client rounding before adding the window origin,
        // including half pixels at odd or negative screen coordinates.
        var cursor = new Point(snapshot.ClientBounds.Left + (int)Math.Round(pointer.Client.X),
            snapshot.ClientBounds.Top + (int)Math.Round(pointer.Client.Y));
        SuspendAutonomy("drag");
        _pendingManualDirection = null;
        _drag.Begin(cursor, snapshot.ClientBounds.Location);
        _log!.Write("drag-start", new { cursor, origin = snapshot.ClientBounds.Location, foreground = ProbeLog.Foreground });
    }

    private void UpdateDrag()
    {
        if (_releaseGuard!.TryTakeRelease(out var releasedAt))
        {
            if (_drag.Move(releasedAt) is { } finalOrigin) MoveViewClient(finalOrigin);
            EndInteraction("guard-release");
            return;
        }
        if (!_drag.Active && _releaseGuard.IsArmed && !_desktop!.IsPrimaryButtonDown()) _releaseGuard.Cancel(false);
        if (!_drag.Active) return;
        if (!_desktop!.IsPrimaryButtonDown()) { EndInteraction("button-up-poll"); return; }
        if (!_desktop.TryGetCursor(out var cursor)) { EndInteraction("cursor-unavailable"); return; }
        if (_drag.Move(cursor) is { } origin) MoveViewClient(origin);
    }

    private void EndInteraction(string reason)
    {
        EndLoopGesture(reason);
        if (_physicsGrab?.SessionId is { } physicsId)
            FinishPhysicsGrab(physicsId,reason,_desktop!.IsPrimaryButtonDown());
        if (_grabSession.Current is { } anchor)
            EndGrab(anchor.Id, reason, _desktop!.IsPrimaryButtonDown());
        _pressed = false;
        if (!_drag.End()) return;
        _releaseGuard!.Cancel(_desktop!.IsPrimaryButtonDown());
        _log!.Write("drag-end", new { reason, origin = _desktop.Read().ClientBounds.Location,
            guardArmed = _releaseGuard.IsArmed, foreground = ProbeLog.Foreground });
        RebaseWalk(reason);
        ResumeAutonomyAfterPlacement();
    }

    private void Fail(Exception error)
    {
        GD.PushError(error.ToString());
        try { _log?.Write("fatal", new { error = error.ToString() }); }
        catch (Exception logError) { GD.PushError($"Could not record fatal error: {logError}"); }
        finally { Quit("failure", 1); }
    }

    private void Quit(string reason, int exitCode = 0)
    {
        if (_quitting) return;
        _quitting = true;
        try
        {
            EndInteraction("quit");
            DisposeLoop();
            _releaseGuard?.Dispose();
            if (_view is PhysicsDesktopView physicsView)
            {
                physicsView.SetPaused(true);
                _log?.Write("physics-stop",physicsView.Snapshot());
                physicsView.Dispose();
                _view=null;
            }
            _view?.Dispose();
            _view=null;
            ReleasePhysicsWorld();
            _region?.Apply([]);
            if (_tray != null) _tray.Visible = false;
            _log?.Write("quit", new { reason, exitCode, downCount = _downCount, upCount = _upCount, resources = ProbeLog.Resources() });
        }
        catch (Exception error) { GD.PushError($"Shutdown diagnostic/cleanup failed: {error}"); exitCode = 1; }
        finally { GetTree().Quit(exitCode); }
    }

    public override void _ExitTree()
    {
        _quitting = true;
        _requestedShutdown?.Dispose();
        _releaseMenu.Dispose();
        DisposeLoop();
        try { if (_physicsGrab?.SessionId is { } id) FinishPhysicsGrab(id,"tree-exit",false); }
        catch (Exception error) { GD.PushError($"Physics grab cleanup failed: {error}"); }
        try { _view?.Dispose(); _view=null; }
        catch (Exception error) { GD.PushError($"View cleanup failed: {error}"); }
        try { _autonomyPreviewSkin?.Dispose(); _autonomyPreviewSkin=null; }
        catch (Exception error) { GD.PushError($"Preview skin cleanup failed: {error}"); }
        try { ReleasePhysicsWorld(); }
        catch (Exception error) { GD.PushError($"Physics world cleanup failed: {error}"); }
        try
        {
            if (_grabSession.Current is { } anchor) EndGrab(anchor.Id, "tree-exit", false);
        }
        catch (Exception error) { GD.PushError($"Grab cleanup failed: {error}"); }
        try { _releaseGuard?.Dispose(); }
        catch (Exception error) { GD.PushError($"Window cleanup failed: {error}"); }
        finally
        {
            try { _region?.Dispose(); }
            catch (Exception error) { GD.PushError($"Region cleanup failed: {error}"); }
            finally
            {
                try { _log?.Dispose(); }
                catch (Exception error) { GD.PushError($"Log cleanup failed: {error}"); }
            }
        }
    }

    private void ReleasePhysicsWorld()
    {
        // Views restore the borrowed viewport world before this owner is released.
        var world = _physicsWorld;
        _physicsWorld = null;
        world?.Dispose();
    }
}
