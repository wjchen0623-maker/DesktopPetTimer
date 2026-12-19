using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Win32;

internal static class LoginStartupCheck
{
    const string FixtureName = "登录测试 桌宠.exe";
    [STAThread] static int Main()
    {
        string exe = Assembly.GetExecutingAssembly().Location;
        if (Path.GetFileName(exe) == FixtureName) return 42;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string path = @"Software\DesktopPetTimer-StartupCheck-" + Guid.NewGuid().ToString("N");
        string target = Path.Combine(Path.GetDirectoryName(exe), FixtureName);
        File.Copy(exe, target);
        using (var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,
            Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
        try
        {
            var setting = new LoginStartup(path, target);
            var dialog = Open(setting);
            var option = Option(dialog);
            Require(option.IsChecked == false && user.OpenSubKey(path) == null, "Default off without registration");
            Click(option);
            using (var key = user.OpenSubKey(path, true))
            {
                string command = (string)key.GetValue(LoginStartup.EntryName);
                Require(option.IsChecked == true && command == "\"" + target + "\"", "Actual click registers a quoted executable path");
                using (var run = Process.Start(new ProcessStartInfo(command) { UseShellExecute = false, CreateNoWindow = true }))
                    Require(run.WaitForExit(5000) && run.ExitCode == 42, "Registered command launches the intended executable");
                key.SetValue("Unrelated", "keep");
            }
            dialog.Close();
            dialog = Open(new LoginStartup(path, target));
            option = Option(dialog);
            Require(option.IsChecked == true, "Setting survives a new window and service instance");
            Click(option);
            using (var key = user.OpenSubKey(path, true))
            {
                Require(option.IsChecked == false && key.GetValue(LoginStartup.EntryName) == null &&
                    (string)key.GetValue("Unrelated") == "keep", "Disable removes only the pet entry");
                key.SetValue(LoginStartup.EntryName, "\"D:\\other\\DesktopPetTimer.exe\"");
                string error;
                Require(setting.Registration(false, out error) == false && key.GetValue(LoginStartup.EntryName) != null,
                    "A different installation's registration survives");
            }
            dialog.Close();
            var longPath = new LoginStartup(path, @"D:\" + new string('a', 245) + @"\DesktopPetTimer.exe");
            dialog = Open(longPath);
            option = Option(dialog);
            Click(option);
            Require(option.IsChecked == false && option.IsEnabled &&
                ((StackPanel)option.Parent).Children.OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains("路径过长")),
                "Failed registration restores the checkbox and explains how to retry");
            dialog.Close();
            Console.WriteLine("PASS default off, UI enable/disable, quoted Windows launch, reopen, ownership and failed-save feedback");
            return 0;
        }
        finally { user.DeleteSubKeyTree(path, false); File.Delete(target); app.Shutdown(); }
    }

    static TimerDialog Open(LoginStartup setting)
    {
        var dialog = new TimerDialog(TimeSpan.Zero, false, true, false, delegate { }, delegate { },
            expandedByDefault: true, loginStartup: setting);
        dialog.ShowModeless();
        dialog.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.ApplicationIdle);
        return dialog;
    }

    static CheckBox Option(TimerDialog dialog)
    {
        return Options(dialog).Single(c => c.IsVisible && AutomationProperties.GetName(c) == "开机自启动");
    }

    static IEnumerable<CheckBox> Options(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is CheckBox) yield return (CheckBox)child;
            else foreach (var item in Options(child)) yield return item;
        }
    }

    static void Click(CheckBox option)
    {
        typeof(ToggleButton).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(option, null);
    }
    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
}
