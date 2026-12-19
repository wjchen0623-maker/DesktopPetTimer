using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Threading;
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

    private static void FollowWithRole(PetWindow pet, PetAppearance look, ReminderStore.HistoryEntry row,
        bool remember, bool expectMemory)
    {
        typeof(PetWindow).GetMethod("SetAppearance",Flags).Invoke(pet,new object[]{ look });
        Exception failure = null;
        bool entered = false;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
            Window modal = Application.Current.Windows.Cast<Window>().FirstOrDefault(win => win.IsVisible && win.Title == "日程跟进");
            try
            {
                var dialog = modal as ReminderFollowUpWindow;
                var session = ((ChatController)Field(pet,"chat")).ReminderSession;
                if (dialog == null || dialog.Icon != CharacterTheme.Current.Style.Portrait ||
                    session.Character.Id != look.Character.id || !((TextBox)Field(dialog,"editor")).Text.Contains(row.Event.Title))
                    throw new Exception("跟进窗口未使用当前角色或日程");
                if (session.Memory.Notes.Any() != expectMemory) throw new Exception("角色记忆串用或丢失");
                if (remember)
                {
                    ((ComboBox)Field(dialog,"destination")).SelectedIndex = 1;
                    ((TextBox)Field(dialog,"editor")).Text = "样本角色独立的日程复盘";
                    ((Button)Field(dialog,"apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (session.Memory.Notes.Single().IsEnabled(session.CurrentConversation.Id))
                        throw new Exception("默认不应授予模型记忆权限");
                }
                if (expectMemory && session.Memory.Notes.Single().Text != "样本角色独立的日程复盘")
                    throw new Exception("更新后角色独立记忆不一致");
                entered = true;
            }
            catch (Exception error) { failure = error; }
            finally { if (modal != null) modal.Close(); }
        }));
        pet.OpenReminderFollowUp(pet,null,row);
        if (failure != null) throw failure;
        if (!entered) throw new Exception("未进入日程跟进");
        Console.WriteLine("PASS 跟进窗口与角色记忆 " + look.Character.id);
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
            var plain = library.Import(zip);
            if (plain.Reminders.voice != null) throw new Exception("未配置时误带台词");
            var start = DateTime.Today.AddDays(4).AddHours(9);
            var evt = new ReminderEvent { Title = "角色间共享的周期日程", LocalStart = start, LocalEnd = start.AddHours(1),
                LocalRemindAt = start, AllowModelGreeting = true, Recurrence = ReminderRecurrence.Start(start,2,1,3) };
            string reason;
            if (!pet.SaveReminder(evt,out reason)) throw new Exception(reason);
            typeof(PetWindow).GetMethod("SetAppearance",Flags).Invoke(pet,new object[]{ plain.Appearances[0] });
            typeof(PetWindow).GetMethod("OpenReminders",Flags).Invoke(pet,null);
            var dialog = (ReminderDialog)Field(pet,"reminderDialog");
            typeof(ReminderDialog).GetMethod("LoadEditor",Flags).Invoke(dialog,new object[]{ evt });
            ((ComboBox)Field(dialog,"cycleScope")).SelectedIndex = 1;
            if (((ComboBox)Field(dialog,"cycleUnit")).SelectedIndex != 2 ||
                !((TextBlock)Field(dialog,"cyclePreview")).Text.Contains(start.AddDays(7).ToString("yyyy/MM/dd")))
                throw new Exception("缺省角色未读取原角色的每周日程");
            var grant = (CheckBox)Field(dialog,"modelGreeting");
            if (grant.IsChecked != true || !grant.Content.ToString().Contains("本次及以后"))
                throw new Exception("新角色周期授权范围有误");
            typeof(ReminderDialog).GetMethod("RefreshListAt",Flags).Invoke(dialog,
                new object[]{ new DateTimeOffset(evt.LocalEnd) });
            if (grant.IsChecked != false || Field(dialog,"editingId") != null || !evt.AllowModelGreeting)
                throw new Exception("新角色转为新建后授权未隔离");
            Console.WriteLine("PASS 新导入角色复用周期授权提示及新建重置");
            dialog.Close();
            var store = (ReminderStore)Field(pet,"reminderStore");
            var active = (System.Collections.Generic.List<ReminderEvent>)Field(pet,"reminderEvents");
            var day = DateTime.Today.AddDays(-2).AddHours(13);
            active.Add(new ReminderEvent { Title = "复盘会议", LocalStart = day, LocalEnd = day.AddHours(1), LocalRemindAt = day });
            if (!store.ArchiveEnded(active,null,DateTimeOffset.Now,TimeZoneInfo.Local)) throw new Exception(store.SaveError);
            var row = store.ReadHistory().Single();
            FollowWithRole(pet,plain.Appearances[0],row,true,false);
            foreach (var look in PetAppearance.All.GroupBy(a => a.Character.id).Select(g => g.First()))
                if (look.Character.id != plain.id) FollowWithRole(pet,look,row,false,false);
            File.WriteAllText(Path.Combine(root,"Reminders.json"),
                "{\"voice\":{\"variants\":{\"advance\":[\"测试问候·{title}\",\"第二句·{title}\"]}}," +
                "\"motifs\":[{\"id\":\"test-light\",\"label\":\"样本光\",\"motion\":\"glow\",\"color\":\"#78D6EC\"}]," +
                "\"effects\":{\"advance\":\"test-light\"}}");
            Pack(root,true);
            var role = library.Import(zip);
            FollowWithRole(pet,role.Appearances[0],row,false,true);
            var events = (System.Collections.Generic.List<ReminderEvent>)Field(pet,"reminderEvents");
            if (pet.SkipReminder(evt.Id) != null || events.Count != 1 || events[0].LocalStart != start.AddDays(7) ||
                events[0].Recurrence.Key != evt.Recurrence.Key || events[0].Recurrence.Number != 2)
                throw new Exception("更新角色后未按原周期续排");
            Console.WriteLine("PASS 内置角色创建、无提醒配置的新角色读取、更新角色后继续排程");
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
