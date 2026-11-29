using DesktopPet.Input;
using DesktopPet.Rendering;
using Godot;

namespace DesktopPet;

public partial class Probe
{
    // This owner runs on the floor while Jolt has no grab/flight/recovery.
    // A click only pauses it. Passing the normal drag threshold hands the
    // exact visible pose and the original resting locals to the R7 loop.
    private Transform3D[]? _seatRestLocals;
    private readonly Basis[] _seatFrom = new Basis[6], _seatTo = new Basis[6];
    private readonly Transform3D[] _seatPose = new Transform3D[6];
    private float _seatLeftFrom, _seatRightFrom, _seatLeftTo;
    private float _seatTime, _seatDuration, _seatYaw, _seatPitch;
    private Vector3 _seatHip;
    private int _seatStyle, _seatQueuedCommand;
    private bool _seatCrossesStanding;
    private bool SeatActive => _seatRestLocals != null;
    private bool SeatMoving => _seatTime < _seatDuration;
    private static Basis SeatPitch(float degrees) => new(Vector3.Right, Mathf.DegToRad(degrees));
    private static Basis SeatYaw(float degrees) => new(Vector3.Up, Mathf.DegToRad(degrees));
    private static Basis SeatRoll(float degrees) => new(Vector3.Back, Mathf.DegToRad(degrees));

    private void RequestSeat(int style)
    {
        if (_view is not SteveView view || LoopOwnsPose || _hidden || style == (SeatActive ? _seatStyle : 0)) return;
        bool starting = !SeatActive;
        if (starting)
        {
            _seatRestLocals = view.LoopMeshes.Select(m => m.Transform).ToArray();
            var torso = view.LoopMeshes[1].GlobalTransform;
            _seatHip = torso * (Vector3.Down * (6 * SteveGeometry.Unit));
            SuspendAutonomy("manual-seat");
            _pendingManualDirection = null;
            view.Rotating = false;
        }
        for (int i=0; i<6; i++) _seatFrom[i] = view.LoopMeshes[i].GlobalBasis;
        _seatLeftFrom = _loopBend; _seatRightFrom = _loopRightBend;
        _seatStyle = style; _seatQueuedCommand=0;
        _seatCrossesStanding = starting || style == 0;
        _seatTime = 0;
        _seatDuration = _seatCrossesStanding ? .67f : .48f;
        _seatLeftTo = 0;
        var facing = SeatYaw(style==0 ? 0 : -34);
        Array.Fill(_seatTo,facing);
        if (style != 0)
        {
            float lean = style==3 ? -36 : 0;
            _seatTo[0] = facing * SeatPitch(style==3 ? -12 : 0);
            _seatTo[1] = facing * SeatPitch(lean);
            float spread = style==3 ? 19 : 6;
            _seatTo[4] = facing * SeatYaw(spread) * SeatPitch(-90);
            _seatTo[5] = facing * SeatYaw(-spread) * SeatPitch(-90);
            if (style == 2)
            {
                const float thigh = 131.2f;
                // Match the approved shoe contact with a straight opposite leg.
                float lo = 0, hi = 88;
                for (int n=0;n<20;n++) {
                    float calf=(lo+hi)/2;
                    float height=2-6*Mathf.Cos(Mathf.DegToRad(thigh))-6*Mathf.Cos(Mathf.DegToRad(calf))-2*Mathf.Sin(Mathf.DegToRad(calf));
                    if(height>0) hi=calf; else lo=calf;
                }
                _seatLeftTo = thigh - (lo+hi)/2;
                _seatTo[4] = facing * SeatYaw(16) * SeatPitch(-thigh);
                _seatTo[2] = facing * SeatRoll(7) * SeatPitch(8);
                _seatTo[3] = facing * SeatRoll(-5) * SeatPitch(-15);
            }
            else if(style == 3)
            {
                float height=2+12*Mathf.Cos(Mathf.DegToRad(lean));
                float phi=Mathf.RadToDeg(Mathf.Atan2(2,12)+Mathf.Acos(height/Mathf.Sqrt(148)));
                _seatTo[2]=_seatTo[3]=facing*SeatPitch(phi);
            }
            else
            {
                _seatTo[2]=facing*SeatRoll(4)*SeatPitch(-7);
                _seatTo[3]=facing*SeatRoll(-4)*SeatPitch(-4);
            }
        }
        _seatYaw=_seatPitch=0;
        TraceLoop("seat-command", new {style,starting});
    }

