using DesktopPet.Physics;
using DesktopPet.Rendering;
using DesktopPet.Input;
using DesktopPet.Windows;
using Godot;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace DesktopPet;

public partial class Probe
{
    private LoopRig? _loopRig;
    private readonly Transform3D[] _physicsPose = new Transform3D[SteveGeometry.Parts.Count];
    private LoopRecovery? _loopRise;
    private PartHit? _loopHit;
    private bool _loopHeld;
    private int _loopEntrySide;
    private long _loopGesture;
    private Point _loopDown;
    private Rectangle _loopWork, _loopClient;
    private float _loopOrigin, _loopFloor, _loopDepth;
    private double _loopRiseTime, _loopSampleTime;
    private double _loopPreviousMotionX, _loopMotionTime;
    private float _loopMotionSpeed, _loopDownSpeed, _loopBend, _loopRightBend;
    private Vector3 _loopFeet;
    private Transform3D[]? _loopLocals;
    private readonly bool _loopEvidence = !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("STEVE_LOOP_EVIDENCE"));
    partial void HandoffEdgePose(Dictionary<string,Transform3D> initial, ref int entrySide);
    private bool LoopOwnsPose => _loopHit.HasValue || _loopRig != null || _loopRise != null;
    partial void IsProfileSwitchBusy(ref bool busy) => busy=LoopOwnsPose;
    private string LoopOwner => _loopHeld ? "held" : _loopHit.HasValue ? "pending" :
        _loopRig != null ? "flight" : _loopRise != null ? "recovery" : SeatActive ? "seated" : "animation";
    private static float Ppu => SteveView.PixelsPerUnit;
    private void TraceLoop(string kind, object data) => _log?.Write(kind,data);
    private static float[] LoopVec(Vector3 v) => [v.X,v.Y,v.Z];
    private static float[][] LoopPoseLog(Transform3D[] poses) => poses.Select(t=>
        new[]{t.Origin.X,t.Origin.Y,t.Origin.Z,t.Basis.X.X,t.Basis.X.Y,t.Basis.X.Z,
              t.Basis.Y.X,t.Basis.Y.Y,t.Basis.Y.Z,t.Basis.Z.X,t.Basis.Z.Y,t.Basis.Z.Z}).ToArray();

    private bool LoopInput(InputEventMouseButton button)
    {
        if (_autonomyPreviewSkin == null || _view is not SteveView view || button.ButtonIndex != MouseButton.Left)
            return false;
        if (!button.Pressed)
        {
            // HWND button state can be reset during native region/capture changes.
            // Do not detach a joint for a window up while Windows still reports
            // the logical primary button is held. The owner tick also observes
            // the paired global up or physical-up even outside our silhouette.
            if (_loopGesture != 0 && _releaseGuard!.LastReleasedGestureId == _loopGesture)
            {
                bool physicallyHeld=_desktop!.IsPrimaryButtonDown();
                if (_loopEvidence) TraceLoop("loop-window-up-observed",new{physicallyHeld,gesture=_loopGesture});
                if (!physicallyHeld) EndLoopGesture("window-up");
            }
            return true;
        }
        if (_hidden || _menuOpen || _loopGesture != 0) return true;
        var desktop = _desktop!.Read();
        if (!desktop.InputDesktopAvailable || desktop.ForegroundFullscreenOnPrimary || !_desktop.IsPrimaryButtonDown()) return true;
        var hit = view.Pick(button.Position,desktop.ClientBounds.Size,GetViewport().GetVisibleRect().Size);
        if (!hit.HasValue || !_releaseGuard!.Begin()) { _releaseGuard!.Cancel(false); return true; }
        var p = PointerCoordinates.FromViewport(button.Position,desktop.ClientBounds,GetViewport().GetVisibleRect().Size);
        _loopDown = new((int)Math.Round(p.Screen.X),(int)Math.Round(p.Screen.Y));
        _loopHit = hit; _loopGesture = _releaseGuard.NativeGestureId;
        if (_loopLocals == null)
        {
            _loopWork = desktop.WorkArea; _loopClient=desktop.ClientBounds;
            _loopOrigin = desktop.ClientBounds.Left + desktop.ClientBounds.Width*.5f;
            _loopFloor = desktop.ClientBounds.Bottom - ProbeConfig.GroundInsetPixels;
        }
        _loopDepth=hit.Value.ScenePoint.Z;
        _pendingManualDirection=null;
        var startMotion = _motion.State.ToString();
        _loopDownSpeed = !SeatActive && _loopLocals==null && _motion.State!=DesktopPet.Animation.PetState.Idle
            && _lifetime.Elapsed.TotalSeconds-_loopMotionTime<.12 ? _loopMotionSpeed : 0;
        TraceLoop("loop-down",new { part=hit.Value.PartId, local=LoopVec(hit.Value.MeshLocalPoint),
            screen=new[]{_loopDown.X,_loopDown.Y},motion=startMotion,gesture=_loopGesture });
        return true;
    }

    private void EndLoopGesture(string reason)
    {
        if (_loopGesture == 0) return;
        var id=_loopGesture; var wasHeld=_loopHeld; _loopGesture=0; _loopHeld=false; _loopHit=null;
        if (wasHeld) _loopRig?.Release(); // solver retains its own velocities
        else _walkSkipFrame=true; // a click neither resets the gait nor stops autonomous intent
        _releaseGuard!.Cancel(id,_desktop!.IsPrimaryButtonDown());
        TraceLoop("loop-pointer-up",new {id,wasHeld,reason});
    }

    private Vector3 LoopPointer(Point p) => new((p.X-_loopOrigin)/Ppu,(_loopFloor-p.Y)/Ppu,_loopDepth);
    private LoopLegHandoff? _loopLegHandoff;
    private void StepLoopPhysics(double dt)
    {
        if (!LoopOwnsPose || _view is not SteveView view) return;
        Vector3? target=null;
        if (_loopGesture!=0)
        {
            if(_releaseGuard!.TryTakeRelease(out var up,out _,out _) && up==_loopGesture) EndLoopGesture("native-up");
            else if (!_desktop!.IsPrimaryButtonDown() || !_desktop.TryGetCursor(out var p) || _hidden || _menuOpen)
                EndLoopGesture("button-poll-or-unavailable");
            else if (_loopHit is { } hit)
            {
                var distance=Math.Max(Math.Abs(p.X-_loopDown.X),Math.Abs(p.Y-_loopDown.Y));
                if (!_loopHeld && distance >= ProbeConfig.DragThresholdPixels)
                {
                    SuspendAutonomy("body-grab");
                    _loopRise=null;
                    _loopLocals ??= _seatRestLocals ?? view.LoopMeshes.Select(m=>m.Transform).ToArray();
                    _seatRestLocals=null; _seatQueuedCommand=0;
                    if (_loopRig == null)
                    {
                        var initial=view.LoopMeshes.ToDictionary(m=>m.GetParent().Name.ToString(),m=>m.GlobalTransform);
                        HandoffEdgePose(initial,ref _loopEntrySide);
                        var box = new Rect2((_loopWork.Left-_loopOrigin)/Ppu,0,_loopWork.Width/Ppu,
                            (_loopFloor-_loopWork.Top)/Ppu);
                        _loopLegHandoff=Math.Max(_loopBend,_loopRightBend)>.25f ? new LoopLegHandoff(initial,_loopBend,_loopRightBend) : null;
                        _loopRig=new LoopRig(this,initial,box,TraceLoop,Vector3.Right*_loopDownSpeed,view.TorsoProfile,_loopEntrySide);
                    }
                    target=LoopPointer(p); _loopRig.Grab(hit.PartId,hit.MeshLocalPoint,target.Value); _loopHeld=true;
                    TraceLoop("loop-begin",new{part=hit.PartId,local=LoopVec(hit.MeshLocalPoint),position=LoopVec(target.Value),
                        initialMotionX=_loopDownSpeed,physicsHz=Engine.PhysicsTicksPerSecond,
                        backend=ProjectSettings.GetSetting("physics/3d/physics_engine").AsString(),
                        positionSteps=ProjectSettings.GetSetting("physics/jolt_physics_3d/simulation/position_steps").AsInt32(),
                        velocitySteps=ProjectSettings.GetSetting("physics/jolt_physics_3d/simulation/velocity_steps").AsInt32()});
                }
                if(_loopHeld) target=LoopPointer(p);
            }
        }
        if (_loopRig != null)
        {
            _loopLegHandoff?.Advance(dt);
            _loopBend=_loopLegHandoff?.LeftBend??0; _loopRightBend=_loopLegHandoff?.RightBend??0;
            if(_loopLegHandoff?.Finished==true)_loopLegHandoff=null;
            _loopRig.Tick(dt, target, 1f / _interactiveFps);
            if (!_loopHeld && !_loopHit.HasValue && _loopRig.ReadyToRecover)
            {
                _loopRig.CopyPoseTo(_physicsPose);
                var settled = _physicsPose;
                var margin=(float)FrontEdgeClearancePixels+2;
                var centerPixel=Math.Clamp(MathF.Round(_loopOrigin+_loopRig.Center.X*Ppu),
                    _loopWork.Left+margin,_loopWork.Right-margin);
                _loopFeet=new((MathF.Round(centerPixel)-_loopOrigin)/Ppu,0,0);
                _loopRise=new LoopRecovery(settled,_loopFeet,0,0,
                    (_loopWork.Left-_loopOrigin)/Ppu,(_loopWork.Right-_loopOrigin)/Ppu,LoopRig.Depth,view.TorsoProfile,_loopEntrySide);
                _loopRig.Dispose(); _loopRig=null; _loopRiseTime=0;
                TraceLoop("loop-recovery",new{target=LoopVec(_loopFeet),duration=_loopRise.Duration,
                    floor=0,finalYaw=0,strategy=_loopRise.Strategy,support=SteveGeometry.Parts[_loopRise.SupportArm].Name,settled=LoopPoseLog(settled)});
            }
        }
        else if(_loopRise!=null && !_loopHit.HasValue) _loopRiseTime=Math.Min(_loopRise.Duration,_loopRiseTime+dt);
    }

    private void RenderLoopPose()
    {
        if(_view is not SteveView view || _loopLocals==null) return;
        Transform3D[] poses;
        if(_loopRig!=null){
            poses = _physicsPose;
            _loopRig.CopyPoseTo(poses);
            _loopLegHandoff?.ApplyToView(poses);
        }
        else if(_loopRise!=null) { poses=_loopRise.Sample(_loopRiseTime,out _loopBend); _loopRightBend=_loopBend; }
        else return;
        for(int i=0;i<poses.Length;i++) view.LoopMeshes[i].GlobalTransform=poses[i];
        view.SetLoopBend(_loopBend,_loopRightBend);
        // Follow the projected bounding box instead of moving the simulated bodies.
        var center = Vector3.Zero;
        foreach (var pose in poses) center += pose.Origin;
        center /= poses.Length;
        var w=_loopClient.Width; var h=_loopClient.Height;
        var dest=new Point((int)Math.Round(_loopOrigin+center.X*Ppu-w*.5f),
                           (int)Math.Round(_loopFloor-center.Y*Ppu-h*.5f));
        // Keep the camera centred on the physical pose at the screen edges too.
        // The collision walls already constrain the body. Clamping the entire
        // transparent window would relocate it when walking takes ownership.
        var origin=_desktop!.MoveClientWithHorizontalContent(dest,w/2,w/2+1);
        view.LoopPan=new((origin.X+w*.5f-_loopOrigin)/Ppu,(_loopFloor-(origin.Y+h-ProbeConfig.GroundInsetPixels))/Ppu);
        view.UpdateLoopCamera(h);
        _regionDirty=true;
        if(_loopRise!=null && _loopRiseTime>=_loopRise.Duration && !_loopHit.HasValue)
        {
            for(int i=0;i<_loopLocals.Length;i++) view.LoopMeshes[i].Transform=_loopLocals[i];
            view.SetLoopBend(0);_loopBend=_loopRightBend=0;
            _loopRise=null; _loopLocals=null; _loopEntrySide=0;
            _motion.Reset(); _autonomyGaze.Reset(); _walkPaused=false; _walkSkipFrame=true; _walking=true;
            _autonomyPose=_autonomy.Enabled; view.LoopPan=Vector2.Zero;view.UpdateLoopCamera(h);
            ApplyWalkPose();
            var standing=new Point((int)Math.Round(_loopOrigin+_loopFeet.X*Ppu-w*.5f),_loopWork.Bottom-h);
            _walkOrigin=MoveViewClient(standing);
            TraceLoop("loop-resume",new{origin=new[]{_walkOrigin.X,_walkOrigin.Y},autonomous=_autonomy.Enabled,
                target=LoopVec(_loopFeet),owner="animation"});
        }
    }

    private void SampleLoopTarget(double dt)
    {
        if (!LoopOwnsPose && _walking && !_hidden)
        {
            double now=_lifetime.Elapsed.TotalSeconds, span=now-_loopMotionTime, x=_motion.Pose.X;
            _loopMotionSpeed=span is >.002 and <.1 && !_walkPaused
                ? Math.Clamp((float)((x-_loopPreviousMotionX)/span),-2,2) : 0;
            _loopPreviousMotionX=x; _loopMotionTime=now;
        }
        if(!_loopEvidence || _hidden || _view is not SteveView view ||
            (_loopSampleTime+=dt)<(_loopStudyPart!=null && LoopOwnsPose ? .03 : .1)) return;
        _loopSampleTime=0;
        var desktop=_desktop!.Read();var vp=GetViewport().GetVisibleRect().Size;
        var torso=view.LoopMeshes[1]; var pos=view.Camera.UnprojectPosition(torso.GlobalPosition);
        TraceLoop("loop-test-target",new{x=desktop.ClientBounds.Left+(int)Math.Round(pos.X*desktop.ClientBounds.Width/vp.X),
            y=desktop.ClientBounds.Top+(int)Math.Round(pos.Y*desktop.ClientBounds.Height/vp.Y),part="Torso",
            motion=_motion.State.ToString(),owner=LoopOwner,originX=desktop.ClientBounds.X,originY=desktop.ClientBounds.Y,
            width=desktop.ClientBounds.Width,height=desktop.ClientBounds.Height,
            studyPart=_loopStudyPart, seat=SeatEvidence(view),
            visiblePoint=_loopStudyPart!=null && !LoopOwnsPose ? VisibleStudyPoint(view,desktop.ClientBounds,vp,_loopStudyPart) : null,
            regrabPoint=_loopRegrabPart!=null && _loopRise!=null ? VisibleStudyPoint(view,desktop.ClientBounds,vp,_loopRegrabPart) : null,
            poses=_loopStudyPart!=null && _loopHeld
                ? LoopPoseLog(view.LoopMeshes.Select(mesh=>mesh.GlobalTransform).ToArray()) : null,
            recoveryPhase=_loopRise?.Phase(_loopRiseTime),kneeDegrees=_loopBend,
            supportPalm=_loopRise==null?null:LoopVec(LoopRecovery.Palm(view.LoopMeshes[_loopRise.SupportArm].GlobalTransform))});
        MaybeSaveLoopFrame(LoopOwner);
    }

    private void DisposeLoop()
    {
        if(_view is SteveView v && Math.Max(_loopBend,_loopRightBend)>0) v.SetLoopBend(0); _loopBend=_loopRightBend=0;
        _loopRig?.Dispose();_loopRig=null;_loopRise=null;_loopLocals=null;_loopEntrySide=0;
    }

    private void CancelLoopForEnvironment(string reason)
    {
        if (_loopLocals==null)
        {
            EndLoopGesture(reason);
            return;
        }
        if (_view is not SteveView view) return;
        // The old collision field no longer describes the desktop, or the pet
        // is being hidden. End this session instead of launching into stale walls.
        var local=_loopLocals; EndLoopGesture(reason); DisposeLoop();
        for(int i=0;i<local.Length;i++) view.LoopMeshes[i].Transform=local[i];
        var d=_desktop!.Read();view.LoopPan=Vector2.Zero;view.UpdateLoopCamera(d.ClientBounds.Height);
        _motion.Reset(); _autonomyGaze.Reset(); _autonomyPose=_autonomy.Enabled; _walkSkipFrame=true;
        _walkPaused=false; _walking=true; ApplyWalkPose();
        var place=new Point(d.ClientBounds.Left,d.WorkArea.Bottom-d.ClientBounds.Height);
        _walkPaused=d.WorkArea.Width<2*FrontEdgeClearancePixels+1 || d.WorkArea.Height<ProbeConfig.CharacterHeightPixels+2;
        _walkOrigin=_walkPaused ? _desktop.MoveClient(place) : MoveViewClient(place);
        RebaseWalk(reason);ResumeAutonomyAfterPlacement();
        TraceLoop("loop-environment-cancel",new{reason,owner="animation"});
    }
}
