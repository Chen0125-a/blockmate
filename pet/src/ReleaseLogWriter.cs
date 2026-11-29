using Godot;
using System.Text.Json;
using Environment = System.Environment;

namespace DesktopPet.Diagnostics;

internal sealed class ReleaseLogWriter : IDisposable
{
    private const int Limit = 256 * 1024;
    private StreamWriter? _writer;
    private readonly bool _verbose = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEVE_LOOP_EVIDENCE"))
        || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("STEVE_SKIN_CANDIDATE_PROOF"));
    public string Path { get; }

    public ReleaseLogWriter()
    {
        var directory = _verbose ? ProjectSettings.GlobalizePath("user://logs")
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopStevePet", "Logs");
        Path = System.IO.Path.Combine(directory, $"{(_verbose ? "probe" : "pet")}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}.jsonl");
        try
        {
            Directory.CreateDirectory(directory);
            if (!_verbose)
            {
                foreach (var old in new DirectoryInfo(directory).EnumerateFiles("pet-*.jsonl")
                    .OrderByDescending(file => file.Name, StringComparer.Ordinal).Skip(2))
                {
                    try { old.Delete(); File.Delete(old.FullName + ".1"); }
                    catch (IOException) { } // A still-running instance owns this file.
                    catch (UnauthorizedAccessException) { }
                }
            }
            _writer = new StreamWriter(Path) { AutoFlush = true };
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Write(string kind, object data, double seconds)
    {
        if (_writer == null) return;
        if (!_verbose && kind is not ("fatal" or "menu-open" or "menu-close" or "menu-action-failed" or "user-skin-applied"
            or "user-skin-rejected" or "quit" or "health" or "frame-clock-reset" or "loop-grabbed" or "loop-release" or "loop-resume")) return;
        try
        {
            if (!_verbose && _writer.BaseStream.Position >= Limit)
            {
                _writer.Dispose();
                File.Move(Path, Path + ".1", true);
                _writer = new StreamWriter(Path) { AutoFlush = true };
            }
            _writer.WriteLine(JsonSerializer.Serialize(new { utc = DateTime.UtcNow, seconds, kind, data }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _writer.Dispose();
            _writer = null;
        }
    }
    public void Dispose() => _writer?.Dispose();
}
