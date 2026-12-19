using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

/// <summary>
/// P6 检查：聊天用固定句式提起临近日程，不申请模型请求；
/// 同一事件只提一次；关闭开关后回到普通话题开场。
/// </summary>
internal static class ReminderChatCheck
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Run();
            app.Shutdown();
            Console.WriteLine("All reminder chat checks passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            app.Shutdown();
            return 1;
        }
    }

    private static void Run()
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(root);
        string prefs = Path.Combine(root, "pet.txt");
        var storage = new ChatStorage(Path.Combine(root, "Chat"));
        var settings = new ChatSettings();
        settings.ServiceUrl = "http://127.0.0.1:9/v1";
        settings.Model = "fixture-model";
        settings.Proactive.Enabled = true;
        settings.Proactive.IntervalMinutes = 45;
        settings.Proactive.Topics = new[] { "life" };
        settings.ReminderTopics = true;
        storage.SaveSettings(settings);

        var pet = new PetWindow(prefs);
        pet.ShowActivated = false;
        pet.Show();
        Pump(120);
        try
        {
            var fake = new ControlledModel();
            var clock = new DateTimeOffset(new DateTime(2026, 6, 14, 11, 50, 0));
            var session = new ChatSession(storage, fake, delegate { return clock; });
            Func<PetChatAnchor> anchor = delegate { return (PetChatAnchor)CallResult(pet, "ChatAnchor"); };
            var controller = new ChatController(pet, anchor, session, new ControlledModel(), delegate { return ProactiveAvailability.Ready; },
                pet.ReminderHint, claimHint: pet.ClaimReminderHint, hintCurrent: pet.ReminderHintCurrent);
            controller.FollowReminder = (owner,hint) => pet.OpenReminderFollowUp(owner,hint,null);
            typeof(PetWindow).GetField("chat", Flags).SetValue(pet, controller);

            // 1) 临近日程 → 固定句式开场，不调用模型。
            DateTime firstStart = AddEvent(pet, "整理实验记录", 20);
            Require(pet.ReminderHint(true, false) != null,
                "临近事件能被聊天接口读到");
            clock = clock.AddMinutes(46);
            Await(controller.CheckProactiveAsync());
            Pump(30);
            var bubble = (ChatBubbleWindow)Get(controller, "bubble");
            string opening = (string)Get(controller, "opening");
            Require(bubble != null && bubble.IsVisible && bubble.Kind == ChatBubbleKind.Opening, "临近日程弹出邀请气泡");
            Require(opening != null && opening.Contains("整理实验记录") && opening.Contains(firstStart.ToString("H:mm")),
                "邀请使用本地固定句式并带事件信息");
            Require(fake.Calls.Count == 0, "固定句式不申请模型请求");
            Follow(bubble,dialog => {
                Require(Get(dialog,"outcome") == null && ((TextBox)Get(dialog,"editor")).Text.Contains("整理实验记录"),
                    "临近邀请不提前补记");
                ClickButton(dialog,"关闭");
            });
            Require(session.History.Count == 0 && session.Memory.Notes.Count == 0 && !session.HasDraft &&
                fake.Calls.Count == 0 && bubble.IsVisible,"取消不改变日程、聊天和记忆");

            ClickButton(bubble, "聊两句");
            Pump(40);
            Require(session.History.Count == 1 && session.History[0].IsOpening, "接受邀请后写入一条开场");
            Follow(bubble,dialog => {
                Require(((ComboBox)Get(dialog,"destination")).SelectedIndex == 0,"接受后可在聊天气泡跟进");
            });
            var localTurns = storage.LoadHistory();
            Require(localTurns.Single().LocalOnlyOpening && !ChatContext.Build(settings, localTurns, "最近怎么样？", clock, TimeZoneInfo.Local)
                .Any(m => m.content.Contains("整理实验记录")), "未授权的日程开场可回看，重读后也不随普通聊天发出");

            // 2) 同一事件不会重复用固定句式开场。
            Call(controller, "Dismiss");
            Pump(20);
            clock = clock.AddMinutes(46);
            Task again = controller.CheckProactiveAsync();
            CheckRunner.Until(() => fake.Calls.Count > 0 || again.IsCompleted, "普通话题请求未发出");
            Require((string)Get(controller, "opening") == null, "同一事件不会重复用固定句式开场");
            Require(fake.Calls.Count == 1, "重复间隔内改走普通话题");
            fake.Calls[0].SetResult("搭档，最近生活里有什么趣事吗？");
            Await(again);
            Pump(30);

            // 3) 关闭开关后回到普通话题开场，不再带日程信息。
            var current = session.Settings;
            current.ReminderTopics = false;
            session.SaveSettings(current);
            Call(controller, "Dismiss");
            Pump(20);
            AddEvent(pet, "第二件安排", 15);
            clock = clock.AddMinutes(95); // 上一个开场被收起后按 2 个间隔推迟
            int before = fake.Calls.Count;
            Task fallback = controller.CheckProactiveAsync();
            CheckRunner.Until(() => fake.Calls.Count > before || fallback.IsCompleted, "普通开场请求未发出");
            Require(fake.Calls.Count == before + 1, "关闭开关后改走模型话题开场");
            // 使用不同开场，避免与上一条完全重复而被普通搭话去重机制拦截。
            fake.Calls[before].SetResult("搭档，今天有没有发现值得分享的小事？");
            Await(fallback);
            Pump(30);
            string text = (string)Get(controller, "opening");
            Require(text != null && !text.Contains("第二件安排"), "关闭开关后不再带日程信息");
            Console.WriteLine("PASS 聊天提醒开场：固定句式、不耗额度、同事件只提一次、开关可关");
            Call(controller, "Dismiss");
            settings = session.Settings;
            settings.ReminderTopics = true;
            settings.ReminderHistoryTopics = true;
            settings.ReminderModelGreetings = true;
            settings.Proactive.Topics = new string[0];
            settings.Proactive.DailyLimit = 10;
            settings.Proactive.QuietStartHour = settings.Proactive.QuietEndHour;
            session.SaveSettings(settings);
            var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
            var second = events.Single(e => e.Title == "第二件安排");
            second.AllowModelGreeting = true;
            clock = clock.AddMinutes(95);
            before = fake.Calls.Count;
            Task pending = controller.CheckProactiveAsync();
            CheckRunner.Until(() => fake.Calls.Count > before || pending.IsCompleted, "日程开场请求未发出");
            Require(fake.Calls.Count == before + 1 && fake.LastFacts.Contains(second.Title) && !fake.LastFacts.Contains("整理实验记录"), "按事件授权仅发送当前日程");
            ReminderSchedule.Acknowledge(second, DateTimeOffset.Now);
            fake.Calls[before].SetResult("迟到的问候");
            Await(pending);
            Require(Get(controller, "opening") == null, "用户确认之后丢弃迟到的模型问候");

            var store = (ReminderStore)Get(pet, "reminderStore");
            var yesterday = DateTime.Today.AddDays(-1).AddHours(10);
            var past = new ReminderEvent { Title = "昨日日程", LocalStart = yesterday, LocalEnd = yesterday.AddHours(1),
                LocalRemindAt = yesterday, Muted = true, AllowModelGreeting = true };
            var finished = past.Clone();
            finished.Id = Guid.NewGuid().ToString("N");
            finished.Status = ReminderStatus.Done;
            events.Add(past);
            events.Add(finished);
            Require(store.ArchiveEnded(events, null, DateTimeOffset.Now, TimeZoneInfo.Local), "昨日事件归档");
            var historical = pet.ReminderHint(false, true);
            Require(historical != null && historical.EventId == past.Id, "只回访昨天结束且结果未确认的日程");
            session.SetReminderOpeningsEnabled(false);
            clock = clock.AddMinutes(95);
            before = fake.Calls.Count;
            Await(controller.CheckProactiveAsync());
            Require(fake.Calls.Count == before && Get(controller, "opening") == null, "会话可单独停止日程邀请");
            session.SetReminderOpeningsEnabled(true);
            clock = clock.AddMinutes(95);
            pending = controller.CheckProactiveAsync();
            CheckRunner.Until(() => fake.Calls.Count > before || pending.IsCompleted, "日程开场请求未发出");
            Require(fake.Calls.Count == before + 1, "历史日程进入受限额的模型请求");
            fake.Calls[before].SetException(new ChatException("模拟断线"));
            Await(pending);
            Require((string)Get(controller, "opening") == historical.Greeting, "回访失败回到本地文案");
            int turns = session.History.Count;
            ClickButton(bubble, "聊两句");
            Require(session.History.Count == turns + 1 && session.History.Last().Assistant == historical.Greeting, "接受才写入所选会话");
            Require(session.History.Last().LocalOnlyOpening,"模型问候不会自动变为后续聊天授权");
            int calls = fake.Calls.Count;
            controller.ResumeInMode(true);
            var full = (Window)Get(controller,"full");
            ClickButton(full,"会话设置");
            ClickButton(full,"编辑用户画像");
            var options = Get(full,"conversationOptions");
            var habitDraft = (TextBox)Get(options,"habits");
            habitDraft.Text = "尚未保存的习惯";
            session.Draft = "先前草稿";
            Follow(full,dialog => {
                var outcome = (ComboBox)Get(dialog,"outcome");
                var editor = (TextBox)Get(dialog,"editor");
                var destination = (ComboBox)Get(dialog,"destination");
                outcome.SelectedIndex = 1;
                ClickButton(dialog,"更新历史");
                Require(editor.Text.Contains("已完成") && dialog.ResultChanged &&
                    store.ReadHistory().Single(row => row.Event.Id == past.Id).Outcome == "已完成","回访结果写回当次");
                destination.SelectedIndex = 1;
                var grant = (CheckBox)Get(dialog,"authorize");
                Require(grant.IsChecked != true,"角色记忆默认不授权");
                editor.Text = "每周五复盘实验进度";
                Capture(dialog,"follow-memory");
                ClickButton(dialog,"保存角色记忆");
                Require(session.Memory.Notes.Single().Text == editor.Text && !session.Memory.Notes.Single().IsEnabled(session.CurrentConversation.Id),
                    "未勾选只存本角色");
                grant.IsChecked = true;
                ClickButton(dialog,"保存并授权");
                Require(session.Memory.Notes.Single().IsEnabled(session.CurrentConversation.Id),"复用同一条记忆并授权");
                destination.SelectedIndex = 2;
                Require(editor.Text.Length == 0 && !grant.IsVisible,"画像不自动带入日程和授权");
                editor.Text = "习惯在周五下午整理本周的实验记录";
                Capture(dialog,"follow-profile");
                ClickButton(dialog,"追加到全局画像");
                Require(session.UserProfile.Habits == editor.Text,"主动补充用户画像");
                destination.SelectedIndex = 1;
                Require(editor.Text == "每周五复盘实验进度" && grant.IsChecked != true,"切换目标保留草稿并复位授权");
                destination.SelectedIndex = 0;
                Require(editor.Text.Contains("已完成"),"回到独立聊天草稿");
                ClickButton(dialog,"加入草稿");
            });
            Require(session.Draft.StartsWith("先前草稿") && session.Draft.Contains(past.Title) &&
                ((TextBox)Get(full,"input")).Text == session.Draft && fake.Calls.Count == calls &&
                session.History.Count == turns + 1 && !((Button)Get(full,"reminderFollowUp")).IsVisible,
                "追加草稿不自动发送，已回应的邀请移除");
            Require(habitDraft.Text.Contains("尚未保存的习惯") && habitDraft.Text.EndsWith(session.UserProfile.Habits) &&
                !session.UserProfile.Habits.Contains("尚未保存"),"合并已打开的画像编辑框且不代保存其他草稿");
            ClickButton(full,"保存用户画像");
            Require(session.UserProfile.Habits.Contains("尚未保存") && session.UserProfile.Habits.Contains("周五下午"),
                "编辑器再次保存不丢跟进资料");
            Call(pet,"OpenReminders");
            var reminders = (Window)Get(pet,"reminderDialog");
            ClickButton(reminders,"历史日程");
            var side = (Window)Get(reminders,"allWindow");
            var expanded = LogicalDescendants(side).OfType<Expander>().First();
            expanded.IsExpanded = true;
            Follow(expanded,dialog => {
                Require(((ComboBox)Get(dialog,"outcome")).SelectedIndex == 1,"手动进入已完成历史");
            });
            side.Close();
            reminders.Close();
            Console.WriteLine("PASS 真实气泡和完整聊天跟进、历史补记、记忆、画像、草稿与取消");
            var reopened = new ReminderStore(Path.GetDirectoryName(prefs));
            var reloaded = reopened.Load();
            Require(reopened.FindChatHint(reloaded, DateTimeOffset.Now, TimeZoneInfo.Local, true, true) == null,
                "新实例共享临近和历史的消费记录");
            Console.WriteLine("PASS 历史回访、会话许可、单事件授权、迟到丢弃、模型失败回退与重启去重");
        }
        finally
        {
            pet.Close();
            Pump(60);
        }
    }

    /// <summary>用真实时钟加几分钟，保证 PetWindow 的实时判断也能读到。</summary>
    private static DateTime AddEvent(PetWindow pet, string title, int minutesAhead)
    {
        var events = (List<ReminderEvent>)Get(pet, "reminderEvents");
        DateTime start = DateTime.Now.AddMinutes(minutesAhead);
        events.Add(new ReminderEvent
        {
            Title = title,
            LocalStart = start,
            LocalEnd = start.AddHours(1),
            Level = ReminderLevel.AtTime,
            LocalRemindAt = start,
            Status = ReminderStatus.Pending
        });
        return start;
    }

    private static void Follow(DependencyObject source, Action<ReminderFollowUpWindow> test)
    {
        Exception failure = null;
        bool visited = false;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
            Window modal = null;
            try
            {
                modal = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.IsVisible && w.Title == "日程跟进");
                var dialog = modal as ReminderFollowUpWindow;
                Require(dialog != null,"跟进窗口已打开");
                visited = true;
                test(dialog);
            }
            catch (Exception ex) { failure = ex; }
            finally { if (modal != null && modal.IsVisible) modal.Close(); }
        }));
        ClickButton(source,"日程跟进");
        if (failure != null) throw failure;
        Require(visited,"已进入跟进窗口");
    }

    private static void Capture(Window window, string name)
    {
        window.UpdateLayout();
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2),
            (int)Math.Ceiling(window.ActualHeight * 2),192,192,System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(window);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name + ".png"))) encoder.Save(file);
    }

    private sealed class ControlledModel : IChatModelClient
    {
        internal readonly List<TaskCompletionSource<string>> Calls = new List<TaskCompletionSource<string>>();
        internal string LastFacts;
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        {
            var task = new TaskCompletionSource<string>();
            LastFacts = messages.Last().content;
            Calls.Add(task);
            return task.Task;
        }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation)
        {
            return Task.FromResult<IList<string>>(new[] { "fixture-model" });
        }
        public void Dispose() { }
    }

    private static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    private static object CallResult(object target, string name, params object[] args)
    { return target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    private static void Call(object target, string name, params object[] args) { CallResult(target, name, args); }
    private static void ClickButton(DependencyObject root, string label)
    {
        var button = LogicalDescendants(root).OfType<Button>().Single(item => Equals(item.Content, label));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (DependencyObject descendant in LogicalDescendants(child)) yield return descendant;
        }
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAILED: " + message);
    }
    private static void Await(Task task)
    {
        var clock = Stopwatch.StartNew();
        while (!task.IsCompleted && clock.ElapsedMilliseconds < 15000) Pump(10);
        if (!task.IsCompleted) throw new TimeoutException("Test task timeout");
        task.GetAwaiter().GetResult();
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
