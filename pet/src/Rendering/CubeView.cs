using Godot;
using Point = System.Drawing.Point;

namespace DesktopPet.Rendering;

// The same eight mesh corners drive the visible geometry and its OS silhouette.
// No physics or character skeleton is needed to validate the desktop host.
internal sealed class CubeView : IDesktopView
{
    private readonly Node3D _world;
    private readonly Camera3D _camera;
    private readonly MeshInstance3D[] _cubes;
    private readonly StandardMaterial3D[] _materials;
    private readonly Color[] _colors = [new("e27a48"), new("49aed6")];
    private readonly double[] _flashUntil = new double[2];
    private double _time;

    public bool TwoCubes { get; set; } = true;
    public bool Rotating { get; set; }

    public CubeView(Node parent)
    {
        var world = _world = new Node3D { Name = "CubeScene" };
        parent.AddChild(world);
        _camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal,
            Size = ProbeConfig.CameraSize, Position = new Vector3(0, 0, 6), Current = true };
        world.AddChild(_camera);
        world.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-35, -25, 0), LightEnergy = 0.8f });
        world.AddChild(new WorldEnvironment { Environment = new Godot.Environment {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0, 0, 0, 0),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White, AmbientLightEnergy = 0.65f } });
        _cubes = new MeshInstance3D[2];
        _materials = new StandardMaterial3D[2];
        for (var i = 0; i < _cubes.Length; i++)
        {
            _materials[i] = new StandardMaterial3D { AlbedoColor = _colors[i], Roughness = 1 };
            _cubes[i] = new MeshInstance3D { Name = $"Cube{i + 1}",
                Mesh = new BoxMesh { Size = Vector3.One * ProbeConfig.CubeSide },
                MaterialOverride = _materials[i], RotationDegrees = new Vector3(20, 30, 0) };
            world.AddChild(_cubes[i]);
            // Opaque black and near-black patches rule out accidental chroma-key transparency.
            for (var patch = 0; patch < 2; patch++)
                _cubes[i].AddChild(new MeshInstance3D {
                    Mesh = new QuadMesh { Size = new Vector2(0.18f, 0.18f) },
                    Position = new Vector3(patch == 0 ? -0.16f : 0.16f, 0, ProbeConfig.CubeSide / 2 + 0.001f),
                    MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                        AlbedoColor = patch == 0 ? Colors.Black : new Color(0.025f, 0.025f, 0.025f, 1) } });
        }
        Step(0);
    }

    public void Step(double delta)
    {
        _time += delta;
        for (var i = 0; i < _cubes.Length; i++)
        {
            _cubes[i].Visible = i == 0 || TwoCubes;
            _cubes[i].Position = new Vector3(TwoCubes ? (i == 0 ? -ProbeConfig.CubeOffset : ProbeConfig.CubeOffset) : 0, 0, 0);
            if (Rotating) _cubes[i].RotateY(Mathf.DegToRad(ProbeConfig.DegreesPerSecond) * (float)delta);
            _materials[i].AlbedoColor = _time < _flashUntil[i] ? Colors.LightGreen : _colors[i];
        }
    }

    public Point[][] Project(System.Drawing.Size clientSize, Vector2 viewportSize)
        => BoxProjection.Project(_camera, _cubes, clientSize, viewportSize);

    public void Dispose()
    {
        _world.GetParent()?.RemoveChild(_world);
        _world.QueueFree();
    }

    public void Flash(Vector2 position)
    {
        var index = TwoCubes && position.X > _camera.GetViewport().GetVisibleRect().Size.X / 2 ? 1 : 0;
        _flashUntil[index] = _time + ProbeConfig.ClickFlashSeconds;
    }
}
