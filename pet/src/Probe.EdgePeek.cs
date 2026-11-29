using DesktopPet.Rendering;
using Godot;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace DesktopPet;

public partial class Probe
{
    private Transform3D[]? _peekLocals;
    private Transform3D[] _peekStart = [];
    private Point _peekHome;
    private Rectangle _peekWork;
    private int _peekSide;
    private float _peekTime, _peekLookX, _peekLookY;
    private bool _peekReturn;
    private static float FitDesktopScale(int width,int height) => Math.Clamp(Math.Min(height*.30f,width*.40f)/2f,16f,128f);
    private bool Peeking => _peekLocals != null;

    private void TogglePeek()
    {
        if (Peeking) { _peekReturn=true; return; }
        if (_view is not SteveView view || _hidden || LoopOwnsPose || SeatActive) return;
        var d=_desktop!.Read();
        _peekHome=d.ClientBounds.Location; _peekWork=d.WorkArea;
        _peekSide=d.ClientBounds.Left+d.ClientBounds.Width/2 < d.WorkArea.Left+d.WorkArea.Width/2 ? -1:1;
        _peekLocals=view.LoopMeshes.Select(m=>m.Transform).ToArray();
        _peekStart=view.LoopMeshes.Select(m=>m.GlobalTransform).ToArray();
        _peekTime=_peekLookX=_peekLookY=0; _peekReturn=false;
        TraceLoop("edge-peek-enter",new{side=_peekSide});
    }

    // A held surface enters the regular rig in place. During peek, world zero
    // was the window bottom; the solver's floor is the actual work area bottom.
    partial void HandoffEdgePose(Dictionary<string,Transform3D> initial, ref int entrySide)
    {
        if (_peekLocals==null) return;
        entrySide=_peekSide;
        var lift=Vector3.Up*((_loopWork.Bottom-_loopClient.Bottom)/Ppu);
        foreach (var part in SteveGeometry.Parts)
            initial[part.Name]=initial[part.Name].Translated(lift);
        _loopFloor=_loopWork.Bottom-ProbeConfig.GroundInsetPixels;
        _loopDownSpeed=0;
        _loopLocals=_peekLocals;
        _peekLocals=null;
        _peekStart=[];
        _peekReturn=false;
        TraceLoop("edge-peek-grab",new{side=entrySide,floorScreen=_loopFloor});
    }

    private void EndPeek(SteveView view)
    {
        if (_peekLocals==null) return;
        for(int i=0;i<6;i++)view.LoopMeshes[i].Transform=_peekLocals[i];
        _peekLocals=null; _peekStart=[];
        _desktop!.MoveClientWithHorizontalContent(_peekHome, Math.Max(0,GetWindow().Size.X/2-64), Math.Min(GetWindow().Size.X,GetWindow().Size.X/2+64));
        RebaseWalk("return-from-edge");
        _walkSkipFrame=true; _regionDirty=true;
        TraceLoop("edge-peek-return",new{});
    }

    private bool AdvancePeek(double dt)
    {
        if (!Peeking || _view is not SteveView view || _desktopSnapshot is not {} d) return false;
        if (_hidden) return true;
        if (d.WorkArea!=_peekWork) { EndPeek(view);return true; }
        int w=d.ClientBounds.Width,h=d.ClientBounds.Height;
        float delta=(float)Math.Min(.075,dt);
        float before=_peekTime;
        _peekTime=Mathf.Clamp(_peekTime+delta*(_peekReturn?-1:1)/.72f,0,1);
        if (_peekReturn && _peekTime==0){EndPeek(view);return true;}
        float t=_peekTime*_peekTime*(3-2*_peekTime);
        int endX=_peekSide<0?_peekWork.Left:_peekWork.Right-w;
        int endY=Math.Clamp(_peekWork.Top+(_peekWork.Height-h)/2,_peekWork.Top,Math.Max(_peekWork.Top,_peekWork.Bottom-h));
        var edge=new Point((int)Math.Round(Mathf.Lerp(_peekHome.X,endX,t)),(int)Math.Round(Mathf.Lerp(_peekHome.Y,endY,t)));
        if(before!=_peekTime)_desktop!.MoveClient(edge);
        float rim=w*.5f/Ppu;
        var neck=new Vector3(_peekSide*(rim+.02f),h*.50f/Ppu,0);
        float tx=0,ty=0;
        if (_desktop!.TryGetCursor(out var mouse)) {
            tx=35*(2/Mathf.Pi)*Mathf.Atan((mouse.X-(edge.X+w*.5f+_peekSide*(w*.5f-30)))/165f);
            ty=28*(2/Mathf.Pi)*Mathf.Atan((mouse.Y-(edge.Y+h*.5f))/140f);
        }
        float mix=1-Mathf.Exp(-delta/.16f);
        float yaw=Mathf.Lerp(_peekLookX,tx,mix), pitch=Mathf.Lerp(_peekLookY,ty,mix);
        if(before==_peekTime && Math.Abs(yaw-_peekLookX)<.03f && Math.Abs(pitch-_peekLookY)<.03f)return true;
        _peekLookX=yaw;_peekLookY=pitch;
        var torso=SeatRoll(_peekSide*67)*SeatYaw(-_peekSide*13);
        for(int i=0;i<6;i++){
            var part=SteveGeometry.Parts[i];
            var pivot=neck+torso*(part.Pivot-Vector3.Up*1.5f);
            var basis=torso;
            if(i==0)basis=SeatYaw(yaw)*SeatPitch(pitch)*SeatRoll(_peekSide*39);
            if(i==(_peekSide>0?2:3))basis=SeatRoll(-_peekSide*18)*SeatPitch(-20);
            var target=new Transform3D(basis,pivot+basis*part.CenterOffset);
            view.LoopMeshes[i].GlobalTransform=_peekStart[i].InterpolateWith(target,t);
        }
        _regionDirty=true;
        return true;
    }

    private void MovePetToNextDisplay()
    {
        if (LoopOwnsPose || SeatActive || _view is not SteveView view) return;
        if (Peeking)EndPeek(view);
        int n=DisplayServer.GetScreenCount(); if(n<2)return;
        int next=(DisplayServer.WindowGetCurrentScreen()+1)%n;
        var area=DisplayServer.ScreenGetUsableRect(next);
        _desktop!.PlaceOnDisplay(new Rectangle(area.Position.X,area.Position.Y,area.Size.X,area.Size.Y));
        UpdateDesktop();ResumeAutonomyAfterPlacement();
    }
}