    private bool AdvanceSeat(double delta)
    {
        if (!SeatActive || _view is not SteveView view) return false;
        if (_hidden) return true;
        bool moving=SeatMoving;
        if(moving)
        {
            _seatTime=Math.Min(_seatDuration,_seatTime+(float)Math.Min(delta,.075));
            float t=_seatTime/_seatDuration, blend=t*t*(3-2*t);
            float flex=_seatCrossesStanding ? 29*Mathf.Pow(Mathf.Sin(Mathf.Pi*t),2) : 0;
            _loopBend=Mathf.Lerp(_seatLeftFrom,_seatLeftTo,blend)+flex;
            _loopRightBend=Mathf.Lerp(_seatRightFrom,0,blend)+flex;
            var torso=_seatFrom[1].Slerp(_seatTo[1],blend);
            var hip=new Vector3(_seatHip.X,0,_seatHip.Z);
            float bottom=float.PositiveInfinity;
            for(int i=0;i<6;i++)
            {
                var part=SteveGeometry.Parts[i];
                var axis=_seatFrom[i].Slerp(_seatTo[i],blend);
                if(i>=4 && flex>0) axis *= SeatPitch(-flex*.55f);
                var pivot=hip + torso*(part.Pivot-Vector3.Up*(12*SteveGeometry.Unit));
                var pos=pivot+axis*part.CenterOffset;
                _seatPose[i]=new(axis,pos);
                float bend=i==4?_loopBend:i==5?_loopRightBend:0;
                float low = bend>.24f ? LoopLegHandoff.Bottom(new(axis,pivot),bend) :
                    pos.Y - axis.X.Abs().Y*part.Size.X/2 - axis.Y.Abs().Y*part.Size.Y/2 - axis.Z.Abs().Y*part.Size.Z/2;
                if(i==1 && FullTorsoGeometry.FromProfile(view.TorsoProfile) is {} surface)low=surface.Bottom(_seatPose[i]);
                bottom=Math.Min(bottom,low);
            }
            for(int i=0;i<6;i++)
            {
                var frame=_seatPose[i]; frame.Origin-=Vector3.Up*bottom;
                _seatPose[i]=frame; view.LoopMeshes[i].GlobalTransform=frame;
            }
            view.SetLoopBend(_loopBend,_loopRightBend);
            _regionDirty=true;
            if (!SeatMoving && _seatStyle==0)
            {
                FinishSeat(view);
                return true;
            }
        }
        if(!SeatMoving) {
            if(moving && _loopEvidence) SaveSeatFrame(_seatStyle);
            AdvanceSeatedGaze(view,delta);
        }
        return true;
    }

