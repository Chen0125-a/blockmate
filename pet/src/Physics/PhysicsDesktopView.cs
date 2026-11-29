using Godot;
using DesktopPet.Rendering;
using Point = System.Drawing.Point;
using Rect = System.Drawing.Rectangle;
using Size = System.Drawing.Size;

namespace DesktopPet.Physics;

// Both diagnostics share a fixed work-area world. Moving the HWND/camera never
// writes dynamic poses; pause and disposal apply to every registered body.
internal abstract class PhysicsDesktopView : IDesktopView
{
    protected Node3D Root { get; }
    protected readonly List<RigidBody3D> BodyNodes = new();
    protected readonly List<MeshInstance3D> MeshNodes = new();
    protected World3D PhysicsWorld { get; }
    private readonly Viewport _viewport;
    private readonly World3D? _previousWorld;
    private readonly bool _ownsWorld;
    private readonly List<(CollisionShape3D Node, BoxShape3D Shape)> _colliders = new();
    private (Vector3 Velocity, Vector3 Spin, bool Sleeping)[] _saved = [];
    private bool _disposed;
    public IReadOnlyList<RigidBody3D> Bodies => BodyNodes;
    public IReadOnlyList<MeshInstance3D> Meshes => MeshNodes;
    public Camera3D Camera { get; }
    public Rect WorkArea { get; }
    public float DepthHalfExtent { get; }
    public bool Paused { get; private set; } = true;
    public bool Invalidated { get; private set; }
    public bool Rotating { get => false; set { } }
    public string BackendName => PhysicsWorld.DirectSpaceState.GetClass();

    protected PhysicsDesktopView(Node parent, Rect workArea, string name,
        float depthHalfExtent = ProbeConfig.PhysicsDepthHalfExtent, World3D? sharedWorld = null)
    {
        if (workArea.Width < ProbeConfig.PhysicsMinimumWorkAreaPixels || workArea.Height < ProbeConfig.PhysicsMinimumWorkAreaPixels)
            throw new ArgumentException("The physics diagnostic requires at least 384×384 usable pixels.",nameof(workArea));
        if (!float.IsFinite(depthHalfExtent) || depthHalfExtent <= 0)
            throw new ArgumentOutOfRangeException(nameof(depthHalfExtent));
        WorkArea=workArea;
        DepthHalfExtent=depthHalfExtent;
        _viewport=parent.GetViewport();
        _previousWorld=_viewport.World3D;
        // The host keeps one world across replays; independent fixtures may still own theirs.
        PhysicsWorld=sharedWorld ?? new World3D();
        _ownsWorld=sharedWorld == null;
        Root=new Node3D { Name=name, PhysicsInterpolationMode=Node.PhysicsInterpolationModeEnum.Off };
        try
        {
            Camera=new Camera3D { Name="PhysicsCamera", Projection=Camera3D.ProjectionType.Orthogonal, Current=true };
            Root.AddChild(Camera);
            Root.AddChild(new DirectionalLight3D { RotationDegrees=new(-30,-35,0), LightEnergy=.65f });
            Root.AddChild(new WorldEnvironment { Environment=new Godot.Environment {
                BackgroundMode=Godot.Environment.BGMode.Color, BackgroundColor=new Color(0,0,0,0),
                AmbientLightSource=Godot.Environment.AmbientSource.Color, AmbientLightColor=Colors.White, AmbientLightEnergy=.6f } });
            var width=workArea.Width/ProbeConfig.PhysicsPixelsPerUnit;
            var height=(workArea.Height-ProbeConfig.GroundInsetPixels)/ProbeConfig.PhysicsPixelsPerUnit;
            var wall=ProbeConfig.PhysicsWallThickness;
            var depth=DepthHalfExtent*2;
            Wall("Floor",new(width/2,-wall/2,0),new(width+2*wall,wall,depth+2*wall));
            Wall("Ceiling",new(width/2,height+wall/2,0),new(width+2*wall,wall,depth+2*wall));
            Wall("LeftWall",new(-wall/2,height/2,0),new(wall,height,depth+2*wall));
            Wall("RightWall",new(width+wall/2,height/2,0),new(wall,height,depth+2*wall));
            Wall("FrontWall",new(width/2,height/2,(depth+wall)/2),new(width,height,wall));
            Wall("BackWall",new(width/2,height/2,-(depth+wall)/2),new(width,height,wall));
            _viewport.World3D=PhysicsWorld;
            parent.AddChild(Root);
            var client=parent.GetWindow().Size;
            ConfigureClient(new Rect(workArea.Location,new Size(client.X,client.Y)));
        }
        catch { Dispose(); throw; }
    }

