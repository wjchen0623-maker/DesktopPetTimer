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
            Func<ReminderChatHint> hint = delegate
            {
                return (ReminderChatHint)typeof(PetWindow).GetMethod("ReminderHint", Flags).Invoke(pet, null);
            };
            var controller = new ChatController(pet, anchor, session, new ControlledModel(), delegate { return ProactiveAvailability.Ready; }, hint);
            typeof(PetWindow).GetField("chat", Flags).SetValue(pet, controller);

            // 1) 临近日程 → 固定句式开场，不调用模型。
            DateTime firstStart = AddEvent(pet, "整理实验记录", 20);
            Require((ReminderChatHint)typeof(PetWindow).GetMethod("ReminderHint", Flags).Invoke(pet, null) != null,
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

            ClickButton(bubble, "聊两句");
            Pump(40);
            Require(session.History.Count == 1 && session.History[0].IsOpening, "接受邀请后写入一条开场");

            // 2) 同一事件不会重复用固定句式开场。
            Call(controller, "Dismiss");
            Pump(20);
            clock = clock.AddMinutes(46);
            Task again = controller.CheckProactiveAsync();
            Pump(80);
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
            Pump(80);
            Require(fake.Calls.Count == before + 1, "关闭开关后改走模型话题开场");
            fake.Calls[before].SetResult("搭档，最近生活里有什么趣事吗？");
            Await(fallback);
            Pump(30);
            string text = (string)Get(controller, "opening");
            Require(text != null && !text.Contains("第二件安排"), "关闭开关后不再带日程信息");
            Console.WriteLine("PASS 聊天提醒开场：固定句式、不耗额度、同事件只提一次、开关可关");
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

    private sealed class ControlledModel : IChatModelClient
    {
        internal readonly List<TaskCompletionSource<string>> Calls = new List<TaskCompletionSource<string>>();
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        {
            var task = new TaskCompletionSource<string>();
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
