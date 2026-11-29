using Godot;
using DesktopPet.Rendering;
using DrawingRect = System.Drawing.Rectangle;

namespace DesktopPet;

public partial class Probe
{
    private readonly Dictionary<string,int> _loopFrameCounts = new();
    private string? _loopFramePhase;
    private double _loopLastFrameTime;
    private int _loopFrameNumber;
    private readonly string? _loopStudyPart = System.Environment.GetEnvironmentVariable("STEVE_LOOP_STUDY_PART");
    private readonly string? _loopRegrabPart = System.Environment.GetEnvironmentVariable("STEVE_LOOP_REGRAB_PART");

    // Opt-in desktop QA. Confirm the rounded OS pixel against the ordinary
    // production picker before giving a test driver a click target.
    private int[]? VisibleStudyPoint(SteveView view, DrawingRect client, Vector2 viewport, string requested)
    {
        for (int i = 0; i < SteveGeometry.Parts.Count; i++)
        {
            var spec = SteveGeometry.Parts[i];
            if (spec.Name != requested) continue;
            var mesh = view.LoopMeshes[i];
            var local = spec.Name.EndsWith("Arm") || spec.Name.EndsWith("Leg")
                ? Vector3.Down * spec.Size.Y * .27f : Vector3.Zero;
            int[]? ProbePoint(Vector3 sample)
            {
                var pixel = view.Camera.UnprojectPosition(mesh.ToGlobal(sample));
                int cx = (int)Math.Round(pixel.X * client.Width / viewport.X);
                int cy = (int)Math.Round(pixel.Y * client.Height / viewport.Y);
                var rounded = new Vector2(cx * viewport.X / client.Width, cy * viewport.Y / client.Height);
                return view.Pick(rounded, client.Size, viewport)?.PartId == spec.Name ? [client.X+cx,client.Y+cy] : null;
            }
            if (ProbePoint(local) is {} preferred) return preferred;
            // A raised knee can cover the centre of the shirt while its upper
            // corners remain pickable. Ask the ordinary picker about those too.
            foreach (float y in new[]{.33f,.17f,-.15f,-.33f})
                foreach (float x in new[]{0f,.28f,-.28f})
                    if (ProbePoint(new(spec.Size.X*x,spec.Size.Y*y,spec.Size.Z*.49f)) is {} exposed)
                        return exposed;
        }
        return null;
    }

    // Opt-in test evidence. The application viewport contains only the pet;
    // never capture the user's desktop or other windows.
    private void MaybeSaveLoopFrame(string owner)
    {
        string? directory = System.Environment.GetEnvironmentVariable("STEVE_LOOP_FRAMES");
        bool studyWalk=System.Environment.GetEnvironmentVariable("STEVE_WALK_STUDY")=="1";
        bool studyHold = !string.IsNullOrEmpty(_loopStudyPart);
        if (string.IsNullOrEmpty(directory) || _loopFrameNumber >= (studyHold ? 220 : studyWalk ? 145 : 110)) return;
        var now = _lifetime.Elapsed.TotalSeconds;
        var change = _loopFramePhase != owner;
        if (change) { _loopFramePhase = owner; _loopFrameCounts[owner] = 0; }
        double gap=owner=="animation" ? (studyWalk ? .26 : .24) : studyHold ? .038 : owner=="recovery" ? .095 : .15;
        int phaseLimit = owner=="animation" ? (studyWalk?145:2) : studyHold ? 150 : 32;
        if (!change && (now - _loopLastFrameTime < gap || _loopFrameCounts[owner] >= phaseLimit)) return;
        _loopLastFrameTime = now;
        _loopFrameCounts[owner]++;
        using var viewportTexture = GetViewport().GetTexture();
        using var image = viewportTexture.GetImage();
        var used = image.GetUsedRect();
        if (used.Size.X <= 0 || used.Size.Y <= 0) return;
        using var crop = image.GetRegion(used);
        var file = Path.Combine(directory,$"{++_loopFrameNumber:000}-{owner}.png");
        if (crop.SavePng(file) == Error.Ok)
            _log?.Write("loop-frame",new{owner,file=Path.GetFileName(file),now,x=used.Position.X,y=used.Position.Y,w=used.Size.X,h=used.Size.Y});
    }
}
