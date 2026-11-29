using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

internal static class ProfileBackup
{
    internal static string DataRoot {
        get { return Path.GetFullPath(Environment.GetEnvironmentVariable("DESKPET_DATA_ROOT") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopStevePet")); }
    }

    internal static string Folder(string root) { return Path.Combine(root, "Backups"); }

    // The installer calls this before changing binaries. Portable copies call it before opening a library in a new version.
    internal static void Prepare(string root, Version version, bool installing)
    {
        string release = version.ToString(3);
        string marker = Path.Combine(root, "studio-profile-version.txt");
        if (!installing && IsCurrent(marker, release)) return;
        using (var gate = new Mutex(false, @"Local\BlockmateSkinStudioWrite")) {
            try {
                if (!gate.WaitOne(TimeSpan.FromSeconds(10))) throw new IOException("皮肤库正在保存，请稍后再试。");
            } catch (AbandonedMutexException) { }
            try {
                if (!installing && IsCurrent(marker, release)) return;
                Directory.CreateDirectory(root);
                var data = new DirectoryInfo(root).GetDirectories().Where(d =>
                    d.Name.Equals("StudioLibrary", StringComparison.OrdinalIgnoreCase) ||
                    d.Name.Equals("Skins", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (data.Length != 0) Snapshot(root, release, data);
                string temp = marker + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    File.WriteAllText(temp, release);
                    if (File.Exists(marker)) File.Replace(temp, marker, null);
                    else File.Move(temp, marker);
                } finally { if (File.Exists(temp)) File.Delete(temp); }
            } catch (IOException ex) {
                throw new IOException("无法完整备份皮肤资料。请检查磁盘空间和目录权限后重试。\n" + ex.Message, ex);
            } finally { gate.ReleaseMutex(); }
        }
    }

    static bool IsCurrent(string path, string release)
    {
        return File.Exists(path) && File.ReadAllText(path) == release;
    }

    static void Snapshot(string root, string release, DirectoryInfo[] sources)
    {
        string folder = Folder(root);
        Directory.CreateDirectory(folder);
        CheckDirectory(new DirectoryInfo(folder));
        string id = Guid.NewGuid().ToString("N");
        string staging = Path.Combine(folder, ".pending-" + id);
        Directory.CreateDirectory(staging);
        try {
            foreach (var source in sources) CopyDirectory(source, Path.Combine(staging, source.Name));
            string timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            Directory.Move(staging, Path.Combine(folder, timestamp + "-v" + release + "-" + id.Substring(0, 8)));
        } finally {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }

    static void CheckDirectory(FileSystemInfo item)
    {
        if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("此资料路径包含文件系统链接，请先备份其原始位置。\n" + item.FullName);
    }

    static void CopyDirectory(DirectoryInfo source, string destination)
    {
        CheckDirectory(source);
        Directory.CreateDirectory(destination);
        foreach (var item in source.EnumerateFileSystemInfos()) {
            string target = Path.Combine(destination, item.Name);
            var directory = item as DirectoryInfo;
            if (directory != null) { CopyDirectory(directory, target); continue; }
            CheckDirectory(item);
            using (var input = new FileStream(item.FullName, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    input.CopyTo(output);
                    output.Flush(true);
                }
                input.Position = 0;
                using (var saved = File.OpenRead(target))
                using (var sha = SHA256.Create()) {
                    if (!sha.ComputeHash(input).SequenceEqual(sha.ComputeHash(saved)))
                        throw new IOException("备份校验失败。\n" + item.Name);
                }
            }
        }
    }
}
