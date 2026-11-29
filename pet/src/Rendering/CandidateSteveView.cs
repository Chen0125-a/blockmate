using DesktopPet.Animation;
using DesktopPet.JointPreview;
using Godot;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace DesktopPet.Rendering;

// Opt-in animation display. Its baked mesh coordinates must never be handed to
// the old box grab/COM protocol. It owns no physical bodies or mouse constraint.
internal sealed class CandidateSteveView : ICharacterView
{
    private readonly Node3D _world = null!;
    private readonly StandardMaterial3D _material;
    private readonly Godot.Environment _environment = null!;
    private readonly StaticStevePreview _source = null!;
    private readonly IReadOnlySet<string> _pieceNames = null!;
    private bool _dirty = true, _disposed;
    private double _time, _flashUntil;
    private MeshSurfaceMap? _surface;

    public RenderedBodyModel Model { get; } = null!;
    public Node3D Root => Model.Root;
    public Camera3D Camera { get; }
    public MeshSurfaceMap Surface => !_dirty && _surface is not null ? _surface : Capture();
    public bool Rotating { get; set; }

    public CandidateSteveView(Node parent)
    {
        // Keep the existing distributable, self-made skin. The historical test
        // fixture's locally sourced template is deliberately not a runtime input.
        _material = SteveGeometry.CreateMaterial();
        _material.TextureRepeat = false;
        try
        {
            _world = new Node3D { Name = "CandidateScene" };
            _environment = new Godot.Environment {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new(0, 0, 0, 0),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = Colors.White, AmbientLightEnergy = .75f };
            Camera = new Camera3D { Name = "CandidateCamera", Projection = Camera3D.ProjectionType.Orthogonal,
                Current = true, Far = 20 };
            _world.AddChild(Camera);
            _world.AddChild(new DirectionalLight3D { RotationDegrees = new(-25, -30, 0),
                LightEnergy = .55f, ShadowEnabled = false });
            _world.AddChild(new WorldEnvironment { Environment = _environment });
            _source = new StaticStevePreview(_material, createReference: false) { Visible = false };
            _world.AddChild(_source);
            parent.AddChild(_world);
            _source.SetWalkingStudy(default);
            var partition = HipPartitionGeometry.BuildWalking(_source.GetBodyPieces(), _source.GetLandmarksPixels());
            Model = new RenderedBodyModel(_world, partition.Pieces, _material);
            _pieceNames = partition.Pieces.Select(p => p.Name).ToHashSet();
            ConfigureViewport(parent.GetWindow().Size.Y);
        }
        catch { Dispose(); throw; }
    }

    private void ConfigureViewport(int height)
    {
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        Camera.Size = height / SteveView.PixelsPerUnit;
        Camera.Position = new(0, Camera.Size / 2 - ProbeConfig.GroundInsetPixels / SteveView.PixelsPerUnit, 6);
    }

    public void SetYaw(float degrees)
    {
        if (!float.IsFinite(degrees)) throw new ArgumentOutOfRangeException(nameof(degrees));
        var pose = default(CharacterPose) with { Root = new(0, 0, 0, new(0, Mathf.DegToRad(degrees), 0)) };
        ApplyNamedPose(pose, 0);
    }

    public void ApplyNamedPose(CharacterPose pose, double horizontalPixelRemainder)
    {
        if (!double.IsFinite(horizontalPixelRemainder) || Math.Abs(horizontalPixelRemainder) > float.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(horizontalPixelRemainder));
        _source.SetWalkingStudy(pose); // Validates the bounded straight-limb pose before any writes.
        var partition = HipPartitionGeometry.BuildWalking(_source.GetBodyPieces(), _source.GetLandmarksPixels());
        Model.ReplaceSurfaces(partition.Pieces, _pieceNames, _material);
        Model.ApplyWorldPose(pose);
        Root.Position = new((float)horizontalPixelRemainder / SteveView.PixelsPerUnit, (float)pose.Root.Y, (float)pose.Root.Z);
        _dirty = true;
    }

    public void Step(double delta)
    {
        _time += delta;
        if (Rotating && delta != 0) { Root.RotateY(Mathf.DegToRad(ProbeConfig.DegreesPerSecond) * (float)delta); _dirty = true; }
        _material.AlbedoColor = _time < _flashUntil ? Colors.LightGreen : Colors.White;
    }

    private MeshSurfaceMap Capture()
    {
        _surface = MeshSurfaceMap.Capture(Root.GetChildren().OfType<MeshInstance3D>());
        _dirty = false;
        return _surface;
    }

    public Point[][] Project(Size clientSize, Vector2 viewportSize)
    {
        ConfigureViewport(clientSize.Height);
        return Surface.Project(Camera, clientSize, viewportSize);
    }

    public SurfaceHit? Pick(Vector2 viewportPoint, Size clientSize, Vector2 viewportSize)
    {
        if (clientSize.Width <= 0 || clientSize.Height <= 0 || !viewportSize.IsFinite() || viewportSize.X <= 0 || viewportSize.Y <= 0)
            throw new ArgumentException("A nonempty viewport is required");
        if (!viewportPoint.IsFinite() || viewportPoint.X < 0 || viewportPoint.Y < 0 || viewportPoint.X >= viewportSize.X || viewportPoint.Y >= viewportSize.Y)
            return null;
        ConfigureViewport(clientSize.Height);
        return Surface.Pick(Camera, viewportPoint);
    }

    public void Flash(Vector2 position) => _flashUntil = _time + ProbeConfig.ClickFlashSeconds;
    public void ClearPick() { _flashUntil = 0; _material.AlbedoColor = Colors.White; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Model?.Dispose();
        _surface = null;
        _source?.ReleaseOwnedResources();
        if (GodotObject.IsInstanceValid(_world)) _world.Free();
        _material.Dispose();
        _environment?.Dispose();
    }
}
