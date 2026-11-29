using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DesktopPet.Rendering;
using Godot;

namespace DesktopPet;

public partial class Probe
{
    private string? _wearProfile;
    partial void IsProfileSwitchBusy(ref bool busy);
    private void WatchUserSkin(byte[] defaultPng)
    {
        var directory = System.Environment.GetEnvironmentVariable("STEVE_SKIN_CANDIDATE_STORE")
            ?? Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "DesktopStevePet", "Skins");
        var path = Path.Combine(Path.GetFullPath(directory), "skin-selection.v1.json");
        var texture = _autonomyPreviewSkin ?? throw new InvalidOperationException("Missing validated default skin.");
        var shownHash = Fingerprint(defaultPng);
        string mode = "default", status = "皮肤：默认外观", lastError = "";
        (long Time, long Length)? previous = null;
        int polls = 0;
        string? proof = System.Environment.GetEnvironmentVariable("STEVE_SKIN_CANDIDATE_PROOF");
        string? capturedState = null;
        int captureNumber = 0;

        void Refresh()
        {
            try
            {
                (long Time, long Length) stamp;
                try { var info = new FileInfo(path); stamp = info.Exists ? (info.LastWriteTimeUtc.Ticks, info.Length) : (0,-1); }
                catch (FileNotFoundException) { stamp = (0,-1); }
                catch (DirectoryNotFoundException) { stamp = (0,-1); }
                if (stamp != previous || ++polls >= 20)
                {
                    previous = stamp;
                    polls = 0;
                    byte[] wanted = defaultPng;
                    string nextMode = "default";
                    string? nextProfile=null;
                    if (stamp.Item2 >= 0)
                    {
                        using var stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
                        if (stream.Length is < 1 or > 144 * 1024) throw new InvalidDataException("Invalid skin selection length.");
                        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
                        using var document = JsonDocument.Parse(bytes);
                        var selection = document.RootElement;
                        if (!selection.GetProperty("schema").TryGetInt32(out int schema) || schema != 1 ||
                            selection.GetProperty("model").GetString() != "classic") throw new InvalidDataException("Unknown skin selection.");
                        nextMode = selection.GetProperty("mode").GetString() ?? "";
                        string? selectedHash = selection.GetProperty("sha256").GetString();
                        string? encoded = selection.GetProperty("pngBase64").GetString();
                        if (nextMode == "custom")
                        {
                            if(selection.TryGetProperty("bodyProfile",out var profile)){
                                string? key=profile.GetString();
                                if(key!="classic"){
                                    if(key==null || !Blockmate.Shared.ClothingProfile.IsFemale(key))
                                        throw new InvalidDataException("Unknown wearable body profile.");
                                    nextProfile=Blockmate.Shared.ClothingProfile.Female;
                                }
                            }
                            wanted = Convert.FromBase64String(encoded ?? "");
                            if (wanted.Length is < 57 or > 96 * 1024 || Fingerprint(wanted) != selectedHash)
                                throw new InvalidDataException("Selected PNG hash/length mismatch.");
                        }
                        else if (nextMode != "default" || selectedHash != null || encoded != null)
                            throw new InvalidDataException("Invalid default selection.");
                    }
                    string wantedHash = Fingerprint(wanted);
                    if(nextProfile!=_wearProfile){
                        bool busy=false;IsProfileSwitchBusy(ref busy);
                        if(busy){previous=null;return;}
                    }
                    if (wantedHash != shownHash || nextMode != mode || nextProfile!=_wearProfile)
                    {
                        using var pixels = DecodeSelection(wanted);
                        using var old = texture.GetImage() ?? throw new InvalidOperationException("Cannot preserve current texture.");
                        pixels.Convert(old.GetFormat());
                        string pixelHash = Fingerprint(pixels.GetData());
                        try
                        {
                            if (pixels.GetSize() == old.GetSize()) texture.Update(pixels);
                            else texture.SetImage(pixels);
                            using var actual = texture.GetImage();
                            if (actual == null || actual.GetSize() != pixels.GetSize() ||
                                Fingerprint(actual.GetData()) != pixelHash) throw new InvalidOperationException("Texture read-back mismatch.");
                            if(_view is SteveView live)live.TorsoProfile=nextProfile;
                        }
                        catch { texture.SetImage(old); throw; }
                        shownHash = wantedHash;
                        mode = nextMode;
                        _wearProfile=nextProfile;_regionDirty=true;
                        _log!.Write("user-skin-applied", new { mode, pngSha256 = shownHash, pixelSha256 = pixelHash,
                            bodyProfile=nextProfile??"classic", textureId = texture.GetInstanceId(), width = pixels.GetWidth(), textureReadback = true });
                    }
                    status = mode == "custom" ? "皮肤：已应用自定义外观" : "皮肤：默认外观";
                    lastError = "";
                }
            }
            catch (Exception error)
            {
                status = "皮肤切换失败：保持原外观";
                if (error.Message != lastError)
                {
                    _log!.Write("user-skin-rejected", new { error = error.Message, retainedMode = mode, retainedHash = shownHash });
                    lastError = error.Message;
                }
            }
            if (_autonomyMenu is { } menu)
            {
                const int statusId = 220;
                var index = menu.GetItemIndex(statusId);
                if (index < 0) { menu.AddSeparator(); menu.AddItem(status, statusId); menu.SetItemDisabled(menu.GetItemIndex(statusId), true); }
                else if (menu.GetItemText(index) != status) menu.SetItemText(index, status);
            }
            string state = shownHash + ":" + _wearProfile + ":" +lastError;
            if (proof != null && state != capturedState && _view is SteveView view && !_quitting)
            {
                capturedState = state;
                _ = Capture(++captureNumber, view, mode, shownHash, lastError,_wearProfile);
            }
        }
        async Task Capture(int number, SteveView view, string observedMode, string sha256, string rejection,string? profile)
        {
            try
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (_quitting || _view != view || shownHash != sha256 || profile!=view.TorsoProfile) return;
                var parts = view.Root.FindChildren("*","MeshInstance3D",true,false).OfType<MeshInstance3D>().Where(m=>m.IsVisibleInTree()).ToArray();
                if (parts.Length != 6 || parts.Any(part => part.GetActiveMaterial(0) is not StandardMaterial3D surface ||
                    surface.AlbedoTexture?.GetInstanceId() != texture.GetInstanceId())) throw new InvalidDataException("Actual Steve materials differ.");
                using var viewportTexture = GetViewport().GetTexture();
                using var frame = viewportTexture.GetImage();
                string pathPng = Path.Combine(proof!, $"{number:D2}-{observedMode}.png");
                if (File.Exists(pathPng) || frame.SavePng(pathPng) != Error.Ok) throw new IOException("Cannot write host verification frame.");
                _log!.Write("user-skin-frame", new { number, mode = observedMode, sha256, rejection, partCount = parts.Length,
                    bodyProfile=profile??"classic", textureId = texture.GetInstanceId(), width = texture.GetWidth(), pathPng });
            }
            catch (Exception error) { _log?.Write("user-skin-frame-failed", new { error = error.ToString() }); }
        }
        Refresh();
        var timer = new Godot.Timer { WaitTime = .75, OneShot = false, Name = "UserSkinChanges" };
        AddChild(timer);
        timer.Timeout += Refresh;
        timer.Start();
    }

    private static string Fingerprint(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static Image DecodeSelection(byte[] bytes)
    {
        ReadOnlySpan<byte> signature = [137,80,78,71,13,10,26,10];
        if (bytes.Length < 57 || !bytes.AsSpan(0,8).SequenceEqual(signature) ||
            !bytes.AsSpan(12,4).SequenceEqual("IHDR"u8) || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(8,4)) != 13)
            throw new InvalidDataException("Expected a static classic PNG.");
        uint side = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16,4));
        if (side is not (64 or 128) || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20,4)) != side)
            throw new InvalidDataException("Expected a square 64 or 128 pixel classic PNG.");
        int offset = 8; bool imageData = false, ended = false;
        while (offset <= bytes.Length - 12)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset,4));
            if (length > bytes.Length-offset-12) throw new InvalidDataException("Invalid PNG chunk.");
            string kind = Encoding.ASCII.GetString(bytes,offset+4,4);
            if (kind is not ("IHDR" or "PLTE" or "IDAT" or "IEND" or "tRNS" or "sRGB" or "gAMA" or "cHRM" or "pHYs" or "bKGD" or "sBIT" or "tEXt" or "tIME"))
                throw new InvalidDataException("Unsupported PNG chunk: "+kind);
            if (kind == "IDAT") imageData = true;
            offset += 12+(int)length;
            if (kind == "IEND") { ended = length == 0 && offset == bytes.Length; break; }
        }
        if (!imageData || !ended) throw new InvalidDataException("Incomplete PNG.");
        var image = new Image();
        try
        {
            if (image.LoadPngFromBuffer(bytes) != Error.Ok || image.GetWidth() != side || image.GetHeight() != side)
                throw new InvalidDataException("PNG decode failed.");
            image.Convert(Image.Format.Rgba8);
            var pixels = image.GetData();
            int width = image.GetWidth(), scale = width / 64;
            foreach (var part in SteveGeometry.Parts)
                for (int row=0; row<(part.Depth+part.Height)*scale; row++)
                {
                    bool cap = row < part.Depth*scale;
                    int begin = cap ? part.Depth : 0;
                    int end = cap ? part.Depth+2*part.Width : 2*(part.Depth+part.Width);
                    int rowOffset = (part.AtlasY * scale + row) * width + part.AtlasX * scale;
                    for (int column=begin*scale; column<end*scale; column++)
                        if (pixels[(rowOffset+column)*4+3] != 255)
                            throw new InvalidDataException("Classic base faces must be opaque.");
                }
            return image;
        }
        catch { image.Dispose(); throw; }
    }
}
