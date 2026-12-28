using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

// Explicit ProbeSource only: sends at most five synthetic requests to the configured model.
internal static class ChatLiveCheck
{
    private const string Favorite = "雾港17";
    private const string Project = "北岸42";
    private const string Recall = "你记不记得我以前的偏好？请说出最珍视的那件物品名称。";
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int failures;

    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            Await(Run());
            Console.WriteLine(failures == 0 ? "ALL LIVE CHAT CHECKS PASSED" : "LIVE CHAT CHECK FAILURES: " + failures);
            return failures == 0 ? 0 : 1;
        }
        catch (ChatException error) { Console.Error.WriteLine(error.Message); return 1; }
        finally { app.Shutdown(); }
    }

    private static async Task Run()
    {
        string production = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPetTimer", "Chat");
        var configured = new ChatStorage(production).LoadSettings();
        configured.Validate(true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "synthetic-chat-live");
        var shared = new ChatStorage(folder);
        var storage = ChatCharacter.Sparxie.OpenStorage(folder);
        var settings = new ChatSettings { ServiceUrl = configured.ServiceUrl, Model = configured.Model, ApiKey = configured.ApiKey,
            HistoryRounds = 20, TimeoutSeconds = Math.Max(configured.TimeoutSeconds, 60), StreamReplies = configured.StreamReplies };
        shared.SaveSettings(settings);
        var clock = new DateTimeOffset(DateTime.Today.AddHours(7).AddMinutes(45));
        var turns = new List<ChatTurn>();
        for (int i = 0; i < 1200; i++)
        {
            string user = i == 0 ? "我最喜欢收藏蓝色搪瓷徽章，那枚最珍贵的名字是" + Favorite + "。" :
                i == 1 ? "这次实验的验证计划代号定为" + Project + "，以后用这个代号。" : "今天记录测试轮次 " + i + "。";
            turns.Add(new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = user, Assistant = "收到，继续。",
                UserTimeUtc = clock.AddMinutes(i - 1400).ToString("o"), TimeUtc = clock.AddMinutes(i - 1400).AddSeconds(1).ToString("o") });
        }
        storage.SaveHistory(turns);

        using (var analysis = new ChatSession(storage, new ChatModelClient(), delegate { return clock; }, sharedStorage: shared))
        {
            Check(await analysis.AnalyzeMemoryAsync(), "Real provider analyzes the first batch");
            Check(analysis.MemoryAnalysis.AnalyzedKeys.Count == 24 && analysis.ApprovedMemorySummary == null, "24-turn summary is saved but requires approval");
            string draft = analysis.MemoryAnalysis.Draft ?? "";
            Check(draft.Contains(Favorite) && draft.Contains(Project), "Real summary retains two early facts");
            var candidate = analysis.Memory.Candidates.FirstOrDefault(item => item.Text.Contains(Favorite) && !item.Resolved);
            Check(candidate != null, "Real model produces a sourced preference candidate");
            if (candidate != null) analysis.Memory.ResolveCandidate(candidate.Id, candidate.Text, true);
            else analysis.Memory.Add("用户收藏蓝色搪瓷徽章，最珍贵的一枚叫" + Favorite + "。", "default");
        }

        var model = new ObservedModel();
        using (var session = new ChatSession(storage, model, delegate { return clock; }, sharedStorage: shared))
        {
            Check(session.History.Count == 1200 && session.Memory.Notes.Count == 1, "History and confirmed preference survive reopening");
            Check(session.ApprovedMemorySummary == null, "Unapproved summary remains inactive after reopening");
            bool selected = session.Memory.ForRequest("default", Recall).Any(note => note.Contains(Favorite));
            Check(selected, "Indirect personal-memory question retrieves the early preference");
            await session.SendAsync(Recall);
            Check(session.State == ChatState.Replied && session.Reply.Contains(Favorite), "Real model recalls the favorite from 1200 turns ago");
            Console.WriteLine("Recall response: " + session.Reply);
            Check(model.LastMessages != null && model.LastMessages[0].content.Contains(Favorite), "Confirmed memory enters the actual model request");
            session.SaveApprovedSummary(session.MemoryAnalysis.Draft);
            await session.SendAsync("早期约定的验证计划代号是什么？只回答代号。");
            Check(session.State == ChatState.Replied && session.Reply.Contains(Project), "Real model uses the approved summary to recall the early project");
            Console.WriteLine("Summary response: " + session.Reply);
            Check(model.LastMessages != null && model.LastMessages[0].content.Contains(Project), "Approved summary enters the actual model request");
            // Separate conversation must not inherit the original confirmed memory or summary implicitly.
            session.CreateConversation();
            Check(session.Memory.ForRequest(session.CurrentConversation.Id, Recall).Count == 0 && session.ApprovedMemorySummary == null,
                "A new conversation has independent memory authorization and summary");
            session.SwitchConversation("default");
            Check(session.ApprovedMemorySummary != null, "Switching back restores the approved summary");

            var proactive = session.Settings.Snapshot();
            proactive.Proactive.Enabled = true;
            proactive.Proactive.PersonalizedOpenings = true;
            proactive.Proactive.IntervalMinutes = 5;
            proactive.Proactive.DailyLimit = 2;
            proactive.Proactive.QuietStartHour = 23;
            proactive.Proactive.QuietEndHour = 8;
            proactive.Proactive.Topics = new[] { "study", "gossip" };
            session.SaveSettings(proactive);
            session.SaveUserProfile(new ChatUserProfile { Interests = "科研、实验、科技" });
            var pet = new Window { Title = "Isolated live chat probe", Width = 100, Height = 160, ShowActivated = false, Left = 100, Top = 100 };
            pet.Show();
            using (var controller = new ChatController(pet, () => new PetChatAnchor { Body = new Rect(100, 100, 100, 160),
                Head = new Point(150, 130), WorkArea = SystemParameters.WorkArea }, session, new ChatModelClient(), () => ProactiveAvailability.Ready))
            {
                int before = model.Calls;
                clock = clock.AddMinutes(5);
                await controller.CheckProactiveAsync();
                Check(model.Calls == before, "Quiet hours suppress actual provider requests");
                clock = clock.AddMinutes(15);
                await controller.CheckProactiveAsync();
                var bubble = (ChatBubbleWindow)typeof(ChatController).GetField("bubble", Flags).GetValue(controller);
                string opening = (string)typeof(ChatController).GetField("opening", Flags).GetValue(controller);
                Check(model.Calls == before + 1 && bubble != null && bubble.IsVisible && bubble.Kind == ChatBubbleKind.Opening &&
                    !string.IsNullOrWhiteSpace(opening), "Real research opening reaches the non-activating desktop bubble");
                Console.WriteLine("Study opening: " + (opening ?? "<none>"));
                if (opening != null && bubble != null)
                {
                    int historyCount = session.History.Count;
                    Click(bubble, "聊两句");
                    Check(session.History.Count == historyCount + 1 && session.History.Last().IsOpening, "Accepting the actual opener persists it once");
                    controller.Conceal();
                }
                clock = clock.AddMinutes(5);
                await controller.CheckProactiveAsync();
                string second = (string)typeof(ChatController).GetField("opening", Flags).GetValue(controller);
                Check(model.Calls == before + 2 && !string.IsNullOrWhiteSpace(second) && model.LastMessages[1].content.Contains("八卦") && second != opening,
                    "Actual second opening rotates to gossip instead of repeating research");
                Console.WriteLine("Gossip opening: " + (second ?? "<none>"));
                if (second != null)
                {
                    bubble = (ChatBubbleWindow)typeof(ChatController).GetField("bubble", Flags).GetValue(controller);
                    int historyCount = session.History.Count;
                    Click(bubble, "少聊此类");
                    Check(session.History.Count == historyCount, "Rejected opener does not enter the conversation");
                }
                clock = clock.AddMinutes(15);
                await controller.CheckProactiveAsync();
                Check(model.Calls == before + 2, "Daily cap prevents a third proactive request");
            }
            pet.Close();
        }
    }

    private static void Check(bool valid, string name)
    {
        if (!valid) failures++;
        Console.WriteLine((valid ? "PASS " : "FAIL ") + name);
    }

    private static void Click(DependencyObject root, string content)
    {
        var button = Descendants(root).OfType<Button>().FirstOrDefault(item => Equals(item.Content, content));
        if (button == null) throw new InvalidOperationException("Missing button in isolated chat probe: " + content);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var item in Descendants(child)) yield return item;
        }
    }

    private static void Await(Task task)
    {
        var deadline = DateTime.UtcNow.AddMinutes(12);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
        if (!task.IsCompleted) throw new TimeoutException("Live chat probe timed out.");
        task.GetAwaiter().GetResult();
    }

    private sealed class ObservedModel : IStreamingChatModelClient
    {
        private readonly ChatModelClient client = new ChatModelClient();
        internal int Calls { get; private set; }
        internal IList<ChatMessage> LastMessages { get; private set; }
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken token)
        {
            Calls++; LastMessages = messages;
            return client.ReplyAsync(settings, messages, token);
        }
        public Task<string> ReplyStreamingAsync(ChatSettings settings, IList<ChatMessage> messages, Action<string> partial, CancellationToken token)
        {
            Calls++; LastMessages = messages;
            return client.ReplyStreamingAsync(settings, messages, partial, token);
        }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken token) { return client.ModelsAsync(settings, token); }
        public void Dispose() { client.Dispose(); }
    }
}
