using DesktopPet.Input;
using Godot;

namespace DesktopPet.Rendering;

// Optional visual feedback. Neither this marker nor the tint participates in
// picking or the native input region; the six original meshes remain authoritative.
internal sealed class PickFeedback
{
    private readonly MeshInstance3D _marker;
    private readonly StandardMaterial3D _highlight;
    private MeshInstance3D? _selected;
    private Material? _original;
    private Vector3 _localPoint;

    public PickFeedback(Node3D world, StandardMaterial3D skin)
    {
        _highlight = (StandardMaterial3D)skin.Duplicate();
        _highlight.AlbedoColor = new Color(.5f,1,.45f);
        var radius = ProbeConfig.PickMarkerRadiusPixels / SteveView.PixelsPerUnit;
        _marker = new MeshInstance3D
        {
            Name = "PickMarker", Visible = false,
            Mesh = new SphereMesh { Radius = radius, Height = radius * 2, RadialSegments = 12, Rings = 6 },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Colors.Yellow,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        world.AddChild(_marker);
    }

    public void Show(MeshInstance3D mesh, PartHit hit)
    {
        Clear();
        _selected = mesh; _original = mesh.MaterialOverride; _localPoint = hit.MeshLocalPoint;
        mesh.MaterialOverride = _highlight;
        _marker.Visible = true;
        Update();
    }

    public void Update()
    {
        if (_selected != null) _marker.GlobalPosition = _selected.GlobalTransform * _localPoint;
    }

    public void Clear()
    {
        if (_selected != null && GodotObject.IsInstanceValid(_selected)) _selected.MaterialOverride = _original;
        _selected = null; _original = null;
        _marker.Visible = false;
    }
}
