using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Blockmate")]
[assembly: System.Reflection.AssemblyProduct("Blockmate")]

internal static class Blockmate
{
    private static readonly string Self = Application.ExecutablePath;
    private static readonly string InstallDir = Path.GetDirectoryName(Self);
    private static readonly string Data = Path.GetFullPath(Environment.GetEnvironmentVariable("DESKPET_DATA_ROOT") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopStevePet"));
    private static readonly string Record = Path.Combine(Data, "blockmate-host.v1");
    private static string Quoted(string path) { return "\"" + path + "\""; }
    private static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    private static string Child(string name) { return Path.Combine(InstallDir, name); }

    [STAThread]
    private static int Main(string[] args)
    {
        string command = args.Length == 0 ? "" : args[0];
        try
        {
            if (args.Length > 1) return 2;
            if (command == "--studio" || command == "--settings")
            {
                using (Process.Start(new ProcessStartInfo(Child("SkinStudio.exe"), command) { WorkingDirectory = InstallDir, UseShellExecute = false })) { }
                return 0;
            }
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Data.ToUpperInvariant()))).Replace("-", "");
            using (var gate = new Mutex(false, @"Local\Blockmate.Start." + hash))
            {
                try { if (!gate.WaitOne(15000)) return 3; } catch (AbandonedMutexException) { }
                try
                {
                    if (command == "--status-autostart") return !StartupPreference.Registered(Self) ? 1 : (StartupPreference.DisabledByWindows() ? 6 : 0);
                    if (command == "--toggle-autostart")
                    {
                        if (StartupPreference.DisabledByWindows())
                        {
                            if (!StartupPreference.Registered(Self)) StartupPreference.Write(true, Self, null);
                            Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
                        }
                        else StartupPreference.Write(!StartupPreference.Registered(Self), Self, null);
                        return 0;
                    }
                    if (command == "--prepare-uninstall" || command == "--prepare-upgrade")
                    {
                        if (File.Exists(Child("SkinStudio.exe")))
                        {
                            var stop = new ProcessStartInfo(Child("SkinStudio.exe"), "--close") { UseShellExecute = false, WorkingDirectory = InstallDir };
                            using (var studio = Process.Start(stop)) if (!studio.WaitForExit(5000) || studio.ExitCode != 0) return 5;
                        }
                        if (!StopOwnedHost()) return 4;
                        if (command == "--prepare-uninstall") StartupPreference.Write(false, Self, null);
                        return 0;
                    }
                    if (command != "") return 2;
                    return StartHost();
                }
                finally { gate.ReleaseMutex(); }
            }
        }
        catch (Exception e)
        {
            if (command == "" || command == "--studio" || command == "--settings" || command == "--toggle-autostart")
                MessageBox.Show("Blockmate无法完成这次操作。\n\n" + e.Message, "Blockmate", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    // A short-lived launcher serializes startup. Only the pet's engine stays resident.
    private static Process FindRecordedHost()
    {
        if (!File.Exists(Record)) return null;
        if (new FileInfo(Record).Length > 65536) return null;
        var entry = File.ReadAllLines(Record);
        int pid; long ticks;
        if (entry.Length != 3 || !Int32.TryParse(entry[0], out pid) || !Int64.TryParse(entry[1], out ticks)) return null;
        Process p;
        try { p = Process.GetProcessById(pid); } catch (ArgumentException) { return null; }
        try
        {
            if (!p.HasExited && p.StartTime.ToUniversalTime().Ticks == ticks && Same(p.MainModule.FileName, entry[2]) &&
                Same(Path.GetFileName(entry[2]), "DesktopProbe.exe") && File.Exists(Path.Combine(Path.GetDirectoryName(entry[2]), "Blockmate.exe"))) return p;
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        p.Dispose(); return null;
    }

    private static int StartHost()
    {
        Directory.CreateDirectory(Data);
        using (var active = FindRecordedHost()) if (active != null) return 0;
        var png = Child(@"assets\default.png");
        if (!File.Exists(png)) throw new FileNotFoundException("请从完整安装目录启动，缺少默认皮肤。", png);
        foreach (string name in new[] { "DesktopProbe.pck", "override.cfg", @"data_DesktopProbe_windows_x86_64\DesktopProbe.dll", @"data_DesktopProbe_windows_x86_64\coreclr.dll", @"data_DesktopProbe_windows_x86_64\hostfxr.dll" })
            if (!File.Exists(Child(name))) throw new FileNotFoundException("安装文件不完整，请重新安装或完整解压。", name);
        var info = new ProcessStartInfo(Child("DesktopProbe.exe"), "-- --autonomous " + Quoted("--preview-skin=" + png));
        info.WorkingDirectory = InstallDir;
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.EnvironmentVariables["DESKTOP_PET_LAUNCHER"] = Self;
        info.EnvironmentVariables["STEVE_SKIN_CANDIDATE_STORE"] = Path.Combine(Data, "Skins");
        // The export is self-contained. Resolve its private CoreCLR even on a machine with a separate SDK.
        info.EnvironmentVariables["DOTNET_ROOT"] = Child("data_DesktopProbe_windows_x86_64");
        string temporary = Record + ".new";
        // Check persistence before starting a process that a later launch needs to identify.
        File.WriteAllText(temporary, "");
        using (var host = Process.Start(info))
        {
            try
            {
                if (host.WaitForExit(1600)) throw new InvalidOperationException("桌宠提前退出，退出码 " + host.ExitCode + "。请检查显卡驱动或重新安装。日志位于本机 DesktopStevePet\\Logs。");
                File.WriteAllLines(temporary, new[] { host.Id.ToString(CultureInfo.InvariantCulture), host.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture), info.FileName });
                if (File.Exists(Record)) File.Replace(temporary, Record, null); else File.Move(temporary, Record);
            }
            catch { RequestQuit(host); throw; }
        }
        return 0;
    }

    private static bool StopOwnedHost()
    {
        using (var host = FindRecordedHost())
        {
            if (host == null || !Same(host.MainModule.FileName, Child("DesktopProbe.exe"))) return true;
            if (!RequestQuit(host)) return false;
            File.Delete(Record);
            return true;
        }
    }

    private static bool RequestQuit(Process host)
    {
        if (host.HasExited) return true;
        try
        {
            using (var quit = EventWaitHandle.OpenExisting(@"Local\Blockmate.Quit." + host.Id)) quit.Set();
        }
        catch (WaitHandleCannotBeOpenedException) { }
        if (host.WaitForExit(1800)) return true;
        host.CloseMainWindow();
        return host.WaitForExit(4000);
    }
}
