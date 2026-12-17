using Godot;
using DesktopPet.Animation;
using DesktopPet.Input;
using DrawingSize = System.Drawing.Size;
using Point = System.Drawing.Point;

namespace DesktopPet.Rendering;

// Six rigid cuboids. Mesh vertices are in world-sized units; joint placement is
// explicit, so a later pose can rotate a whole limb without adding elbow/knee bones.
internal sealed class SteveView : ICharacterView
{
    private readonly Node3D _world;
    private readonly MeshInstance3D[] _parts;
    private readonly StandardMaterial3D _material;
    private double _time;
    private double _flashUntil;
    private bool _disposed;
    private PickFeedback? _pickFeedback;

    private Mesh? classicTorso;
    private readonly Dictionary<string,ArrayMesh> torsoMeshes=new();
    private string? torsoProfile;
    public string? TorsoProfile
    {
        get => torsoProfile;
        set
        {
            if(value==torsoProfile)return;
            classicTorso??=_parts[1].Mesh;
            var surface=FullTorsoGeometry.FromProfile(value);
            Mesh next=classicTorso;
            if(surface!=null){
                if(!torsoMeshes.TryGetValue(value!,out var mesh))torsoMeshes[value!]=mesh=surface.Build();
                next=mesh;
            }
            _parts[1].Mesh=next;torsoProfile=value;
            _projected=null;
        }
    }
    public Node3D Root { get; }
    public Camera3D Camera { get; }
    public bool Rotating { get; set; }

