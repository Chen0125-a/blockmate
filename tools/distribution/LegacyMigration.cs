using System;
using System.Runtime.InteropServices;

// 0.1.0 did not persist INSTALLFOLDER for unattended removal. Supply its actual saved
// shortcut location, and enlist both packages in one Windows Installer transaction.
internal static class LegacyMigration
{
    [DllImport("msi.dll", CharSet=CharSet.Unicode)] static extern int MsiBeginTransaction(string name, uint flags, out uint handle, out IntPtr ownerEvent);
    [DllImport("msi.dll")] static extern int MsiEndTransaction(int state);
    [DllImport("msi.dll")] static extern int MsiCloseHandle(uint handle);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("msi.dll")] static extern int MsiSetInternalUI(int level, IntPtr owner);
    [DllImport("msi.dll", CharSet=CharSet.Unicode)] static extern int MsiEnableLog(uint flags, string file, uint attributes);
    [DllImport("msi.dll", CharSet=CharSet.Unicode)] static extern int MsiConfigureProductEx(string code, int level, int state, string properties);
    [DllImport("msi.dll", CharSet=CharSet.Unicode)] static extern int MsiInstallProduct(string package, string properties);

    public static int Install(string previousCode, string previousFolder, string msi, string properties, string log)
    {
        uint transaction; IntPtr ownerEvent;
        MsiSetInternalUI(2, IntPtr.Zero);
        int result = MsiEnableLog(0x1fff, log, 1);
        if (result != 0) return result;
        result = MsiBeginTransaction("Blockmate " + ProductIds.ProductCode, 0, out transaction, out ownerEvent);
        if (result != 0) return result;
        bool success = false;
        try
        {
            result = MsiConfigureProductEx(previousCode, 0, 2, "REBOOT=ReallySuppress UPGRADINGPRODUCTCODE=" + ProductIds.ProductCode + " INSTALLFOLDER=\"" + previousFolder + "\"");
            if (result == 0 || result == 3010) result = MsiInstallProduct(msi, properties);
            success = result == 0 || result == 3010;
        }
        finally
        {
            int finished = MsiEndTransaction(success ? 1 : 0);
            if (success && finished != 0) result = finished;
            MsiCloseHandle(transaction); CloseHandle(ownerEvent);
        }
        return result;
    }
}
