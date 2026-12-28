using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

/// <summary>
/// 端到端可靠性检查：通过日程设置窗口创建事件，验证 JSON 权威存储、
/// 按天 txt 镜像、重启恢复、到点提醒、收到/稍后/完成、改期与删除。
/// </summary>
internal static class ReminderReliabilityCheck
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            if (args.Length == 0)
            {
                for (int phase = 8; phase <= 10; phase++) RunRestartProcess(phase);
                Console.WriteLine("PASS 午夜确认稍后、取消、免打扰结束跨进程只送达一次");
                Run();
                RunRestartProcess(1);
                RunRestartProcess(2);
                Console.WriteLine("PASS Windows 恢复与校时消息、独立进程冷启动、离线补发和已读去重");
                for (int phase = 3; phase <= 5; phase++) RunRestartProcess(phase);
                Console.WriteLine("PASS 三进程前跳、回拨、稍后补发、确认去重和被打断卡片恢复");
                RunRestartProcess(6);
                RunRestartProcess(7);
                Console.WriteLine("PASS 双进程改名、改时、删除与旧卡去重");
            }
            else CheckRestartPhase(int.Parse(args[0]));
            app.Shutdown();
            if (args.Length == 0) Console.WriteLine("All reminder reliability checks passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            app.Shutdown();
            return 1;
        }
    }

    private static void RunRestartProcess(int phase)
    {
        var info = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--isolated-desktop " + phase)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8 };
        using (var child = Process.Start(info))
        {
            var output = child.StandardOutput.ReadToEndAsync();
            Require(child.WaitForExit(30000), "独立桌面进程超时 " + phase);
            Console.Write(output.Result);
            Require(child.ExitCode == 0, "独立桌面进程阶段 " + phase);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    // 每一段都在新进程中运行，只共享本轮生成的存档。直接向调度器传入时刻，避免真实时钟参与启动轮询。
    private static void CheckClockRestart(int phase)
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "clock-restart");
        var store = new ReminderStore(root);
        var events = store.Load();
        var queue = new ReminderQueue();
        var zone = TimeZoneInfo.Utc;
        var nine = new DateTimeOffset(2031,1,2,9,0,0,TimeSpan.Zero);
        bool resumed;
        Console.WriteLine("Clock phase {0}, PID {1}, loaded {2}",phase,Process.GetCurrentProcess().Id,events.Count);
        if (phase == 3)
        {
            Require(!Directory.Exists(root),"必须使用独立的空测试目录");
            var snooze = ClockEvent("snooze",nine.AddMinutes(-5),nine.AddMinutes(10));
            var normal = ClockEvent("interrupted",nine,nine.AddHours(1));
            var urgent = ClockEvent("confirmed",nine.AddMinutes(1),nine.AddHours(1));
            urgent.Important = true;
            events.AddRange(new[] { snooze,normal,urgent });
            var early = nine.AddMinutes(-5);
            var card = queue.Select(events,null,early,zone,null,out resumed);
            Require(card.Event == snooze,"稍后测试初次展示");
            ReminderSchedule.MarkShown(snooze,card,early);
            ReminderSchedule.Snooze(snooze,early,10);
            card = queue.Select(events,null,nine,zone,null,out resumed);
            Require(card.Event == normal,"显示普通卡");
            ReminderSchedule.MarkShown(normal,card,nine);
            var priority = nine.AddMinutes(1);
            card = queue.Select(events,card,priority,zone,null,out resumed);
            Require(card.Event == urgent,"重要卡打断普通卡");
            ReminderSchedule.MarkShown(urgent,card,priority);
            ReminderSchedule.Acknowledge(urgent,priority);
            Require(store.TrySave(events),"首次进程保存三种状态");
            return;
        }

        Require(events.Count == 3 && events.Single(e => e.Title == "confirmed").Muted,"跨进程保留确认");
        var wake = nine.AddMinutes(15);
        if (phase == 4)
        {
            Require(store.ArchiveEnded(events,null,wake,zone,queue),"跳过稍后时刻和原定结束时间");
            var late = queue.Select(events,null,wake,zone,null,out resumed);
            Require(!resumed && late.Kind == ReminderOccurrenceKind.Snooze && late.Event.Title == "snooze" &&
                late.Due == nine.AddMinutes(5),"只补发未消费的稍后提醒");
            ReminderSchedule.MarkShown(late.Event,late,wake);
            Require(store.TrySave(events) && queue.Pending(events,wake,zone,null).Count == 2,
                "本进程保留临时补发卡及未回应的普通卡");
            Require(queue.Pending(events,nine.AddMinutes(6),zone,null).Single().Event.Title == "interrupted",
                "同一进程回拨不重开临时补发卡");
            return;
        }

        var back = nine.AddMinutes(-3);
        Require(store.ArchiveEnded(events,null,back,zone,queue) &&
            queue.Select(events,null,back,zone,null,out resumed) == null &&
            !queue.Pending(events,back,zone,null).Any(),"回拨后不提前恢复任何卡");
        var between = nine.AddMinutes(6);
        var pending = queue.Pending(events,between,zone,null);
        Console.WriteLine("09:06 pending after rollback: " + string.Join(",",pending.Select(item => item.Event.Title)));
        Require(queue.Select(events,null,between,zone,null,out resumed) == null &&
            pending.Count == 1 && pending[0].Event.Title == "interrupted","只静默恢复被打断的普通卡，过期补发卡不跨进程");
        Require(store.ArchiveEnded(events,null,wake,zone,queue) && store.ReadHistory().Count == 1 &&
            events.Count == 2 && queue.Select(events,null,wake,zone,null,out resumed) == null,
            "再越过结束时刻不重复补发或归档");
    }

    private static ReminderEvent ClockEvent(string title,DateTimeOffset start,DateTimeOffset end)
    {
        return new ReminderEvent { Title = title, Level = ReminderLevel.AtTime, LocalStart = start.DateTime,
            LocalEnd = end.DateTime, LocalRemindAt = start.DateTime };
    }

    // 使用真实编辑保存入口。只改标题时，编辑器会创建同编号的新对象。
    private static void CheckEditRestart(int phase)
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"edit-restart");
        if (phase == 6) Require(!Directory.Exists(root),"使用独立改期存档");
        Directory.CreateDirectory(root);
        var pet = OpenPet(Path.Combine(root,"prefs.txt"));
        try
        {
            ((DispatcherTimer)Get(pet,"reminderTimer")).Stop();
            var events = (List<ReminderEvent>)Get(pet,"reminderEvents");
            var queue = (ReminderQueue)Get(pet,"reminderQueue");
            var zone = TimeZoneInfo.Local;
            var start = phase == 6 ? DateTime.Today.AddDays(7).AddHours(10) :
                events.Single(e => e.Id == "late").LocalStart;
            var at = ReminderSchedule.ToUtc(start,zone);
            Func<string,int,ReminderEvent> make = (id,minutes) => new ReminderEvent {
                Id = id, Title = id, LocalStart = start, LocalRemindAt = start,
                LocalEnd = start.AddMinutes(minutes), Level = ReminderLevel.AtTime };
            Console.WriteLine("Edit restart phase {0}, PID {1}",phase,Process.GetCurrentProcess().Id);
            if (phase == 6)
            {
                Save(pet,make("late",10));
                Call(pet,"CheckRemindersAt",at.AddMinutes(15));
                Require(((ReminderOccurrence)Get(pet,"reminderOccurrence")).Event.TerminalCard,"结束后补发临时卡");
                Call(pet,"CheckRemindersAt",at.AddMinutes(6));
                Require(!queue.Pending(events,at.AddMinutes(6),zone,null).Any(),"回拨后临时卡已撤下");
                var renamed = make("late",10);
                renamed.Title = "改名后的补发日程";
                Save(pet,renamed);
                foreach (string id in new[] { "moved", "kept", "deleted" })
                {
                    var item = make(id,60);
                    Save(pet,item);
                    var card = ReminderSchedule.Evaluate(new[] { item },at,zone).Single();
                    ReminderSchedule.MarkShown(item,card,at);
                    if (id != "deleted") ReminderSchedule.Acknowledge(item,at);
                    Require((bool)typeof(PetWindow).GetMethod("PersistReminders",Flags).Invoke(pet,null),"先保存旧提醒状态");
                    if (id == "deleted") Require(pet.DeleteReminder(id),"删除待处理项");
                }
                var kept = make("kept",60);
                kept.Title = "只改标题";
                Save(pet,kept);
                var moved = make("moved",60);
                moved.LocalRemindAt = start.AddMinutes(30);
                Save(pet,moved);
                return;
            }
            Require(events.Count == 3 && !events.Any(e => e.Id == "deleted") &&
                events.Single(e => e.Id == "kept").Muted,"重启后删除生效，只改标题保留确认");
            var before = at.AddMinutes(6);
            Call(pet,"CheckRemindersAt",before);
            var pending = queue.Pending(events,before,zone,null);
            Console.WriteLine("Pending after rename and restart: " + pending.Count + " " +
                string.Join(",",pending.Select(c => c.Event.Id)));
            Require(pending.Count == 0 && Get(pet,"reminderOccurrence") == null,"改名重启不恢复旧卡，改期前不提前触发");
            Call(pet,"CheckRemindersAt",at.AddMinutes(35));
            var shown = (ReminderOccurrence)Get(pet,"reminderOccurrence");
            Require(shown != null && shown.Event.Id == "moved" && shown.Due == at.AddMinutes(30) &&
                !ReminderSchedule.Evaluate(events,at.AddMinutes(35),zone).Any(),"同编号改时后只补发一次新提醒点");
        }
        finally { pet.Close(); }
    }

    private static void CheckQuietSnooze(int phase)
    {
        var root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quiet-snooze");
        Directory.CreateDirectory(root);
        var midnight = new DateTime(2041,1,3);
        var at = ReminderSchedule.ToUtc(midnight,TimeZoneInfo.Local);
        var allowed = at.AddMinutes(20);
        var pet = OpenPet(Path.Combine(root,"prefs.txt"));
        try
        {
            ((DispatcherTimer)Get(pet,"reminderTimer")).Stop();
            var store = (ReminderStore)Get(pet,"reminderStore");
            var events = (List<ReminderEvent>)Get(pet,"reminderEvents");
            Console.WriteLine("Quiet phase {0}, PID {1}",phase,Process.GetCurrentProcess().Id);
            if (phase == 8)
            {
                var evt = new ReminderEvent { Title = "跨午夜", LocalStart = midnight.AddMinutes(5),
                    LocalEnd = midnight.AddHours(1), LocalRemindAt = midnight.AddMinutes(-1), Level = ReminderLevel.AtTime };
                events.Add(evt);
                Require(store.SaveQuietHours(new ReminderQuietHours { Enabled=true,StartMinute=3,EndMinute=20 },events),"保存免打扰");
                var now = at.AddSeconds(-15);
                Call(pet,"CheckRemindersAt",now);
                foreach (bool accept in new[] { false,true })
                {
                    pet.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {
                        var prompt = Application.Current.Windows.OfType<Window>().Single(w => w.Title == "稍后提醒与免打扰冲突");
                        now = at.AddSeconds(accept ? 5 : -5);
                        Call(pet,"CheckRemindersAt",now);
                        ClickButton(prompt,accept ? "改到免打扰结束" : "取消");
                    }));
                    Call(pet,"SnoozeReminderWithClock",new Func<DateTimeOffset>(() => now));
                    var saved = new ReminderStore(root).Load().Single();
                    if (!accept)
                        Require(saved.PendingCard.HasValue && saved.SnoozeUntilUtcTicks == 0 &&
                            Get(pet,"reminderBubble") != null,"取消保留原卡");
                    else
                        Require(!saved.PendingCard.HasValue && saved.SnoozeUntilUtcTicks == allowed.UtcTicks &&
                            Get(pet,"reminderBubble") == null,"跨午夜刷新后确认应持久化到 00:20");
                }
                return;
            }
            Call(pet,"CheckRemindersAt",at.AddMinutes(1));
            Require(Get(pet,"reminderOccurrence") == null,"免打扰开始前不提前弹出");
            Call(pet,"CheckRemindersAt",allowed.AddSeconds(-1));
            Require(Get(pet,"reminderOccurrence") == null,"免打扰中不弹出");
            Call(pet,"CheckRemindersAt",allowed);
            var shown = (ReminderOccurrence)Get(pet,"reminderOccurrence");
            if (phase == 9)
                Require(shown != null && shown.Kind == ReminderOccurrenceKind.Snooze && shown.Due == allowed,"重启后准点稍后");
            else
                Require(shown == null && events.Single().SnoozeUntilUtcTicks == 0,"再次重启不重复弹出");
        }
        finally { pet.Close(); }
    }

    private static void CheckRestartPhase(int phase)
    {
        if (phase >= 8) { CheckQuietSnooze(phase); return; }
        if (phase == 6 || phase == 7) { CheckEditRestart(phase); return; }
        if (phase >= 3) { CheckClockRestart(phase); return; }
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "restart-profile");
        Directory.CreateDirectory(root);
        var pet = OpenPet(Path.Combine(root, "prefs.txt"));
        try
        {
            ((DispatcherTimer)Get(pet, "reminderTimer")).Stop();
            if (phase == 1)
            {
                var hwnd = new WindowInteropHelper(pet).Handle;
                foreach (var signal in new[] { 0x0218, 0x001e })
                {
                    var evt = AddDueEvent(pet, "时钟信号 " + signal);
                    Require(Get(pet, "reminderBubble") == null, "发信号前没有气泡");
                    SendMessage(hwnd, signal, new IntPtr(signal == 0x0218 ? 18 : 0), IntPtr.Zero);
                    Pump(150);
                    var shown = (ReminderOccurrence)Get(pet, "reminderOccurrence");
                    Require(shown != null && shown.Event == evt, "暂停轮询后由原生消息触发提醒");
                    Call(pet, "AcknowledgeReminder");
                    Pump(120);
                }
                AddDueEvent(pet, "离线待提醒");
                Require((bool)typeof(PetWindow).GetMethod("PersistReminders", Flags).Invoke(pet, null), "进程退出前提交");
            }
            else
            {
                var shown = (ReminderOccurrence)Get(pet, "reminderOccurrence");
                Require(shown != null && shown.Event.Title == "离线待提醒", "全新进程启动时补发");
                var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
                Require(events.Count(e => e.Muted) == 2, "全新进程保留两次回应");
                Call(pet, "AcknowledgeReminder");
                Pump(120);
                Require(Get(pet, "reminderBubble") == null, "已收到的事件均未重复");
            }
        }
        finally { pet.Close(); }
    }

    private static void Run()
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(root);
        string prefs = Path.Combine(root, "prefs.txt");
        File.WriteAllLines(prefs, new[] { "False", "False", "portrait-original", "0", "100", "False", "0", "False" });
        DateTime today = DateTime.Today.AddDays(1); // 用明天，避免受当前时刻影响

        // 1) 通过设置窗口创建三条事件，其中两条同一天但先存下午、后存上午。
        PetWindow pet = OpenPet(prefs);
        try
        {
            ReminderDialog dialog = OpenDialog(pet);
            Fill(dialog, "下午整理", today, "15:00", "16:00", 1, 120, 30);
            Fill(dialog, "上午会议", today, "9:00", "10:00", 0, 120, 30);
            Fill(dialog, "后天事项", today.AddDays(2), "14:00", "15:00", 2, 60, 20);
            dialog.Close();
            Pump(60);

            var store = new ReminderStore(root);
            List<ReminderEvent> saved = store.Load();
            Require(saved.Count == 3, "设置窗口保存的三条事件写入 JSON，实际 " + saved.Count);
            string todayFile = Path.Combine(store.DaysDirectory, today.ToString("yyyy-MM-dd") + ".txt");
            Require(File.Exists(todayFile), "按天 txt 已生成");
            string text = File.ReadAllText(todayFile);
            Require(text.IndexOf("上午会议", StringComparison.Ordinal) < text.IndexOf("下午整理", StringComparison.Ordinal),
                "txt 按时间排序而不是按写入顺序");
            Require(text.Contains("第一档") && text.Contains("第二档"), "txt 包含档位说明");
            Require(text.Contains("状态：待提醒"), "txt 包含状态");
            Console.WriteLine("PASS 设置窗口创建 → JSON 与按天 txt 正确");

            // 2) 重启后事件与镜像恢复；删掉的镜像会自动重建。
            File.Delete(todayFile);
            pet.Close();
            Pump(80);
            pet = OpenPet(prefs);
            CheckRunner.Until(() => File.Exists(todayFile), "当日镜像未重建");
            Require(File.Exists(todayFile), "重启后按天镜像自动重建");
            var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
            Require(events.Count == 3, "重启后三条事件恢复");
            Console.WriteLine("PASS 重启恢复事件与按天镜像");

            // 3) 到点提醒 → 收到 → 重启不重复。
            ReminderEvent due = AddDueEvent(pet, "到点事件");
            Call(pet, "CheckReminders");
            CheckRunner.Until(() => Get(pet, "reminderBubble") != null, "日程提醒未显示");
            Require(Get(pet, "reminderBubble") != null, "到点后显示提醒");
            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderBubble") == null, "日程提醒未收起");
            Require(Get(pet, "reminderBubble") == null && due.Muted, "收到后收起并记录进度");
            string storePath = pet.ReminderStorePath;
            Require(File.ReadAllText(storePath).Contains(due.Id), "提醒进度写入 JSON");

            pet.Close();
            Pump(80);
            pet = OpenPet(prefs);
            Pump(300);
            Require(Get(pet, "reminderBubble") == null, "重启后已确认的提醒不再出现");
            Console.WriteLine("PASS 到点提醒、收到与重启不重复");

            // 4) 改期：旧时间点失效，改回当前仍会提醒。
            DateTime now = DateTime.Now;
            var moved = new ReminderEvent
            {
                Title = "改期事件", LocalStart = now.AddMinutes(-2), LocalEnd = now.AddMinutes(40),
                Level = ReminderLevel.Repeat, LeadMinutes = 0, RepeatMinutes = 30
            };
            Save(pet, moved);
            ReminderEvent later = moved.Clone();
            later.LocalStart = now.AddHours(3);
            later.LocalEnd = now.AddHours(4);
            Save(pet, later);
            Call(pet, "CheckReminders");
            Pump(150);
            Require(Get(pet, "reminderBubble") == null, "改到较晚时间后旧提醒点不再触发");

            ReminderEvent back = later.Clone();
            back.LocalStart = now.AddMinutes(-1);
            back.LocalEnd = now.AddMinutes(30);
            Save(pet, back);
            Call(pet, "CheckReminders");
            CheckRunner.Until(() => Get(pet, "reminderBubble") != null, "日程提醒未显示");
            Require(Get(pet, "reminderBubble") != null, "改回当前时间后重新提醒");
            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderBubble") == null, "日程提醒未收起");
            Console.WriteLine("PASS 改期后旧时间点失效");

            // 5) 删除事件时同时清理当天的 txt。
            DateTime farDay = today.AddDays(5);
            var doomed = new ReminderEvent
            {
                Title = "待删除", LocalStart = farDay.AddHours(10), LocalEnd = farDay.AddHours(11),
                Level = ReminderLevel.AtTime, LocalRemindAt = farDay.AddHours(10)
            };
            Save(pet, doomed);
            string farFile = Path.Combine(store.DaysDirectory, farDay.ToString("yyyy-MM-dd") + ".txt");
            Require(File.Exists(farFile), "删除前当天 txt 存在");
            var doomedId = doomed.Id;
            Require((bool)typeof(PetWindow).GetMethod("DeleteReminder", Flags).Invoke(pet, new object[] { doomedId }),
                "删除事件成功");
            Pump(60);
            Require(!File.Exists(farFile), "删除唯一事件后当天 txt 被清理");
            Require(new ReminderStore(root).Load().All(item => item.Id != doomedId), "JSON 中不再包含已删除事件");
            Console.WriteLine("PASS 删除事件并清理空白天镜像");

            // 6) 稍后提醒 → 到点 → 已完成，之后不再提醒。
            ReminderEvent snooze = AddDueEvent(pet, "稍后事件");
            Call(pet, "CheckReminders");
            Pump(150);
            Require(Get(pet, "reminderBubble") != null, "稍后测试：先出现提醒");
            Call(pet, "SnoozeReminder");
            Pump(150);
            Require(snooze.SnoozeUntilUtcTicks > 0 && Get(pet, "reminderBubble") == null, "稍后生成提醒点并收起");
            snooze.SnoozeUntilUtcTicks = DateTimeOffset.UtcNow.AddSeconds(-1).UtcTicks;
            Call(pet, "CheckReminders");
            Pump(150);
            var occurrence = (ReminderOccurrence)Get(pet, "reminderOccurrence");
            Require(occurrence != null && occurrence.Kind == ReminderOccurrenceKind.Snooze, "到点后显示的是稍后提醒");
            Call(pet, "OpenReminders");
            var liveDialog = (ReminderDialog)Get(pet, "reminderDialog");
            ClickButton((Window)Get(pet, "reminderBubble"), "已完成");
            Pump(150);
            Require(snooze.Status == ReminderStatus.Done, "已完成写入事件状态");
            Require(new ReminderStore(root).ReadHistory().Any(item => item.Event.Id == snooze.Id && item.Outcome == "已完成"),
                "已完成状态落盘");
            Call(pet, "CheckReminders");
            Pump(150);
            Require(Get(pet, "reminderBubble") == null, "完成后不再提醒");
            Console.WriteLine("PASS 稍后提醒、到期与完成停止");
            Require(!Descendants(liveDialog).OfType<Button>().Any(b => Convert.ToString(b.Content).Contains("可恢复") || Equals(b.Content, "恢复提醒")),
                "主界面仅通过历史日程访问恢复操作");
            pet.Close(); Pump(80);
            pet = OpenPet(prefs);
            Call(pet, "OpenReminders");
            liveDialog = (ReminderDialog)Get(pet, "reminderDialog");
            ClickButton(liveDialog, "历史日程"); Pump(80);
            var side = (Window)Get(liveDialog, "allWindow");
            var row = Descendants(side).OfType<Expander>().Single(r => Descendants(r).OfType<TextBlock>().Any(t => t.Text == snooze.Title));
            Require(!row.IsExpanded && !Descendants(side).OfType<Button>().Any(b => b.IsVisible && Equals(b.Content, "恢复提醒")),
                "重启后历史条目默认收起");
            row.IsExpanded = true; Pump(50);
            Require(Descendants(row).OfType<Button>().Single(b => Equals(b.Content, "恢复提醒")).IsVisible,
                "提前完成的日程可在展开详情中恢复");
            var archived = store.ReadHistory().Single(item => item.Event.Id == snooze.Id);
            Call(liveDialog, "RefreshIfExpired", ReminderSchedule.ToUtc(archived.Event.ToEvent().LocalEnd, TimeZoneInfo.Local));
            Pump(50);
            Require(side.IsVisible && Descendants(side).OfType<Expander>().Single(r => r.IsExpanded) != null &&
                Descendants(side).OfType<TextBlock>().Any(t => t.Text == snooze.Title) &&
                !Descendants(side).OfType<Button>().Any(b => b.IsVisible && Equals(b.Content, "恢复提醒")), "到达原定结束时刻仍显示展开的记录，恢复按钮消失");
            liveDialog.RefreshList();
            Pump(50);
            ClickButton(side, "恢复提醒"); Pump(100);
            Require(side.IsVisible && !Descendants(side).OfType<TextBlock>().Any(t => t.Text == snooze.Title) &&
                store.Load().Single(item => item.Id == snooze.Id).Status == ReminderStatus.Pending &&
                store.ReadHistory().All(item => item.Event.Id != snooze.Id), "恢复成功后历史移除该项并回到活动列表");
            Console.WriteLine("PASS 实际气泡完成、窗口重启、侧栏恢复及原事件重新入列");

            // 留一份可查看的存储证据。
            Copy(storePath, "events.json");
            foreach (string day in Directory.GetFiles(store.DaysDirectory, "*.txt"))
                Copy(day, "day-" + Path.GetFileName(day));
        }
        finally
        {
            pet.Close();
            Pump(80);
        }
    }

    private static PetWindow OpenPet(string prefs)
    {
        var pet = new PetWindow(prefs);
        pet.ShowActivated = false;
        pet.Show();
        Pump(160);
        return pet;
    }

    private static ReminderDialog OpenDialog(PetWindow pet)
    {
        var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
        ReminderSaveHandler save = delegate(ReminderEvent evt, out string error)
        {
            object[] args = { evt, null };
            bool ok = (bool)typeof(PetWindow).GetMethod("SaveReminder", Flags).Invoke(pet, args);
            error = (string)args[1];
            return ok;
        };
        var dialog = new ReminderDialog(events, save, delegate { return false; }, DateTime.Now) { Owner = pet };
        dialog.ShowActivated = false;
        dialog.Show();
        Pump(150);
        return dialog;
    }

    private static void Fill(ReminderDialog dialog, string title, DateTime day, string start, string end,
        int levelIndex, int lead, int repeat)
    {
        ((TextBox)Get(dialog, "title")).Text = title;
        ((ReminderDateTimeInput)Get(dialog, "dateText")).Text = day.ToString("yyyy-MM-dd");
        ((ReminderDateTimeInput)Get(dialog, "start")).Text = start;
        ((ReminderDateTimeInput)Get(dialog, "end")).Text = end;
        ((ReminderDateTimeInput)Get(dialog, "remind")).Text = start;
        ((ComboBox)Get(dialog, "level")).SelectedIndex = levelIndex;
        ((ComboBox)Get(dialog, "leadUnit")).SelectedIndex = 0;
        ((TextBox)Get(dialog, "lead")).Text = lead.ToString();
        ((TextBox)Get(dialog, "repeat")).Text = repeat.ToString();
        Pump(40);
        ClickButton(dialog, "保存事件");
        Pump(120);
    }

    private static ReminderEvent AddDueEvent(PetWindow pet, string title)
    {
        var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
        DateTime now = DateTime.Now;
        var evt = new ReminderEvent
        {
            Title = title,
            LocalStart = now.AddMinutes(-2),
            LocalEnd = now.AddMinutes(40),
            Level = ReminderLevel.Repeat,
            LocalRemindAt = now.AddMinutes(-2),
            LeadMinutes = 0,
            RepeatMinutes = 30,
            Status = ReminderStatus.Pending
        };
        events.Add(evt);
        return evt;
    }

    private static void Save(PetWindow pet, ReminderEvent evt)
    {
        object[] args = { evt, null };
        bool ok = (bool)typeof(PetWindow).GetMethod("SaveReminder", Flags).Invoke(pet, args);
        if (!ok) throw new InvalidOperationException("保存失败：" + args[1]);
    }

    private static void ClickSprite(PetWindow pet)
    {
        var sprite = (Image)Get(pet, "sprite");
        sprite.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        sprite.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
    }

    private static void ClickButton(DependencyObject root, string label)
    {
        var button = Descendants(root).OfType<Button>().FirstOrDefault(item => Equals(item.Content, label));
        if (button == null) throw new InvalidOperationException("找不到按钮：" + label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void Copy(string source, string name)
    {
        try { File.Copy(source, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name), true); }
        catch (IOException) { }
    }

    private static object Get(object target, string name)
    {
        return target.GetType().GetField(name, Flags).GetValue(target);
    }

    private static void Call(object target, string name, params object[] args)
    {
        target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAILED: " + message);
    }

    private static void Pump(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        } while (clock.ElapsedMilliseconds < milliseconds);
    }
}
