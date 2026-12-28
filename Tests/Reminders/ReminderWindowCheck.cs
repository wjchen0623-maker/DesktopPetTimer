using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

/// <summary>
/// P3 集成检查：真实 PetWindow + 日程提醒卡片。
/// 覆盖底层/置顶时提醒可见、点击人物确认、一次点击不误开设置、
/// 收到/稍后/完成三条路径、重启后不重复。
/// </summary>
internal static class ReminderWindowCheck
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            PreviewScenesAndEffects();
            VisualQueue();
            DialogEntryAndFollow(false);
            DialogEntryAndFollow(true);
            RunScenario(false);
            RunScenario(true);
            RestartKeepsProgress();
            EditAfterNotification();
            PendingDoesNotBlock();
            QueueAndCountdown();
            LivePollAndUnansweredReminder();
            ReminderDuringDraftAndEditing();
            ReminderPreview();
            app.Shutdown();
            Console.WriteLine("All reminder window checks passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            app.Shutdown();
            return 1;
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);

    private static bool NativeTopmost(Window window)
    {
        return (GetWindowLong(new WindowInteropHelper(window).Handle, -20) & 8) != 0;
    }

    private static string NewFolder(string name)
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        Directory.CreateDirectory(root);
        string folder = Path.Combine(root, name);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static PetWindow OpenPet(string folder, bool onTop)
    {
        string prefs = Path.Combine(folder, "prefs.txt");
        File.WriteAllLines(prefs, new[] { onTop.ToString(), "False", "portrait-original", "1", "100", "False", "0", "False" });
        var pet = new PetWindow(prefs);
        pet.ShowActivated = false;
        pet.Show();
        Pump(120);
        return pet;
    }

    private static ReminderEvent AddDueEvent(PetWindow pet, ReminderLevel level)
    {
        var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
        DateTime now = DateTime.Now;
        var evt = new ReminderEvent
        {
            Title = "整理实验记录",
            LocalStart = now.AddMinutes(level == ReminderLevel.AtTime ? 0 : -20),
            LocalEnd = now.AddMinutes(40),
            Level = level,
            LocalRemindAt = now.AddMinutes(-1),
            LeadMinutes = 20,
            RepeatMinutes = 30,
            Status = ReminderStatus.Pending
        };
        events.Add(evt);
        Call(pet, "CheckReminders");
        Pump(150);
        return evt;
    }

    private static void RunScenario(bool onTop)
    {
        string folder = NewFolder(onTop ? "top" : "bottom");
        PetWindow pet = OpenPet(folder, onTop);
        try
        {
            Call(pet, "SetEffect", PetAppearance.All[0].Character.AlertEffects[1]);
            ReminderEvent evt = AddDueEvent(pet, ReminderLevel.AtTime);
            Require(Get(pet, "reminderBubble") != null, "到点后显示提醒卡片");
            Require((bool)Get(pet, "reminderShowing"), "提醒态已建立");
            var bubble = (Window)Get(pet, "reminderBubble");
            Require(bubble.IsVisible, "提醒卡片可见");
            Require(bubble.Topmost == pet.Topmost, "卡片与角色同层级");
            Require(pet.Topmost && NativeTopmost(pet) && NativeTopmost(bubble), "真实人物和气泡原生窗口随提醒置顶");
            Require(Get(pet, "effectsWindow") != null, "提醒复用计时器的到时特效");
            var firefly = PetAppearance.All.First(p => p.Character.id == "firefly");
            Call(pet, "SetAppearance", firefly);
            var wing = firefly.Character.AlertEffects.Single(e => e.id == "wing-orbit");
            Call(pet, "SetEffect", wing);
            Require(ReferenceEquals(Get(Get(pet, "effectsWindow"), "effect"), wing) && Get(pet, "reminderBubble") == bubble,
                "日程提醒期间换角色和特效，保留同一张待响应卡片");
            Require(ReminderTextOf(pet).Contains("到时间") && !ReminderTextOf(pet).Contains("完成了吗"), "第一档只提示到点");
            Require(ReminderTextOf(pet).Contains(evt.LocalStart.ToString("H:mm")), "气泡包含时间点");

            // 点人物应只确认提醒，不打开计时设置、不打开聊天。
            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderBubble") == null, "日程提醒未收起");
            Require(Get(pet, "reminderBubble") == null, "点击人物关闭提醒卡片");
            Require(Get(pet, "effectsWindow") == null, "确认后特效一起收起");
            Require(!(bool)Get(pet, "reminderShowing"), "提醒态已清除");
            Require(Get(pet, "settingsDialog") == null, "确认提醒的那次点击不打开计时设置");
            Require(Get(pet, "chat") == null, "确认提醒的那次点击不打开聊天");
            Require(evt.Muted, "收到后标记静音，停止追提醒");
            Require(pet.Topmost == onTop && NativeTopmost(pet) == onTop, "确认后恢复原来的层级");
            Console.WriteLine("PASS {0}：提醒可见、点击只确认、层级恢复", onTop ? "置顶" : "底层");

            // 稍后提醒：窗口关闭并生成新的提醒点。
            evt.Muted = false;
            evt.LastFiredUtcTicks = 0;
            Call(pet, "CheckReminders");
            Pump(150);
            Require(Get(pet, "reminderBubble") != null, "再次到点重新显示");
            var showing = (ReminderOccurrence)Get(pet, "reminderOccurrence");
            if (showing != null) evt = showing.Event;
            Call(pet, "SnoozeReminder");
            Pump(150);
            Require(evt.SnoozeUntilUtcTicks > 0, "稍后生成一次性提醒点");
            Require(Get(pet, "reminderBubble") == null, "稍后后卡片收起");

            // 完成：关闭该事件后续所有提醒。
            evt.SnoozeUntilUtcTicks = 0;
            evt.LastFiredUtcTicks = 0;
            Call(pet, "CheckReminders");
            Pump(150);
            Require(Get(pet, "reminderBubble") != null, "完成后再次展示前仍有提醒");
            Call(pet, "CompleteReminder");
            Pump(150);
            Require(evt.Status == ReminderStatus.Done, "已完成写入事件状态");
            Require(Get(pet, "reminderBubble") == null, "完成后卡片收起");

            string storePath = pet.ReminderStorePath;
            Require(File.Exists(storePath), "提醒进度写入本地文件");
            string text = File.ReadAllText(storePath);
            Require(!text.Contains(evt.Id) && new ReminderStore(folder).ReadHistory().Any(item => item.Event.Id == evt.Id && item.Outcome == "已完成"), "完成日程从活动文件转入历史");
        }
        finally
        {
            pet.Close();
            Pump(80);
        }
    }

    private static void RestartKeepsProgress()
    {
        string folder = NewFolder("restart");
        PetWindow first = OpenPet(folder, true);
        try
        {
            ReminderEvent evt = AddDueEvent(first, ReminderLevel.AtTime);
            Require(Get(first, "reminderBubble") != null, "重启测试：首次显示提醒");
            ClickSprite(first);
            CheckRunner.Until(() => evt.Muted, "未记录确认状态");
            Require(evt.Muted, "重启测试：已收到");
        }
        finally
        {
            first.Close();
            Pump(80);
        }

        PetWindow second = OpenPet(folder, true);
        try
        {
            Pump(250);
            Require(Get(second, "reminderBubble") == null, "重启后已确认的提醒不再重复");
            var events = (List<ReminderEvent>)Get(second, "reminderEvents");
            Require(events.Count == 1 && events[0].Muted, "重启后事件与静音状态都恢复");
            Console.WriteLine("PASS 重启后提醒进度恢复且不重复");
        }
        finally
        {
            second.Close();
            Pump(80);
        }
    }

    private static void EditAfterNotification()
    {
        PetWindow pet = OpenPet(NewFolder("edit-fired"), false);
        try
        {
            var evt = AddDueEvent(pet, ReminderLevel.AtTime);
            var renamed = new ReminderEvent { Id = evt.Id, Title = "改名测试", Important = true,
                LocalStart = evt.LocalStart, LocalEnd = evt.LocalEnd, LocalRemindAt = evt.LocalRemindAt };
            Require(SaveEvent(pet, renamed) && renamed.LastFiredUtcTicks == evt.LastFiredUtcTicks &&
                renamed.LastFiredUtcTicks > 0 && ReminderTextOf(pet).Contains(renamed.Title), "定点提醒弹出后可改名且保留触发进度");
            Call(pet, "SnoozeReminder");
            var saved = renamed.Clone();
            saved.SnoozeUntilUtcTicks = 0;
            Require(SaveEvent(pet, saved) && saved.SnoozeUntilUtcTicks > 0, "编辑不清除稍后提醒");
            var invalid = saved.Clone();
            invalid.LocalRemindAt = invalid.LocalRemindAt.AddMinutes(-5);
            Require(!SaveEvent(pet, invalid), "编辑不能改为其他已过去的提醒点");
            invalid = saved.Clone();
            invalid.Id = Guid.NewGuid().ToString("N");
            Require(!SaveEvent(pet, invalid), "新建不能沿用已过期的定点");
            Console.WriteLine("PASS 已提醒定点的编辑与进度保护");
        }
        finally { pet.Close(); Pump(80); }
    }

    private static void QueueClick(PetWindow pet, string name)
    {
        var bubble = (Window)Get(pet, "reminderBubble");
        var button = Descendants(bubble).OfType<Button>().Single(b => Equals(b.Content, name) ||
            System.Windows.Automation.AutomationProperties.GetName(b) == name);
        Require(button.IsVisible, "队列按钮可见 " + name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(100);
    }

    private static void Snapshot(Window window, string file)
    {
        window.UpdateLayout();
        var root = (FrameworkElement)window.Content;
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * 2 + 32),
            (int)Math.Ceiling(root.ActualHeight * 2 + 32), 192, 192, PixelFormats.Pbgra32);
        image.Render(root);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using (var stream = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, file))) encoder.Save(stream);
    }

    private static void VisualQueue()
    {
        var folder = NewFolder("queue-views");
        var pet = OpenPet(folder, false);
        try
        {
            DateTime now = DateTime.Now;
            var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
            var a = new ReminderEvent { Title = "提交课程报告", Important = true, LocalStart = now.AddMinutes(15),
                LocalEnd = now.AddHours(1), LocalRemindAt = now.AddMinutes(-2) };
            var b = new ReminderEvent { Title = "整理实验数据", LocalStart = now.AddMinutes(30),
                LocalEnd = now.AddHours(1), LocalRemindAt = now.AddMinutes(-4) };
            var c = new ReminderEvent { Title = "与小组核对下周实验计划及所有需要复查的原始记录", LocalStart = now.AddMinutes(40),
                LocalEnd = now.AddHours(2), LocalRemindAt = now.AddMinutes(-3) };
            var study = new ReminderEvent { Id = "finals-queue-test", Title = "复习笔记", LocalStart = now.AddMinutes(50),
                LocalEnd = now.AddMinutes(50), LocalRemindAt = now.AddMinutes(-1) };
            events.AddRange(new[] { a, b, c, study });
            Call(pet, "CheckReminders"); Pump(160);
            var bubble = (Window)Get(pet, "reminderBubble");
            Require(ReminderTextOf(pet).Contains("1 / 4") && ReminderTextOf(pet).Contains(a.Title) &&
                b.LastFiredUtcTicks == 0, "重要卡置前，待处理数量正确，尚未展示不消费");
            Snapshot(bubble, "queue.png");
            QueueClick(pet, "待处理列表");
            Require(Descendants(bubble).OfType<Button>().Count(item => item.Tag is ReminderEvent) == 4 &&
                c.LastFiredUtcTicks == 0, "展开列表未触发其他日程");
            var view = (ScrollViewer)Get(bubble, "choices");
            Require(view.ScrollableHeight < 1, "四条以内完整显示，无残行");
            Snapshot(bubble, "queue-list.png");
            QueueClick(pet, "查看提醒 " + c.Title);
            Require(ReminderTextOf(pet).Contains("3 / 4") && !a.Muted && b.LastFiredUtcTicks == 0 &&
                c.LastFiredUtcTicks > 0, "选择第三张，不误确认或跳过中间项");
            QueueClick(pet, "下一条");
            Require(ReminderTextOf(pet).Contains(study.Title) && Descendants((Window)Get(pet,"reminderBubble")).OfType<Button>()
                .Any(btn => Equals(btn.Content,"本节完成")), "切换到学习日程时显示专用操作");
            QueueClick(pet, "下一条");
            Require(ReminderTextOf(pet).Contains("1 / 4"), "下一条循环到第一条");
            QueueClick(pet, "上一条");
            Require(ReminderTextOf(pet).Contains("4 / 4"), "上一条循环到最后一条");
            bubble = (Window)Get(pet,"reminderBubble");
            bubble.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(bubble), Environment.TickCount, Key.Right)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Pump(100);
            Require(ReminderTextOf(pet).Contains(a.Title), "方向键切换");
            QueueClick(pet, "下一条");
            long fired = b.LastFiredUtcTicks;
            Require(fired > 0 && events.All(evt => !evt.Muted), "浏览不代为确认");
            QueueClick(pet, "收起");
            var badge = (Window)Get(pet, "reminderBadge");
            Require(badge != null && badge.IsVisible && Get(pet,"reminderBubble") == null &&
                !(bool)Get(pet,"reminderShowing") && Get(pet,"effectsWindow") == null && !NativeTopmost(pet),
                "收起全部已展示提醒后只保留安静入口，恢复原层级");
            Snapshot(badge, "queue-badge.png");
            var look = PetAppearance.All.First(p => p.Character.id == "firefly");
            Call(pet, "SetAppearance", look); Pump(80);
            Require(badge.Icon == CharacterTheme.Current.Style.Portrait &&
                Descendants(badge).OfType<TextBlock>().Any(t => t.Text.Contains("4 条")), "收纳入口换角色且保留数量");
            Require(pet.DeleteReminder(study.Id), "删除收纳中的学习事件");
            pet.Close(); Pump(100);
            pet = OpenPet(folder, false);
            badge = (Window)Get(pet, "reminderBadge");
            Require(badge != null && Get(pet, "reminderBubble") == null &&
                Descendants(badge).OfType<TextBlock>().Any(t => t.Text.Contains("3 条")), "真实重启恢复三个收纳项，不重弹");
            Descendants(badge).OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(100);
            Require(ReminderTextOf(pet).Contains("1 / 3") && Get(pet, "reminderBadge") == null, "点击收纳入口恢复列表");
            QueueClick(pet, "下一条");
            QueueClick(pet, "稍后 10 分钟");
            events = (List<ReminderEvent>)Get(pet,"reminderEvents");
            Require(events.Single(evt => evt.Id == b.Id).SnoozeUntilUtcTicks > 0 &&
                events.Single(evt => evt.Id == b.Id).LastFiredUtcTicks == fired && ReminderTextOf(pet).Contains("1 / 2"),
                "稍后只改变当前卡片，恢复上一张并更新数量");
            Call(pet, "CheckRemindersAt", DateTimeOffset.Now.AddSeconds(65)); Pump(120);
            badge = (Window)Get(pet, "reminderBadge");
            Require(badge != null && Get(pet, "effectsWindow") == null && events.All(evt => !evt.Muted), "超时自动收起，不代为确认");
            Require(pet.DeleteReminder(a.Id) && pet.DeleteReminder(c.Id) && Get(pet,"reminderBadge") == null,
                "最后一张收纳卡移除后入口消失");
            CheckLargeQueue(pet);
            Console.WriteLine("PASS 队列导航、列表直达、学习卡、收纳、重启、角色切换与逐条回应");
        }
        finally { pet.Close(); Pump(80); }
    }

    private static void CheckLargeQueue(PetWindow pet)
    {
        var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
        events.Clear();
        var now = DateTime.Now;
        for (int i = 0; i < ReminderStore.MaxEvents; ++i)
            events.Add(new ReminderEvent { Title = "任务 " + (i+1) + " · " + new string('长', 42), LocalStart = now.AddHours(1),
                LocalEnd = now.AddHours(2), LocalRemindAt = now.AddMinutes(-5).AddSeconds(i) });
        Call(pet, "CheckReminders"); Pump(100);
        QueueClick(pet, "上一条");
        QueueClick(pet, "待处理列表");
        var bubble = (Window)Get(pet, "reminderBubble");
        var scroll = (ScrollViewer)Get(bubble, "choices");
        var label = (TextBlock)Get(bubble, "counter");
        Require(scroll.ScrollableHeight > 0 && scroll.VerticalOffset > 0 && scroll.ViewportHeight <= 185 &&
            label.Text.Contains("200 / 200") && label.ActualWidth >= label.DesiredSize.Width - 1,
            "200 条上限时数量完整，列表滚动定位到当前项");
        Require(events.Count(item => item.PendingCard.HasValue) == 2, "展开长列表不会批量消费到期点");
        Snapshot(bubble, "queue-many.png");
    }

    private static void PendingDoesNotBlock()
    {
        var pet = OpenPet(NewFolder("unanswered"), false);
        try
        {
            var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
            var now = new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(9));
            var a = new ReminderEvent { Title = "旧卡", LocalStart = now.LocalDateTime, LocalEnd = now.AddMinutes(10).LocalDateTime,
                LocalRemindAt = now.LocalDateTime };
            var b = new ReminderEvent { Title = "重要事项", LocalStart = now.AddMinutes(15).LocalDateTime,
                LocalEnd = now.AddMinutes(45).LocalDateTime, LocalRemindAt = now.AddMinutes(15).LocalDateTime, Important = true };
            events.Add(a);
            events.Add(b);
            Call(pet, "CheckRemindersAt", now);
            var old = (Window)Get(pet, "reminderBubble");
            var oldDone = Descendants(old).OfType<Button>().Single(button => Equals(button.Content, "已完成"));
            Call(pet, "CheckRemindersAt", now.AddMinutes(20));
            Require(!old.IsVisible && ReminderTextOf(pet).Contains(b.Title) && !a.Muted && b.LastFiredUtcTicks > 0,
                "09:10 到期的旧卡未回应也不能阻塞 09:15 的重要事项");
            oldDone.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(b.Status == ReminderStatus.Pending && !b.Muted, "旧气泡操作不会误处理新日程");
            Call(pet, "AcknowledgeReminder");
            var c = new ReminderEvent { Title = "普通事项", LocalStart = now.AddMinutes(20).LocalDateTime,
                LocalEnd = now.AddMinutes(60).LocalDateTime, LocalRemindAt = now.AddMinutes(20).LocalDateTime };
            var d = new ReminderEvent { Title = "紧急事项", LocalStart = now.AddMinutes(21).LocalDateTime,
                LocalEnd = now.AddMinutes(60).LocalDateTime, LocalRemindAt = now.AddMinutes(21).LocalDateTime, Important = true };
            events.Add(c);
            events.Add(d);
            Call(pet, "CheckRemindersAt", now.AddMinutes(20).AddSeconds(50));
            long fired = c.LastFiredUtcTicks;
            Call(pet, "CheckRemindersAt", now.AddMinutes(21));
            Require(ReminderTextOf(pet).Contains(d.Title) && fired > 0 && !c.Muted, "重要日程立即打断仍在进行的普通提醒");
            var renamed = c.Clone();
            renamed.Title = "等待中的改名";
            Require(SaveEvent(pet, renamed), "挂起时可以编辑");
            Call(pet, "AcknowledgeReminder");
            Call(pet, "CheckRemindersAt", now.AddMinutes(21));
            Require(ReminderTextOf(pet).Contains(renamed.Title) && renamed.LastFiredUtcTicks == fired, "原卡恢复并保留改名和进度");
            var e = new ReminderEvent { Title = "下一张普通卡", LocalStart = now.AddMinutes(22).LocalDateTime,
                LocalEnd = now.AddMinutes(22).LocalDateTime, LocalRemindAt = now.AddMinutes(22).LocalDateTime };
            events.Add(e);
            Call(pet, "CheckRemindersAt", now.AddMinutes(22));
            Require(ReminderTextOf(pet).Contains(e.Title) && !renamed.Muted, "普通卡片也有机会展示");
            Call(pet, "CheckRemindersAt", now.AddMinutes(22).AddSeconds(20));
            Require(ReminderTextOf(pet).Contains(e.Title), "瞬时日程保留回应时间");
            Call(pet, "CheckRemindersAt", now.AddMinutes(23));
            Require(ReminderTextOf(pet).Contains(renamed.Title), "瞬时日程超时后收起并恢复普通卡");
            Call(pet, "CheckRemindersAt", now.AddMinutes(61));
            Require(Get(pet, "reminderBubble") == null && !renamed.Muted, "过期卡片收起且不代替用户确认");
            Console.WriteLine("PASS 未回应让位、重要优先、旧卡操作隔离、挂起编辑、恢复与到期收纳");
        }
        finally { pet.Close(); Pump(80); }
    }

    private static void QueueAndCountdown()
    {
        string folder = NewFolder("queue");
        PetWindow pet = OpenPet(folder, true);
        try
        {
            var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
            DateTime now = DateTime.Now;
            var first = new ReminderEvent
            {
                Title = "先到期的事",
                LocalStart = now.AddMinutes(-10),
                LocalEnd = now.AddMinutes(20),
                Level = ReminderLevel.AtTime,
                LocalRemindAt = now.AddMinutes(-2)
            };
            var second = new ReminderEvent
            {
                Title = "后到期的事",
                LocalStart = now.AddMinutes(-5),
                LocalEnd = now.AddMinutes(30),
                Level = ReminderLevel.AtTime,
                LocalRemindAt = now.AddMinutes(-1)
            };
            events.Add(first);
            events.Add(second);
            Call(pet, "CheckReminders");
            CheckRunner.Until(() => Get(pet, "reminderBubble") != null, "日程提醒未显示");
            var occurrence = (ReminderOccurrence)Get(pet, "reminderOccurrence");
            Require(occurrence != null && occurrence.Event.Title == "先到期的事", "同刻多条按时间顺序只显示一条");

            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderOccurrence") != null && !ReferenceEquals(occurrence, Get(pet, "reminderOccurrence")), "第二条提醒未显示");
            occurrence = (ReminderOccurrence)Get(pet, "reminderOccurrence");
            Require(occurrence != null && occurrence.Event.Title == "后到期的事", "确认后顺序显示下一条");
            Require(first.Muted, "第一张卡片的确认只作用于它自己");
            Require(!second.Muted, "第二张卡片仍未确认");

            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderBubble") == null, "日程提醒未收起");
            Require(Get(pet, "reminderBubble") == null, "全部确认后不再显示");

            // 与长倒计时并存：事件照常提醒，倒计时不被吞掉。
            Call(pet, "StartCountdown", TimeSpan.FromHours(1));
            Pump(120);
            var digits = (TextBlock)Get(pet, "digits");
            var during = new ReminderEvent
            {
                Title = "倒计时中的会议",
                LocalStart = now.AddMinutes(-1), LocalEnd = now.AddMinutes(40),
                Level = ReminderLevel.AtTime, LocalRemindAt = now.AddMinutes(-1)
            };
            events.Add(during);
            Call(pet, "CheckReminders");
            CheckRunner.Until(() => Get(pet, "reminderBubble") != null, "日程提醒未显示");
            Require(Get(pet, "reminderBubble") != null, "倒计时运行中事件提醒照常显示");
            Require(Get(pet, "deadline") != null && digits.Text != "00:00:00", "事件提醒不改变或吞掉倒计时");
            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderBubble") == null, "日程提醒未收起");

            // 倒计时报警优先：报警期间事件提醒排队，确认倒计时后再补上。
            Call(pet, "StartCountdown", TimeSpan.FromSeconds(1));
            CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000);
            Require((bool)Get(pet, "alerting"), "倒计时到点进入报警");
            var waiting = new ReminderEvent
            {
                Title = "报警期间的事件",
                LocalStart = now.AddMinutes(-1), LocalEnd = now.AddMinutes(40),
                Level = ReminderLevel.AtTime, LocalRemindAt = now.AddMinutes(-1)
            };
            events.Add(waiting);
            Call(pet, "CheckReminders");
            Pump(120);
            Require(Get(pet, "reminderBubble") == null, "倒计时报警期间事件提醒排队等待");
            ClickSprite(pet);
            CheckRunner.Until(() => !(bool)Get(pet, "alerting"), "倒计时未确认");
            Require(!(bool)Get(pet, "alerting"), "点击先确认倒计时报警");
            Call(pet, "CheckReminders");
            CheckRunner.Until(() => Get(pet, "reminderBubble") != null, "日程提醒未显示");
            Require(Get(pet, "reminderBubble") != null, "倒计时确认后补上排队的提醒");
            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderBubble") == null, "日程提醒未收起");
            Require(Get(pet, "reminderBubble") == null, "排队提醒确认后收起");
            Console.WriteLine("PASS 多条排队、倒计时并存与报警期间排队");
        }
        finally
        {
            pet.Close();
            Pump(80);
        }
    }

    private static void LivePollAndUnansweredReminder()
    {
        var pet = OpenPet(NewFolder("live-poll"), false);
        try
        {
            DateTime start = DateTime.Now.AddMinutes(-1);
            var evt = new ReminderEvent { Title = "核对记录", Level = ReminderLevel.RepeatWithAsk, LeadMinutes = 0,
                RepeatMinutes = 5, LocalStart = start, LocalEnd = start.AddMinutes(10) };
            Require(SaveEvent(pet, evt), "通过桌宠的保存入口创建日程");
            var wait = Stopwatch.StartNew();
            while (Get(pet, "reminderBubble") == null && wait.Elapsed < TimeSpan.FromSeconds(15)) Pump(50);
            var bubble = (Window)Get(pet, "reminderBubble");
            Require(bubble != null && NativeTopmost(bubble), "真实轮询自动展示到期日程");
            var renamed = evt.Clone();
            renamed.Title = "核对观测记录";
            Require(SaveEvent(pet, renamed) && ReminderTextOf(pet).Contains(renamed.Title), "改标题后仍可回应当前事件");
            long slot = renamed.LastFiredUtcTicks;
            Call(pet, "CheckRemindersAt", new DateTimeOffset(start.AddMinutes(6)));
            Require(ReferenceEquals(bubble, Get(pet, "reminderBubble")) && renamed.LastFiredUtcTicks > slot,
                "未回应时复用当前气泡并展示下一提醒点");
            Call(pet, "CheckRemindersAt", new DateTimeOffset(start.AddMinutes(11)));
            Require(((ReminderOccurrence)Get(pet, "reminderOccurrence")).Kind == ReminderOccurrenceKind.Ask,
                "未回应时照常切换到完成询问");
            Call(pet, "StartCountdown", TimeSpan.FromMilliseconds(300));
            CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000);
            Require((bool)Get(pet, "alerting") && bubble.IsVisible, "日程展示期间倒计时独立到期");
            ClickSprite(pet);
            Require(renamed.Muted && (bool)Get(pet, "alerting") && Get(pet, "reminderBubble") == null,
                "第一次点击只确认可见日程");
            ClickSprite(pet);
            Require(!(bool)Get(pet, "alerting") && !NativeTopmost(pet), "第二次点击确认倒计时并沉底");
            Console.WriteLine("PASS 真实轮询、未回应时追提醒和询问、改标题、两个提醒分别确认");
        }
        finally { pet.Close(); Pump(80); }
    }

    private static void ReminderDuringDraftAndEditing()
    {
        string folder = NewFolder("draft");
        PetWindow pet = OpenPet(folder, true);
        ReminderDialog dialog = null;
        try
        {
            // 正在输入聊天草稿：提醒可见，草稿和聊天都不丢。
            Call(pet, "EnsureChatController");
            var controller = Get(pet, "chat");
            Call(controller, "Open");
            Pump(120);
            var chatBubble = (ChatBubbleWindow)Get(controller, "bubble");
            var draft = (TextBox)Get(chatBubble, "input");
            draft.Text = "正在输入、还没发的草稿";
            AddDueEvent(pet, ReminderLevel.AtTime);
            Require(Get(pet, "reminderBubble") != null, "聊天草稿打开时提醒照常可见");
            Require(chatBubble.IsVisible && draft.Text.Contains("草稿"), "提醒不关闭聊天、不清空草稿");
            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderBubble") == null, "日程提醒未收起");
            Require(Get(pet, "reminderBubble") == null, "确认提醒后卡片收起");
            Require(Get(pet, "settingsDialog") == null, "确认提醒的那次点击不打开计时设置");
            Require(chatBubble.IsVisible && ((TextBox)Get(chatBubble, "input")).Text == "正在输入、还没发的草稿",
                "确认提醒后聊天与草稿恢复");
            Call(controller, "Dismiss");
            Pump(80);

            // 正在编辑日程：提醒可见，编辑中的内容保留。
            ReminderSaveHandler save = delegate(ReminderEvent evt, out string error)
            {
                object[] args = { evt, null };
                bool ok = (bool)typeof(PetWindow).GetMethod("SaveReminder", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(pet, args);
                error = (string)args[1];
                return ok;
            };
            var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
            dialog = new ReminderDialog(events, save, delegate { return false; }, DateTime.Now) { Owner = pet, ShowActivated = false };
            dialog.Show();
            Pump(120);
            var title = (TextBox)Get(dialog, "title");
            title.Text = "正在编辑的标题";
            AddDueEvent(pet, ReminderLevel.AtTime);
            Require(Get(pet, "reminderBubble") != null, "日程编辑窗口打开时提醒照常可见");
            Require(dialog.IsVisible && title.Text == "正在编辑的标题", "提醒不影响正在编辑的日程");
            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderBubble") == null, "日程提醒未收起");
            Require(Get(pet, "reminderBubble") == null, "日程编辑时确认提醒后卡片收起");
            Require(dialog.IsVisible && ((TextBox)Get(dialog, "title")).Text == "正在编辑的标题",
                "确认提醒后日程编辑窗口与内容恢复");
            Console.WriteLine("PASS 聊天草稿 / 日程编辑中提醒可见且操作恢复");
        }
        finally
        {
            if (dialog != null) dialog.Close();
            pet.Close();
            Pump(80);
        }
    }

    private static void PressButton(Window window, string label)
    {
        Descendants(window).OfType<Button>().Single(btn => Equals(btn.Content,label) && btn.IsVisible)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(90);
    }

    private static void PreviewScenesAndEffects()
    {
        var prefs = Path.Combine(NewFolder("role-preview"), "prefs.txt");
        var pet = new PetWindow(prefs);
        pet.Show();
        var expanded = new[] { "keqing", "shigurekira" }
            .Select(id => PetAppearance.All.First(look => look.Character.id == id)).ToArray();
        foreach (var look in expanded)
        {
            var effects = look.Character.AlertEffects;
            Require(effects.Length > 1 && effects[0].id == "soft-glow", look.Character.id + "扩充后保留柔光默认");
            Call(pet,"SetAppearance",look);
            Call(pet,"SetEffect",effects[0]); // 沿用原来的唯一选项，不应写成手选。
        }
        Call(pet, "SavePreferences");
        pet.Close(); Pump(80);
        pet = new PetWindow(prefs);
        try
        {
            pet.Show(); Pump(100);
            Require(((Dictionary<string,string>)Get(pet,"selectedEffects")).Count == 0, "重启保留自动特效，不把旧版占位值当成手选");
            Call(pet,"OpenReminders"); Pump(150);
            var dialog = (Window)Get(pet,"reminderDialog");
            PressButton(dialog,"预览");
            var preview = (Window)Get(pet,"reminderPreview");
            Require(preview != null && preview.IsVisible, "日程窗口可直接开启预览");
            var looks = PetAppearance.All.GroupBy(look => look.Character.id).Select(group => group.First()).ToArray();
            foreach (var look in looks)
            {
                Call(pet,"SetAppearance",look); Pump(100);
                Require(preview.Icon == CharacterTheme.Current.Style.Portrait, "预览跟随角色主题 " + look.Character.id);
                if (look.Character.id == "sparxie")
                    Require(((PetAlertEffect)Get(pet,"displayedEffect")).id == "dream-notes", "默认角色重启后按场景切换");
                Snapshot(preview, "preview-" + look.Character.id + ".png");
            }
            var keqing = looks.Single(look => look.Character.id == "keqing");
            var kira = looks.Single(look => look.Character.id == "shigurekira");
            Call(pet,"SetAppearance",keqing); Pump(80);
            var first = ((TextBlock)Get(preview, "messageText")).Text;
            PressButton(preview, "换一句");
            Require(((TextBlock)Get(preview,"messageText")).Text != first, "同场景可预览另一句");
            Require(((PetAlertEffect)Get(pet,"displayedEffect")).id == "violet-compass", "刻晴提前星标");
            for (int i = 1; i <= 10; ++i)
            {
                PressButton(preview, "下一场景");
                string heading = ((TextBlock)Get(preview,"headingText")).Text;
                Require(heading.Contains((i % 10 + 1) + "/10"), "预览场景循环 " + heading);
                if (i == 1) Require(((PetAlertEffect)Get(pet,"displayedEffect")).id == "violet-flash", "到点自动切换折线");
                if (i == 4) Require(((ReminderOccurrence)Get(pet,"previewOccurrence")).AsksPreparation, "准备询问保持独立");
                if (i == 7)
                {
                    Require(((Border)Get(preview,"priority")).IsVisible, "重要标记可见");
                    Snapshot(preview, "preview-important.png");
                }
                if (i == 8 || i == 9)
                    Require(Get(pet,"effectsWindow") == null && Get(pet,"previewHint") != null, "本地聊天示例不播放到点效果");
            }
            Call(pet,"SetAppearance",kira); Pump(90);
            Require(((PetAlertEffect)Get(pet,"displayedEffect")).id == "ice-chime", "绮罗提前霜花");
            PressButton(preview, "下一场景");
            Require(((PetAlertEffect)Get(pet,"displayedEffect")).id == "stage-note", "到点切换音符");
            Snapshot(preview, "preview-starting.png");
            PressButton(preview, "上一场景");
            PressButton(dialog, "预览");
            Require(Get(pet,"reminderPreview") == null && Get(pet,"effectsWindow") == null, "再次点击预览关闭特效");
            Require(!File.Exists(pet.ReminderStorePath) && ((List<ReminderEvent>)Get(pet,"reminderEvents")).Count == 0,
                "完整预览不写入真实事件");
            dialog.Close();
            var now = DateTime.Now;
            var evt = new ReminderEvent { Title = "核对数据", LocalStart = now.AddMinutes(30),
                LocalEnd = now.AddMinutes(90), LocalRemindAt = now.AddSeconds(-5) };
            ((List<ReminderEvent>)Get(pet,"reminderEvents")).Add(evt);
            Call(pet,"CheckReminders"); Pump(80);
            Require(ReminderTextOf(pet).Contains("绮罗星来报时") && ((PetAlertEffect)Get(pet,"displayedEffect")).id == "ice-chime",
                "预览未推进实际轮换，真实气泡使用相同场景配置");
            long fired = evt.LastFiredUtcTicks;
            var changed = evt.Clone();
            changed.Important = true;
            Call(pet,"SetAppearance",keqing); Pump(80);
            Require(SaveEvent(pet,changed) && ((PetAlertEffect)Get(pet,"displayedEffect")).id == "violet-flash" &&
                changed.LastFiredUtcTicks == fired, "当前项改成重要只换特效，不重复消费提醒点");
            var fly = looks.Single(look => look.Character.id == "firefly");
            Call(pet, "SetAppearance", fly);
            var manual = fly.Character.AlertEffects.Single(item => item.id == "wing-orbit");
            Call(pet, "SetEffect", manual);
            Require(ReferenceEquals(Get(pet,"displayedEffect"), manual), "手选特效优先于场景");
            Call(pet,"AcknowledgeReminder"); Pump(80);
            foreach (var look in expanded)
            {
                Call(pet,"SetAppearance",look);
                var effects = look.Character.AlertEffects;
                Call(pet,"PreviewEffect");
                Require(ReferenceEquals(Get(pet,"displayedEffect"),effects[0]), "日程场景未覆盖默认计时柔光");
                Call(pet,"StopAlert");
                foreach (var choice in effects.Skip(1))
                {
                    Call(pet,"OpenReminderPreview");
                    Call(pet,"SetEffect",choice);
                    Require(ReferenceEquals(Get(pet,"displayedEffect"),choice), "手选立即覆盖提前场景 " + choice.id);
                    Call(pet,"ChangeReminderSample",1);
                    Require(ReferenceEquals(Get(pet,"displayedEffect"),choice), "手选在到点场景仍优先 " + choice.id);
                    Call(pet,"CloseReminderPreview");
                    Call(pet,"PreviewEffect");
                    Require(ReferenceEquals(Get(pet,"displayedEffect"),choice), "计时器保留角色手选 " + choice.id);
                    Call(pet,"StopAlert");
                }
                Call(pet,"SetEffect",effects[0]); // 从另一项切回柔光，这次确实是手选。
            }
            pet.Close(); Pump(80);
            pet = new PetWindow(prefs);
            pet.Show();
            foreach (var look in expanded)
            {
                Call(pet,"SetAppearance",look);
                Call(pet,"OpenReminderPreview");
                Require(ReferenceEquals(Get(pet,"displayedEffect"),look.Character.AlertEffects[0]),
                    look.Character.id + "重新读取后保留明确切回的柔光");
                Call(pet,"CloseReminderPreview");
            }
            Console.WriteLine("PASS 刻晴和时雨绮罗默认柔光、日程自动切换、手选优先及切回柔光后重读");
            Console.WriteLine("PASS 角色预览十场景、静默聊天示例、专用图案、手选优先、计时独立与零写入");
        }
        finally { pet.Close(); Pump(80); }
    }

    private static void ReminderPreview()
    {
        string folder = NewFolder("preview");
        PetWindow pet = OpenPet(folder, true);
        try
        {
            int events = ((System.Collections.Generic.List<ReminderEvent>)Get(pet, "reminderEvents")).Count;
            Call(pet, "OpenReminderPreview");
            CheckRunner.Until(() => Get(pet, "reminderPreview") != null, "预览未显示");
            var preview = Get(pet, "reminderPreview") as Window;
            Require(preview != null && preview.IsVisible, "开发预览打开提醒气泡");
            Require(Get(pet, "effectsWindow") != null, "开发预览复用到时特效");
            var sparkle = PetAppearance.All.First(p => p.Character.id == "sparkle");
            Call(pet, "SetAppearance", sparkle);
            Require(ReferenceEquals(Get(Get(pet, "effectsWindow"), "effect"), sparkle.Character.AlertEffects[0]) &&
                Get(pet, "reminderPreview") == preview, "开发预览换人时同步换特效");
            Require(!(bool)Get(pet, "reminderShowing") && Get(pet, "reminderOccurrence") == null, "预览不建立真实提醒状态");
            Require(((System.Collections.Generic.List<ReminderEvent>)Get(pet, "reminderEvents")).Count == events, "预览不修改日程数据");
            string text = string.Join(" ", Descendants(preview).OfType<TextBlock>().Select(item => item.Text));
            Require(text.Contains("开始") && !text.Contains("完成了吗"), "预览使用正式提前提醒文案");
            ClickSprite(pet);
            CheckRunner.Until(() => Get(pet, "reminderPreview") == null && Get(pet, "effectsWindow") == null, "预览未收起");
            Require(Get(pet, "reminderPreview") == null && Get(pet, "effectsWindow") == null, "点击人物关闭预览与特效");
            Require(File.Exists(pet.ReminderStorePath) == false || new ReminderStore(folder).Load().Count == events,
                "预览不写入磁盘");
            Console.WriteLine("PASS 提醒表现预览：特效、气泡、关闭且不改数据");
        }
        finally
        {
            pet.Close();
            Pump(80);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr window);

    private static bool Above(Window front, Window back)
    {
        IntPtr target = new WindowInteropHelper(front).Handle;
        for (IntPtr h = GetWindow(new WindowInteropHelper(back).Handle, 3); h != IntPtr.Zero; h = GetWindow(h, 3))
            if (h == target) return true;
        return false;
    }

    private static Rect Bounds(Window window)
    {
        return new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
    }

    private static void DialogEntryAndFollow(bool onTop)
    {
        string folder = NewFolder("dialog-entry-" + onTop);
        PetWindow pet = OpenPet(folder, onTop);
        try
        {
            var work = SystemParameters.WorkArea;
            pet.Left = work.Right - pet.Width - 16;
            pet.Top = work.Bottom - pet.Height - 16;
            Pump(150);
            var start = DateTimeOffset.Now.AddMinutes(onTop ? 1104 : 1564).LocalDateTime;
            string expectedTime = onTop ? "18h 24m" : "1d 2h 4m";
            Require(SaveEvent(pet, new ReminderEvent
            {
                Title = "下次会议", LocalStart = start, LocalEnd = start.AddHours(1),
                Level = ReminderLevel.AtTime, LocalRemindAt = start
            }), "预置一条日程");
            Call(pet, "OpenSettings");
            Pump(150);
            var settings = Get(pet, "settingsDialog") as Window;
            Require(settings != null, "计时设置框已打开");
            Require(Descendants(settings).OfType<TextBlock>().Any(item => item.Text.Contains("下次会议（还有约 " + expectedTime + "）")),
                "设置框按实际天、小时和分钟显示下一条日程：" + expectedTime);
            Button button = Descendants(settings).OfType<Button>().FirstOrDefault(item => System.Windows.Automation.AutomationProperties.GetName(item) == "打开日程设置");
            Require(button != null, "计时设置框里有日程入口按钮");
            Require(button.ActualHeight >= 32, "日程入口按钮大小足够");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var dialog = Get(pet, "reminderDialog") as Window;
            Require(dialog != null && dialog.IsVisible, "按钮打开日程设置框");
            Point first = new Point(dialog.Left, dialog.Top);
            bool initiallyInFront = Above(dialog, settings);
            Pump(250);
            Console.WriteLine("日程窗口首次位置 {0}，稳定后 {1}；首次在计时框之前 {2}，稳定后 {3}",
                first, new Point(dialog.Left, dialog.Top), initiallyInFront, Above(dialog, settings));
            Require(initiallyInFront && Above(dialog, settings), "日程框自首次显示起就在计时框前面");
            Require((first - new Point(dialog.Left, dialog.Top)).Length <= 1.5, "日程框显示后不会跳到第二个位置");
            Require(!dialog.ShowInTaskbar && NativeTopmost(dialog) == onTop && NativeTopmost(settings) == onTop,
                "两个工具窗口与桌宠同层，日程框不新增任务栏入口");
            var timerBounds = Bounds(settings);
            Rect overlap = Rect.Intersect(timerBounds, Bounds(dialog));
            Require(overlap.IsEmpty || timerBounds.Width - overlap.Width >= 32 || timerBounds.Height - overlap.Height >= 32,
                "日程框在前时，计时框保留足够的可点击区域");
            ((TextBox)Get(dialog, "title")).Text = "切换窗口后保留草稿";
            for (int i = 0; i < 2; i++)
            {
                // Emulate a click within the test desktop without requesting the user's foreground desktop.
                SetActiveWindow(new WindowInteropHelper(settings).Handle); Pump(35);
                Require(Above(settings, dialog), "计时框激活时到日程框上方");
                if (i == 0) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else SetActiveWindow(new WindowInteropHelper(dialog).Handle);
                Pump(35);
                Require(Above(dialog, settings) && ReferenceEquals(dialog, Get(pet, "reminderDialog")),
                    "日程框重新激活时回到前面，复用原来的窗口");
            }
            Require(((TextBox)Get(dialog, "title")).Text == "切换窗口后保留草稿" && Bounds(settings) == timerBounds &&
                (first - new Point(dialog.Left, dialog.Top)).Length <= 1.5, "切换保留位置和正在编辑的内容");
            Require(dialog.Owner == pet, "日程设置框属于角色窗口");
            Require(dialog.WindowStartupLocation == WindowStartupLocation.Manual, "日程设置框按角色位置摆放");
            var anchor = (PetChatAnchor)CallResult(pet, "ChatAnchor");
            Require(anchor.WorkArea.Contains(new Rect(dialog.Left, dialog.Top, dialog.ActualWidth, dialog.ActualHeight)),
                "日程设置框在屏幕内");
            Require(Math.Abs(dialog.Left - (anchor.Body.Left - dialog.Width - 12)) < 60 ||
                Math.Abs(dialog.Left - (anchor.Body.Right + 12)) < 60, "日程设置框贴近角色身体");
            pet.Left = work.Left + work.Width / 2 - pet.Width / 2;
            pet.Top = work.Top + 300;
            Pump(120);
            double left = dialog.Left, top = dialog.Top;
            pet.Left += 40;
            pet.Top += 30;
            CheckRunner.Until(() => Math.Abs(dialog.Left - left - 40) < 8 && Math.Abs(dialog.Top - top - 30) < 8, "日程窗口未跟随角色");
            Require(Math.Abs(dialog.Left - left - 40) < 8 && Math.Abs(dialog.Top - top - 30) < 8,
                "日程设置框跟随角色移动");
            dialog.Close();
            Pump(120);
            Require(Get(pet, "reminderDialog") == null, "关闭后释放日程设置框");
            settings.Close();
            Console.WriteLine("PASS 计时设置入口、日程框贴近角色并跟随移动");
        }
        finally
        {
            pet.Close();
            Pump(80);
        }
    }

    private static bool SaveEvent(PetWindow pet, ReminderEvent evt)
    {
        object[] args = { evt, null };
        return (bool)typeof(PetWindow).GetMethod("SaveReminder", Flags).Invoke(pet, args);
    }

    private static string ReminderTextOf(PetWindow pet)
    {
        var bubble = Get(pet, "reminderBubble") as Window;
        if (bubble == null) return "";
        return string.Join(" | ", Descendants(bubble).OfType<TextBlock>().Select(item => item.Text));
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

    private static object CallResult(object target, string name, params object[] args)
    {
        return target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null)
            .Invoke(target, args);
    }

    private static void ClickSprite(PetWindow pet)
    {
        var sprite = (Image)Get(pet, "sprite");
        sprite.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        sprite.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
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