    public SteveView(Node parent, Texture2D? previewTexture = null)
    {
        _material = SteveGeometry.CreateMaterial(previewTexture);
        _world = new Node3D { Name = "SteveScene" };
        Root = new Node3D { Name = "Steve" };
        Camera = new Camera3D
        {
            Name = "CharacterCamera", Projection = Camera3D.ProjectionType.Orthogonal,
            Current = true
        };
        _world.AddChild(Root);
        _world.AddChild(Camera);
        _world.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-25, -30, 0), LightEnergy = 0.55f,
            ShadowEnabled = false
        });
        _world.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0, 0, 0, 0),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = Colors.White, AmbientLightEnergy = 0.75f
            }
        });
        _parts = SteveGeometry.Parts.Select(Part).ToArray();
        parent.AddChild(_world);
        ConfigureViewport(parent.GetWindow().Size.Y);
    }

    // Camera pan compensates movement of the small native window. Neither the
    // simulation nor its coordinates are moved by following the pet.
    private LoopKneeView? _loopKnees;
    public void SetLoopBend(float angle) => SetLoopBend(angle, angle);
    public void SetLoopBend(float left, float right)
    {
        if (Math.Max(left,right) <= .24f && _loopKnees == null) return;
        (_loopKnees ??= new LoopKneeView(_parts)).Show(left,right);
    }
    public Vector2 LoopPan { get; set; }
    public IReadOnlyList<MeshInstance3D> LoopMeshes => _parts;
    public void UpdateLoopCamera(int height) => ConfigureViewport(height);

    private void ConfigureViewport(int clientHeight)
    {
        float size = clientHeight / PixelsPerUnit;
        var position = new Vector3(LoopPan.X, LoopPan.Y + size / 2 - ProbeConfig.GroundInsetPixels / PixelsPerUnit, 6);
        if (Camera.Size != size) Camera.Size = size;
        if (Camera.Position != position) Camera.Position = position;
    }

    public static float PixelsPerUnit { get; internal set; } = ProbeConfig.CharacterHeightPixels / 2f;

    public void SetYaw(float degrees)
    {
        // Direct orientation and the optional Step rotation are diagnostic
        // controls; named poses do not yet introduce an animation-owner scheduler.
        ClearPick();
        Root.Position = Vector3.Zero;
        Root.RotationDegrees = new Vector3(0, degrees, 0);
        foreach (var part in _parts) ((Node3D)part.GetParent()).Rotation = Vector3.Zero;
    }

    public void ApplyWalk(WalkPose pose, double forwardPixelRemainder)
    {
        // Keep direct gait sampling available to the geometry diagnostics.
        ApplyPose(new PetPose(0, pose.RootHeight, -pose.SideOffset, Math.PI / 2, pose.BodyRoll, 0,
            pose.LeftLegAngle, pose.RightLegAngle, pose.LeftArmAngle, pose.RightArmAngle, 0, 0), forwardPixelRemainder);
    }

    public void ApplyPose(PetPose pose, double horizontalPixelRemainder) =>
        ApplyNamedPose(CharacterPose.FromLegacy(pose), horizontalPixelRemainder);

    public void ApplyNamedPose(CharacterPose pose, double horizontalPixelRemainder)
    {
        pose.ValidateSixBoxCompatibility();
        // Some in-window diagnostics pass a complete signed pixel displacement.
        // The host supplies [0,1), but that is not a restriction on this entry point.
        if (!double.IsFinite(horizontalPixelRemainder) || horizontalPixelRemainder < -float.MaxValue ||
            horizontalPixelRemainder > float.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(horizontalPixelRemainder),
                "Horizontal displacement must be finite and within the finite float range.");

        // Order matches the contact solver. The host carries whole screen pixels;
        // Root.X is consumed there. Retain its supplied remainder here even
        // through a turn or a direction change. All validation precedes writes.
        Root.Basis = new Basis(Vector3.Up, (float)pose.Root.Rotation.Yaw)
            * new Basis(Vector3.Back, (float)pose.Root.Rotation.Roll) * new Basis(Vector3.Right, (float)pose.Root.Rotation.Pitch);
        Root.Position = new Vector3((float)horizontalPixelRemainder / PixelsPerUnit, (float)pose.Root.Y, (float)pose.Root.Z);
        ((Node3D)_parts[0].GetParent()).Basis = new Basis(Vector3.Up, (float)pose.Head.Yaw)
            * new Basis(Vector3.Right, (float)pose.Head.Pitch);
        ((Node3D)_parts[2].GetParent()).Rotation = new Vector3((float)pose.LeftUpperArm.Pitch,0,0);
        ((Node3D)_parts[3].GetParent()).Rotation = new Vector3((float)pose.RightUpperArm.Pitch,0,0);
        ((Node3D)_parts[4].GetParent()).Rotation = new Vector3((float)pose.LeftUpperLeg.Pitch,0,0);
        ((Node3D)_parts[5].GetParent()).Rotation = new Vector3((float)pose.RightUpperLeg.Pitch,0,0);
    }

    public void Step(double delta)
    {
        _time += delta;
        if (Rotating) Root.RotateY(Mathf.DegToRad(ProbeConfig.DegreesPerSecond) * (float)delta);
        _material.AlbedoColor = _time < _flashUntil ? Colors.LightGreen : Colors.White;
        _pickFeedback?.Update();
    }

    private readonly Transform3D[] _projectedTransforms = new Transform3D[6];
    private Point[][]? _projected;
    private DrawingSize _projectedClient;
    private Vector2 _projectedViewport, _projectedPan;
    private float _projectedSize;

    public Point[][] Project(DrawingSize clientSize, Vector2 viewportSize)
    {
        ConfigureViewport(clientSize.Height);
        if (_loopKnees?.Active == true)
        {
            _projected = null;
            return [..BoxProjection.Project(Camera, _parts, clientSize, viewportSize), .._loopKnees.Project(Camera, clientSize, viewportSize)];
        }
        bool same = _projected != null && clientSize == _projectedClient && viewportSize == _projectedViewport && LoopPan == _projectedPan && Camera.Size == _projectedSize;
        for (int i = 0; i < _parts.Length; i++)
        {
            var transform = _parts[i].GlobalTransform;
            same &= transform == _projectedTransforms[i];
            _projectedTransforms[i] = transform;
        }
        if (same) return _projected!;
        _projectedSize = Camera.Size; _projectedClient = clientSize;
        _projectedViewport = viewportSize;
        _projectedPan = LoopPan;
        return _projected = BoxProjection.Project(Camera, _parts, clientSize, viewportSize);
    }

    // Input is already restricted to the projected body by the desktop host.
    public void Flash(Vector2 position) => _flashUntil = _time + ProbeConfig.ClickFlashSeconds;

    public PartHit? Pick(Vector2 viewportPoint, DrawingSize clientSize, Vector2 viewportSize)
    {
        if (clientSize.Width <= 0 || clientSize.Height <= 0 || !viewportSize.IsFinite()
            || viewportSize.X <= 0 || viewportSize.Y <= 0) throw new ArgumentException("Pick requires a valid viewport.");
        if (!viewportPoint.IsFinite() || viewportPoint.X < 0 || viewportPoint.Y < 0
            || viewportPoint.X >= viewportSize.X || viewportPoint.Y >= viewportSize.Y) return null;
        ConfigureViewport(clientSize.Height);
        var hit=PartPicker.Pick(Camera, _parts, viewportPoint);
        return hit is { } actual && _loopKnees?.CoversHit(Camera,viewportPoint,actual.ScenePoint)==true ? null : hit;
    }

    public void ShowPick(PartHit? hit)
    {
        ClearPick();
        if (hit is not { } selected) return;
        _pickFeedback ??= new PickFeedback(_world, _material);
        _pickFeedback.Show(_parts.Single(p => p.GetParent().Name == selected.PartId), selected);
    }

    public void ClearPick() => _pickFeedback?.Clear();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!GodotObject.IsInstanceValid(_world)) return;
        ClearPick();
        _loopKnees?.Dispose(); _loopKnees=null;
        _world.GetParent()?.RemoveChild(_world);
        _world.QueueFree();
    }

    private MeshInstance3D Part(StevePartGeometry part)
    {
        var pivot = new Node3D { Name = part.Name, Position = part.Pivot };
        var mesh = SteveGeometry.CreateMesh(part, _material);
        mesh.Position = part.CenterOffset;
        pivot.AddChild(mesh);
        Root.AddChild(pivot);
        return mesh;
    }
}