    private void Wall(string name, Vector3 position, Vector3 size)
    {
        var wall=new StaticBody3D { Name=name, Position=position };
        AttachBoxCollision(wall,size);
        Root.AddChild(wall);
    }

    protected void AttachBoxCollision(CollisionObject3D owner,Vector3 size,float? margin = null)
    {
        if (margin.HasValue && (!float.IsFinite(margin.Value) || margin.Value < 0))
            throw new ArgumentOutOfRangeException(nameof(margin));
        var shape=new BoxShape3D { Size=size };
        if (margin.HasValue) shape.Margin=margin.Value;
        var node=new CollisionShape3D { Name=owner.Name+"Shape", Shape=shape };
        _colliders.Add((node,shape));
        owner.AddChild(node);
    }

    public Point DesiredClientOrigin(Size client)
    {
        var center=Vector3.Zero;
        var mass=0f;
        foreach (var body in Bodies) { center+=body.GlobalPosition*body.Mass; mass+=body.Mass; }
        if (mass<=0) throw new InvalidOperationException("No dynamic bodies registered for physics tracking.");
        center/=mass;
        return new Point((int)Math.Round(WorkArea.Left+center.X*ProbeConfig.PhysicsPixelsPerUnit-client.Width/2f),
            (int)Math.Round(WorkArea.Bottom-ProbeConfig.GroundInsetPixels-center.Y*ProbeConfig.PhysicsPixelsPerUnit-client.Height/2f));
    }

    public void ConfigureClient(Rect client)
    {
        if (client.Width<=0 || client.Height<=0) throw new ArgumentException("Empty physics view client.",nameof(client));
        Camera.Size=client.Height/ProbeConfig.PhysicsPixelsPerUnit;
        Camera.Position=new Vector3((client.Left+client.Width/2f-WorkArea.Left)/ProbeConfig.PhysicsPixelsPerUnit,
            (WorkArea.Bottom-ProbeConfig.GroundInsetPixels-client.Top-client.Height/2f)/ProbeConfig.PhysicsPixelsPerUnit,6);
    }

    public void SetPaused(bool paused)
    {
        if (_disposed || !paused && Invalidated || paused==Paused) return;
        if (paused)
        {
            // Process-frame callbacks can see node values from the preceding
            // sync. Preserve the solver's current momentum, including contacts
            // completed since then, before changing the bodies to static.
            _saved=Bodies.Select(CaptureMotion).ToArray();
            foreach (var body in Bodies) body.Freeze=true;
        }
        else
        {
            for (var i=0;i<Bodies.Count;i++)
            {
                var body=Bodies[i];
                // Initial state belongs to the constructor; subsequent pauses
                // restore individual momentum instead of zeroing the assembly.
                var state=_saved.Length==Bodies.Count ? _saved[i] : (body.LinearVelocity,body.AngularVelocity,body.Sleeping);
                body.Freeze=false;
                body.LinearVelocity=state.Item1; body.AngularVelocity=state.Item2; body.Sleeping=state.Item3;
            }
        }
        Paused=paused;
    }

    private static (Vector3 Velocity,Vector3 Spin,bool Sleeping) CaptureMotion(RigidBody3D body)
    {
        var rid=body.GetRid();
        return (PhysicsServer3D.BodyGetState(rid,PhysicsServer3D.BodyState.LinearVelocity).AsVector3(),
            PhysicsServer3D.BodyGetState(rid,PhysicsServer3D.BodyState.AngularVelocity).AsVector3(),
            PhysicsServer3D.BodyGetState(rid,PhysicsServer3D.BodyState.Sleeping).AsBool());
    }

    public void Invalidate() { SetPaused(true); Invalidated=true; }
    public void Step(double delta) { }
    public void Flash(Vector2 position) { }
    public Point[][] Project(Size clientSize,Vector2 viewportSize) => BoxProjection.Project(Camera,MeshNodes,clientSize,viewportSize);
    public abstract object Snapshot();

    public void Dispose()
    {
        if (_disposed) return;
        SetPaused(true);
        Root.GetParent()?.RemoveChild(Root);
        // A C# RefCounted wrapper has its own native reference. QueueFree on the
        // nodes alone leaves these shapes waiting for GC across repeated replays.
        foreach (var collider in _colliders)
        {
            if (GodotObject.IsInstanceValid(collider.Node)) collider.Node.Shape=null;
            if (GodotObject.IsInstanceValid(collider.Shape)) collider.Shape.Dispose();
        }
        _colliders.Clear();
        Root.QueueFree();
        _viewport.World3D=_previousWorld;
        if (_ownsWorld) PhysicsWorld.Dispose();
        _disposed=true;
    }
}
