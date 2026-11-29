using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Blockmate安装程序")]
[assembly: AssemblyProduct("Blockmate Setup")]

internal sealed class InstallOptions
{
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiEnumRelatedProducts(string code, uint reserved, uint index, StringBuilder result);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiGetProductInfo(string product, string property, StringBuilder value, ref uint size);
    public string Previous, Directory, Log;
    private string legacyCustomProduct;
    public bool Registered, Repair, Start, Installed, DesktopLink;
    public static string Normalize(string path) { return Path.GetFullPath(path).TrimEnd('\\'); }
    static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    static string DefaultDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", ProductIds.Folder); } }

    public InstallOptions()
    {
        var product = new StringBuilder(40);
        uint found = MsiEnumRelatedProducts(ProductIds.UpgradeCode, 0, 0, product);
        if (found != 0 && found != 259) throw new Win32Exception((int)found);
        Registered = found == 0;
        if (Registered)
        {
            Repair = Same(product.ToString(), ProductIds.ProductCode);
            var location = new StringBuilder(32768);
            uint size = (uint)location.Capacity;
            if (MsiGetProductInfo(product.ToString(), "InstallLocation", location, ref size) == 0 && location.Length != 0)
                Previous = Normalize(location.ToString());
            // The 0.1 MSI recorded a non-advertised Start Menu shortcut, including for custom locations.
            if (Previous == null)
            {
                Previous = LegacyShortcutDirectory();
                if (Previous != null && !Same(Previous, DefaultDir) && Same(product.ToString(), ProductIds.LegacyCode))
                    legacyCustomProduct = product.ToString();
            }
            if (Previous == null && File.Exists(Path.Combine(DefaultDir, "Blockmate.exe"))) Previous = DefaultDir;
        }
        Directory = Previous ?? DefaultDir;
        Start = Previous != null && StartupPreference.Registered(Path.Combine(Previous, "Blockmate.exe"));
        DesktopLink = Registered && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ProductIds.Title + ".lnk"));
        Log = Path.Combine(Path.GetTempPath(), "Blockmate-setup-" + Guid.NewGuid().ToString("N") + ".log");
    }

    static string LegacyShortcutDirectory()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ProductIds.Title, ProductIds.Title + ".lnk");
        if (!File.Exists(path) && ProductIds.Folder=="Blockmate") path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "方块桌伴", "方块桌伴.lnk");
        if (!File.Exists(path)) return null;
        object shell = null, shortcut = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell", true);
            shell = Activator.CreateInstance(type);
            shortcut = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            string target = shortcut.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;
            return target != null && Same(Path.GetFileName(target), "Blockmate.exe") && File.Exists(target) ? Path.GetDirectoryName(target) : null;
        }
        catch (COMException) { return null; }
        finally { if (shortcut != null) Marshal.FinalReleaseComObject(shortcut); if (shell != null) Marshal.FinalReleaseComObject(shell); }
    }

    public void Validate()
    {
        if (String.IsNullOrWhiteSpace(Directory) || Directory.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            Directory.Length < 3 || Directory[1] != ':' || (Directory[2] != '\\' && Directory[2] != '/'))
            throw new ArgumentException("请选择本地磁盘上的完整文件夹路径。");
        Directory = Normalize(Directory);
        if (Directory.Length <= 3) throw new ArgumentException("请选择磁盘上的一个文件夹。");
        if (Repair && Previous != null && !Same(Directory, Previous)) throw new ArgumentException("修复当前版本时请使用已安装的位置。");
        string personal = Normalize(ProfileBackup.DataRoot);
        if (Same(Directory, personal) || Directory.StartsWith(personal + "\\", StringComparison.OrdinalIgnoreCase)
            || personal.StartsWith(Directory + "\\", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择个人皮肤数据目录以外的文件夹。");
        if (!Same(Directory, Previous) && System.IO.Directory.Exists(Directory))
            using (var items = System.IO.Directory.EnumerateFileSystemEntries(Directory).GetEnumerator())
                if (items.MoveNext()) throw new ArgumentException("此文件夹已有内容。请选择空文件夹，或在路径末尾加上 \\Blockmate。");
    }

    public int Install()
    {
        Validate();
        var temp = System.IO.Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Blockmate-" + Guid.NewGuid().ToString("N")));
        string msi = Path.Combine(temp.FullName, "Blockmate.msi");
        try
        {
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("Blockmate.msi"))
            using (var destination = new FileStream(msi, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                source.CopyTo(destination);
            using (var file = File.OpenRead(msi))
            using (var sha = SHA256.Create())
                if (!Same(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""), InstallerPayload.Sha256))
                    throw new InvalidDataException("安装包校验失败，请重新获取安装包。");
            string properties = "INSTALLFOLDER=\"" + Directory + "\" REBOOT=ReallySuppress";
            properties += " BLOCKMATEDESKTOP=" + (DesktopLink ? "1" : "0");
            if (Registered && Previous != null)
            {
                string updater = Path.Combine(Previous, "Blockmate.exe");
                if (File.Exists(updater))
                    using (var p = Process.Start(new ProcessStartInfo(updater,"--prepare-upgrade") { UseShellExecute = false }))
                        if (!p.WaitForExit(20000) || p.ExitCode != 0) return 1603;
            }
            ProfileBackup.Prepare(ProfileBackup.DataRoot, new Version(ProductIds.Version), true);
            if (Repair) properties += " REINSTALL=ALL REINSTALLMODE=vomus";
            int code;
            if (legacyCustomProduct != null && !Repair)
                code = LegacyMigration.Install(legacyCustomProduct, Previous, msi, properties, Log);
            else
            {
                string msiexec = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe");
                string arguments = "/i \"" + msi + "\" /qn /norestart /l*v \"" + Log + "\" " + properties;
                using (var p = Process.Start(new ProcessStartInfo(msiexec, arguments) { UseShellExecute = false }))
                { p.WaitForExit(); code = p.ExitCode; }
            }
            if (code != 0 && code != 3010) return code;
            Installed = true;
            var executable = Path.Combine(Directory, "Blockmate.exe");
            if (!File.Exists(executable)) throw new IOException("安装位置中缺少启动程序，请查看安装日志。");
            StartupPreference.Write(Start, executable, Previous == null ? null : Path.Combine(Previous, "Blockmate.exe"));
            return code;
        }
        finally
        {
            try { File.Delete(msi); temp.Delete(false); } catch (IOException) { }
        }
    }
}

internal static class Setup
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool quiet = Array.IndexOf(args, "--quiet") >= 0;
        try
        {
            bool acquired;
            using (var gate = new Mutex(true, @"Local\Blockmate.Setup." + ProductIds.UpgradeCode, out acquired))
            {
                if (!acquired) { if (!quiet) MessageBox.Show("安装程序已经打开。", ProductIds.Title); return 1618; }
                var options = new InstallOptions();
                for (int i = 0; i < args.Length; ++i)
                {
                    if (args[i] == "--quiet") continue;
                    if (i + 1 >= args.Length) return 87;
                    string flag = args[i], value = args[++i];
                    if (flag == "--dir") options.Directory = value;
                    else if (flag == "--log") options.Log = Path.GetFullPath(value);
                    else if (flag == "--autostart" && (value == "on" || value == "off")) options.Start = value == "on";
                    else if (flag == "--desktop-shortcut" && (value == "on" || value == "off")) options.DesktopLink = value == "on";
                    else return 87;
                }
                if (quiet) return options.Install();
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                using (var window = new SetupWindow(options)) { Application.Run(window); return window.Result; }
            }
        }
        catch (Exception err) { if (!quiet) MessageBox.Show(err.Message, ProductIds.Title, MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
    }
}
