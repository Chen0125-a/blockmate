using System;
using Microsoft.Win32;

internal static class StartupPreference
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static bool Matches(string command, string executable)
    {
        return !String.IsNullOrEmpty(executable) && String.Equals(command, "\"" + executable + "\"", StringComparison.OrdinalIgnoreCase);
    }

    public static bool Registered(string executable)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            return key != null && Matches(key.GetValue(ProductIds.RunName) as string, executable);
    }

    public static bool DisabledByWindows()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"))
        {
            var state = key == null ? null : key.GetValue(ProductIds.RunName) as byte[];
            return state != null && (state.Length == 0 || (state[0] != 2 && state[0] != 6));
        }
    }

    public static void Write(bool enable, string executable, string previous)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            string command = key.GetValue(ProductIds.RunName) as string;
            bool owned = Matches(command, executable) || Matches(command, previous);
            if (enable)
            {
                if (command != null && !owned)
                    throw new InvalidOperationException("另一个位置已登记开机启动。请先在该版本的设置中关闭开机启动。");
                key.SetValue(ProductIds.RunName, "\"" + executable + "\"", RegistryValueKind.String);
            }
            else if (owned) key.DeleteValue(ProductIds.RunName, false);
        }
    }
}
