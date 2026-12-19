using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

// 单独运行此检查需要创作工具的 Python 环境。样例和导入目标都位于临时测试目录。
internal static class ReminderPackCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    static object Field(object owner, string name)
    {
        return owner.GetType().GetField(name, Flags).GetValue(owner);
    }

    static void Pack(string directory, bool expectSuccess)
    {
        var tool = Path.GetFullPath(@"Art\Pilot\pack_character.py");
        var info = new ProcessStartInfo("python.exe", "-B -X utf8 \"" + tool + "\" pet.json sample.petpack") {
            WorkingDirectory = directory, CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true,
            StandardErrorEncoding = System.Text.Encoding.UTF8 };
        using (var child = Process.Start(info))
        {
            string error = child.StandardError.ReadToEnd();
            child.WaitForExit();
            if (expectSuccess ? child.ExitCode != 0 : child.ExitCode == 0 || !error.Contains("reminderVoice"))
                throw new Exception("角色打包器返回异常。" + error);
        }
    }

    [STAThread] static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var root = AppDomain.CurrentDomain.BaseDirectory;
        var manifest = Path.Combine(root, "pet.json");
        string spec = "{\"version\":1,\"id\":\"reminder-test\",\"name\":\"样本\",\"poses\":[{\"id\":\"stand\"," +
            "\"style\":\"立绘\",\"label\":\"站姿\",\"image\":\"Art.png\",\"screen\":[0.4,0.4,0.2,0.1],\"head\":[0.5,0.2]}]}";
        File.WriteAllText(manifest, spec);
        File.WriteAllText(Path.Combine(root, "Persona.md"), "测试人设");
        using (var bitmap = new System.Drawing.Bitmap(1024,1536))
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
        {
            graphics.FillRectangle(System.Drawing.Brushes.SteelBlue, 280,160,464,1200);
            bitmap.Save(Path.Combine(root,"Art.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        var pet = new PetWindow(Path.Combine(root,"prefs.txt"));
        try
        {
            pet.Show();
            var library = (PetCharacterLibrary)Field(pet,"characters");
            var zip = Path.Combine(root,"sample.petpack");
            Pack(root,true);
            if (library.Import(zip).Reminders.voice != null) throw new Exception("未配置时误带台词");
            File.WriteAllText(Path.Combine(root,"Reminders.json"),
                "{\"voice\":{\"variants\":{\"advance\":[\"测试问候·{title}\",\"第二句·{title}\"]}}," +
                "\"motifs\":[{\"id\":\"test-light\",\"label\":\"样本光\",\"motion\":\"glow\",\"color\":\"#78D6EC\"}]," +
                "\"effects\":{\"advance\":\"test-light\"}}");
            Pack(root,true);
            var role = library.Import(zip);
            typeof(PetWindow).GetMethod("SetAppearance",Flags).Invoke(pet,new object[]{ role.Appearances[0] });
            typeof(PetWindow).GetMethod("OpenReminderPreview",Flags).Invoke(pet,null);
            var preview = Field(pet,"reminderPreview");
            if (((TextBlock)Field(preview,"messageText")).Text != "测试问候·整理实验记录" ||
                ((PetAlertEffect)Field(pet,"displayedEffect")).id != "test-light" || role.chatPersona != "测试人设")
                throw new Exception("打包后人设、台词或专用特效丢失");
            File.WriteAllText(manifest, spec.Insert(1,"\"reminderVoice\":{\"advance\":\"冲突·{title}\"},"));
            Pack(root,false);
            Console.WriteLine("PASS 真实打包器、缺省角色、同 ID 更新、专属台词与特效预览、双份配置冲突");
        }
        finally { pet.Close(); app.Shutdown(); }
    }
}