    private void AdvanceSeatedGaze(SteveView view,double delta)
    {
        var neutral=_seatPose[0];
        var forward=neutral.Basis.Z; // +Z is the textured front of Steve's head.
        float restYaw=Mathf.RadToDeg(Mathf.Atan2(forward.X,forward.Z));
        float restPitch=Mathf.RadToDeg(Mathf.Asin(-Mathf.Clamp(forward.Y,-1,1)));
        float targetYaw=0,targetPitch=0;
        if(_desktopSnapshot is {} desktop && _desktop!.TryGetCursor(out var point) && desktop.MonitorBounds.Contains(point))
        {
            // Project from the resting face so turning the neck does not move
            // its own input target. Windows supplies the pointer in screen pixels.
            var frontCenter=neutral.Origin+forward*(SteveGeometry.Parts[0].Size.Z/2);
            var eye=PointerCoordinates.FromViewport(view.Camera.UnprojectPosition(frontCenter),
                desktop.ClientBounds,GetViewport().GetVisibleRect().Size).Screen;
            var offset=new Vector2(point.X,point.Y)-eye;
            float headPixels=SteveGeometry.Parts[0].Size.X*SteveView.PixelsPerUnit;
            // Aim in screen space first. A seated torso is already turned
            // sideways, and the rear-supported pose also tilts its head.
            // atan preserves close-up movement without flipping at far corners.
            float yawOnScreen=45*(2/Mathf.Pi)*Mathf.Atan(offset.X/(1.6f*headPixels));
            float pitchOnScreen=(offset.Y<0?32:25)*(2/Mathf.Pi)*Mathf.Atan(offset.Y/(1.55f*headPixels));
            targetYaw=Mathf.Clamp(yawOnScreen-restYaw,-70,70);
            targetPitch=Mathf.Clamp(pitchOnScreen-restPitch,-40,40);
        }
        float mix=1-Mathf.Exp(-(float)Math.Min(delta,.075)/.16f);
        float yaw=Mathf.Lerp(_seatYaw,targetYaw,mix), pitch=Mathf.Lerp(_seatPitch,targetPitch,mix);
        if(Math.Abs(yaw-_seatYaw)<.02f && Math.Abs(pitch-_seatPitch)<.02f) return;
        _seatYaw=yaw; _seatPitch=pitch;
        var offsetLocal=SteveGeometry.Parts[0].CenterOffset;
        var neck=neutral.Origin-neutral.Basis*offsetLocal;
        var axis=SeatYaw(restYaw+yaw)*SeatPitch(restPitch+pitch);
        view.LoopMeshes[0].GlobalTransform=new(axis,neck+axis*offsetLocal);
        _regionDirty=true;
    }

    private void FinishSeat(SteveView view)
    {
        var locals=_seatRestLocals!;
        _seatRestLocals=null;
        for(int i=0;i<6;i++) view.LoopMeshes[i].Transform=locals[i];
        _loopBend=_loopRightBend=0; view.SetLoopBend(0);
        _motion.Reset(); _autonomyGaze.Reset(); _autonomyPose=_autonomy.Enabled;
        _walkOrigin=_desktop!.Read().ClientBounds.Location;
        _walkPaused=false; _walkSkipFrame=true; _walking=true; ApplyWalkPose(); _regionDirty=true;
        int command=_seatQueuedCommand; _seatQueuedCommand=0;
        if(command is 10 or 11 or 12) {
            DisableAutonomy("manual-command");
            if(command==11) RequestWalkStop("seat-stand");
            else RequestManualWalk(command==10?1:-1);
        }
        TraceLoop("seat-standing",new {autonomous=_autonomy.Enabled,command});
    }

    // Evidence captures only this transparent Godot viewport, after its drawn frame.
    private async void SaveSeatFrame(int style)
    {
        string? directory=System.Environment.GetEnvironmentVariable("STEVE_SEAT_FRAMES");
        if(string.IsNullOrEmpty(directory)) return;
        try {
            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            if(_quitting || !SeatActive || _seatStyle!=style || SeatMoving) return;
            string file=Path.Combine(directory,$"seat-{style}.png");
            if(File.Exists(file)) return;
            using var texture=GetViewport().GetTexture();
            using var image=texture.GetImage();
            var bounds=image.GetUsedRect();
            if(bounds.Size.X==0 || bounds.Size.Y==0) return;
            using var crop=image.GetRegion(bounds);
            if(crop.SavePng(file)!=Error.Ok) throw new IOException(file);
            TraceLoop("seat-frame",new{style,file=Path.GetFileName(file)});
        }
        catch(Exception error) { TraceLoop("seat-frame-failed",new{style,error=error.Message}); }
    }

    private object? SeatEvidence(SteveView view) => !SeatActive ? null : new {
        style=_seatStyle, moving=SeatMoving, gazeYaw=_seatYaw, gazePitch=_seatPitch,
        knees=new[]{_loopBend,_loopRightBend}, pose=LoopPoseLog(view.LoopMeshes.Select(m=>m.GlobalTransform).ToArray())
    };
}
