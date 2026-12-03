using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

// The current Windows user's registration is the source of truth for all characters.
internal sealed class LoginStartup
{
    internal const string EntryName = "DesktopPetTimer";
    private readonly string keyPath, command;

    internal LoginStartup() : this(@"Software\Microsoft\Windows\CurrentVersion\Run", typeof(LoginStartup).Assembly.Location) { }

    internal LoginStartup(string keyPath, string executable)
    {
        this.keyPath = keyPath;
        command = "\"" + executable + "\"";
    }

    // null reads without creating a key. An explicit change only touches this app's value.
    internal bool? Registration(bool? requested, out string error)
    {
        error = null;
        try
        {
            using (var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,
                Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
            using (var key = requested == true ? user.CreateSubKey(keyPath) : user.OpenSubKey(keyPath, requested == false))
            {
                if (key == null) return false;
                string current = key.GetValue(EntryName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                bool ours = string.Equals(current, command, StringComparison.OrdinalIgnoreCase);
                if (!requested.HasValue || requested == ours) return ours;
                if (requested.Value)
                {
                    if (command.Length > 260) { error = "程序路径过长，请移至较短的路径后再开启。"; return null; }
                    key.SetValue(EntryName, command, RegistryValueKind.String);
                }
                else key.DeleteValue(EntryName, false);
                return requested;
            }
        }
        catch (UnauthorizedAccessException) { error = "Windows 未允许访问当前账户的启动设置。"; }
        catch (SecurityException) { error = "Windows 未允许访问当前账户的启动设置。"; }
        catch (IOException) { error = "无法访问 Windows 启动设置，请稍后重试。"; }
        return null;
    }
}
