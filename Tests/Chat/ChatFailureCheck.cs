using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class ChatFailureCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
    static PetWindow pet;
    static ChatController controller;
    static ChatSession session;
    static ChatBubbleWindow bubble;
    static ThoughtBubbleView thought;
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { HttpFailures(); SourceSwitchWhileFailed(false); SourceSwitchWhileFailed(true); Timeout(); app.Shutdown(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static ChatStorage Setup(IChatModelClient model, int timeout, bool localSource = false, bool fullWindow = false)
    {
        string folder = Path.Combine(output, "failure-check-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        string prefs = Path.Combine(folder, "prefs.txt");
        File.WriteAllLines(prefs, new[] { "False", "False", "portrait-original", "0", "100", "False", "0", "False" });
        pet = new PetWindow(prefs); pet.Show(); Pump(40);
        var storage = new ChatStorage(Path.Combine(folder, "chat"));
        var config = new ChatSettings { ServiceUrl = "http://127.0.0.1:12345/v1", ApiKey = "not-a-real-key", Model = "fixture", TimeoutSeconds = timeout, AutoHideSeconds = 1,
            FullWindow = fullWindow, UseLocalModel = localSource };
        if (localSource)
        {
            config.ServiceUrl = "https://provider.example/v1";
            config.LocalModel = new ChatLocalModelSettings { ServiceUrl = "http://127.0.0.1:12345/v1", Model = "local-fixture", TimeoutSeconds = timeout };
        }
        storage.SaveSettings(config);
        session = new ChatSession(storage, model);
        controller = new ChatController(pet, delegate { return (PetChatAnchor)Call(pet, "ChatAnchor"); }, session, new StalledModel());
        typeof(PetWindow).GetField("chat", Flags).SetValue(pet, controller);
        controller.Open(); Pump(20);
        bubble = (ChatBubbleWindow)Get(controller, "bubble");
        thought = bubble == null ? null : (ThoughtBubbleView)Get(bubble, "thought");
        return storage;
    }
    static void HttpFailures()
    {
        var handler = new Handler(); Setup(new ChatModelClient(handler), 10);
        foreach (int status in new[] { 0, 401, 403, 404, 429, 503, 200, 201 })
        {
            handler.Status = status; controller.Open();
            Await(session.SendAsync("失败时保留这条消息。"), 3000); Pump(30);
            CheckFailure();
            string summary = status == 0 ? "连接不上模型" : status == 401 || status == 403 ? "密钥或权限有误" :
                status == 404 ? "地址或模型有误" : status == 429 ? "请求受限或额度不足" : status == 503 ? "模型服务暂不可用" :
                status == 200 ? "回复格式有误" : "未收到有效回复";
            Require(session.ErrorSummary == summary && ((TextBlock)Get(thought, "hint")).Text == summary, "Short reason distinguishes failure cause");
            Require(session.Draft == "失败时保留这条消息。" && session.History.Count == 0, "Failure preserves input without adding fake replies to history");
            Require((string)thought.ToolTip == session.Error && !session.Error.Contains("not-a-real-key"), "Safe detailed reason remains available on hover");
        }
        Save("thought-failed.png"); Pump(1300);
        Require(bubble.IsVisible && bubble.Kind == ChatBubbleKind.Error, "Error is not auto-hidden by reply expiry");
        handler.Status = 202;
        Click("重试"); CheckRunner.Until(() => !session.Busy, "Retry did not complete");
        Require(session.State == ChatState.Replied && session.History.Count == 1 && bubble.Kind == ChatBubbleKind.Reply, "Retry recovers using the original message exactly once");
        handler.Status = 401; controller.Open(); Await(session.SendAsync("隐藏这次错误。"), 3000); Pump(20);
        Click("×"); Pump(20); Require(!bubble.IsVisible, "Error cloud can be dismissed");
        controller.Open(); var config = session.Settings.Snapshot(); config.Model = ""; session.SaveSettings(config);
        Await(session.SendAsync("尚未配置模型。"), 3000); Pump(20); CheckFailure();
        Require(session.ErrorSummary == "请检查输入或设置", "Configuration failure uses the same cloud without a network request");
        pet.Close(); Pump(20);
        Console.WriteLine("PASS network/auth/address/rate-limit/server/format/empty/config failures, cloud details, persistent error, retry and input/history preservation");
    }

    static void SourceSwitchWhileFailed(bool fullWindow)
    {
        var transport = new SourceSwitchHandler();
        var storage = Setup(new ChatModelClient(transport), 10, localSource: true, fullWindow: fullWindow);
        Window view = fullWindow ? (Window)Get(controller, "full") : bubble;
        const string initial = "本机发送失败的合成草稿";
        const string confirmed = "编辑后确认发送的新来源合成输入";
        try
        {
            ((TextBox)Get(view, "input")).Text = initial;
            RaiseClick(VisibleButton(view, "发送"));
            CheckRunner.Until(() => session.State == ChatState.Error, "Missing local failure");
            var staleRetry = VisibleButton(view, fullWindow ? "重试上一条" : "重试");
            Require(view.IsVisible && session.Draft == initial && storage.LoadDraft() == initial && session.History.Count == 0 &&
                transport.Destinations.Count == 1 && transport.Destinations[0].IsLoopback, "The visible failure holds the original local draft");
            if (fullWindow) RaiseClick(VisibleButton(view, "聊天设置"));
            else
            {
                var menu = ((FrameworkElement)Get(pet, "sprite")).ContextMenu;
                menu.IsOpen = true;
                Pump(25);
                CheckRunner.ClickMenu(menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "聊天设置…")));
            }
            CheckRunner.Until(() => Get(controller, "settings") != null, "Settings did not open through the chat UI");
            var settings = (ChatSettingsWindow)Get(controller, "settings");
            var source = (ComboBox)Get(settings, "modelSource");
            Require(settings.IsVisible && source.SelectedIndex == 1 && view.IsVisible && staleRetry.IsVisible,
                "Settings open while the original failure stays visible");
            source.SelectedIndex = 0;
            Require(session.Settings.UseLocalModel && staleRetry.IsVisible, "Changing the selection alone does not apply the source");
            RaiseClick(VisibleButton(settings, "保存设置"));
            CheckRunner.Until(() => !settings.IsVisible && session.State == ChatState.Ready, "Saving the new source did not leave the failure state");
            Require(settings.Saved && !session.Settings.UseLocalModel && !storage.LoadSettings().UseLocalModel && view.IsVisible && !staleRetry.IsVisible &&
                (fullWindow ? ((TextBlock)Get(view, "status")).Text.Length == 0 : bubble.Kind == ChatBubbleKind.Input && !thought.IsVisible),
                "The open view agrees with the saved source and hides the old failure and retry");

            // Exercise the actual old control even if it had a click queued before the transition.
            RaiseClick(staleRetry);
            Pump(25);
            Require(transport.Destinations.Count == 1 && session.History.Count == 0 && session.Draft == initial && storage.LoadDraft() == initial,
                "The obsolete WPF retry handler cannot send the old draft to the new endpoint");

            var composer = (TextBox)Get(view, "input");
            Require(composer.IsVisible && composer.IsEnabled && !composer.IsReadOnly && composer.Text == initial,
                "The original draft is immediately visible and editable in the same open view");
            composer.Focus();
            composer.Text = confirmed;
            Require(session.Draft == confirmed && transport.Destinations.Count == 1, "Editing the restored WPF input does not send a request");
            RaiseClick(VisibleButton(view, "发送"));
            CheckRunner.Until(() => session.State == ChatState.Replied, "The new explicit send did not complete");
            Require(transport.Destinations.Count == 2 && transport.Destinations[1].Host == "provider.example" &&
                transport.LastBody.Contains(confirmed) && !transport.LastBody.Contains(initial) && storage.LoadHistory().Single().User == confirmed,
                "Only the explicitly sent edited draft reaches the configured endpoint and becomes a single history turn");
            Console.WriteLine("PASS {0} source switch through WPF settings: old retry hidden and inert, original draft remains editable, only explicit new send reaches the new endpoint",
                fullWindow ? "full chat" : "failure bubble");
        }
        finally { pet.Close(); Pump(20); }
    }
    static void Timeout()
    {
        // Deliberately ignore cancellation to reproduce a transport which hangs.
        var stalled = new StalledModel(); Setup(stalled, 25);
        Task pending = session.SendAsync("连接卡住也不能永远等待。"); Pump(30);
        string initial = thought.Caption;
        Require(Find(thought).OfType<Button>().Count(b => b.IsVisible) == 1 &&
            !Find(thought).OfType<Button>().Any(b => (string)b.Content == "停止" || (string)b.Content == "设置"), "Pending cloud has close only");
        Save("thought-clean.png");
        var wait = Stopwatch.StartNew();
        CheckRunner.Until(() => thought.Caption == "这次有点慢…" || !session.Busy, "Slow notice missing", 23000);
        Require(session.WaitElapsed.TotalSeconds >= 20 && session.Busy && thought.Caption == "这次有点慢…" && ((TextBlock)Get(thought, "hint")).Text.Contains("等待"),
            "A slow request gets an honest waiting hint after 20 seconds, not a false failure");
        Save("thought-slow.png");
        // A hide/show or settings refresh must not reset the request's elapsed time.
        controller.OpenSettings(); Pump(30); ((Window)Get(controller, "settings")).Close(); Pump(30);
        Require(thought.Caption == "这次有点慢…", "Refresh preserves slow warning");
        Console.WriteLine("PASS real 20-second waiting notice, one close control and stable warning on refresh");
        Await(pending, 6500); Pump(30); CheckFailure();
        Require(wait.Elapsed.TotalSeconds >= 24 && wait.Elapsed.TotalSeconds < 28 && session.ErrorSummary == "等待回复超时",
            "Configured deadline ends the UI wait despite ignored cancellation");
        Require(stalled.Calls.Count == 1 && !stalled.Calls[0].Task.IsCompleted && stalled.Tokens[0].IsCancellationRequested,
            "Transport is cancelled but not awaited indefinitely");
        Save("thought-timeout.png");
        Click("重试"); CheckRunner.Until(() => stalled.Calls.Count > 1, "Retry did not reach transport");
        Require(session.Busy && thought.Caption != "这次有点慢…" && thought.Caption != "呃呃呃~宕机了", "Retry begins a fresh thought with a fresh wait clock");
        stalled.Calls[0].SetResult("迟到的旧回复"); Pump(30);
        Require(session.Busy && session.History.Count == 0, "Late timed-out result cannot replace a retry");
        stalled.Calls[1].SetResult("重试成功"); CheckRunner.Until(() => !session.Busy, "Retry did not complete");
        Require(session.State == ChatState.Replied && session.Reply == "重试成功" && session.History.Count == 1, "Fresh reply wins");
        controller.Open(); Task late = session.SendAsync("关闭后不要重新弹框。"); Pump(20); Click("×");
        stalled.Calls[2].SetException(new ChatException("模拟连接失败", "连接不上模型")); Await(late, 3000); Pump(30);
        Require(!bubble.IsVisible && session.State == ChatState.Error, "Late error respects explicit dismissal");
        controller.Open(); Task stop = session.SendAsync("主动取消并保留输入。"); Pump(20); session.Stop(); Await(stop, 1000); Pump(20);
        Require(session.State == ChatState.Cancelled && bubble.Kind == ChatBubbleKind.Input, "Explicit cancellation is not reported as a crash");
        stalled.Calls[3].SetException(new InvalidOperationException("late fault is observed")); Pump(30);
        controller.Open(); Task duringAlert = session.SendAsync("提醒期间失败。"); Pump(20);
        Call(pet, "StartCountdown", TimeSpan.FromHours(4));
        typeof(PetWindow).GetField("deadline", Flags).SetValue(pet, DateTimeOffset.UtcNow.AddSeconds(-1));
        Call(pet, "UpdateCountdown"); Pump(30);
        stalled.Calls[4].SetException(new ChatException("模拟服务异常", "模型服务暂不可用")); Await(duringAlert, 3000); Pump(20);
        Require(!bubble.IsVisible, "Failure does not cover a timer alert");
        Call(pet, "StopAlert"); Pump(40); CheckFailure();
        Require(!bubble.Topmost, "Failure cloud restores with pet's bottom preference");
        pet.Close(); Pump(20);
        Require(!((DispatcherTimer)Get(bubble, "animation")).IsEnabled, "Closed/failed cloud leaves no animation timer");
        Console.WriteLine("PASS hard timeout, cancellation signal, ignored late result/fault, fresh retry, dismissed failure, timer priority and cleanup");
    }
    static void CheckFailure()
    {
        Require(session.State == ChatState.Error && bubble.Kind == ChatBubbleKind.Error && thought.IsVisible &&
            !((Border)Get(bubble, "normalSurface")).IsVisible, "Failure remains in the cloud");
        Require(thought.Caption == "呃呃呃~宕机了" && ((TextBlock)Get(thought, "dots")).Text == "(×﹏×)", "Playful failure wording and face");
        Require(!((DispatcherTimer)Get(bubble, "animation")).IsEnabled, "Failure stops the thinking animation");
        Require(Find(thought).OfType<Button>().Where(b => b.IsVisible).Select(b => (string)b.Content).OrderBy(s => s).SequenceEqual(new[] { "×", "重试" }.OrderBy(s => s)), "Failure offers close/retry, without stop/settings");
        var anchor = (PetChatAnchor)Call(pet, "ChatAnchor");
        var head = new Rect(anchor.Body.Left, anchor.Body.Top, anchor.Body.Width, anchor.Head.Y - anchor.Body.Top + anchor.Body.Height * .18);
        Require(!new Rect(bubble.Left, bubble.Top, bubble.ActualWidth, bubble.ActualHeight).IntersectsWith(head), "Failure cloud also avoids the head");
    }
    sealed class Handler : HttpMessageHandler
    {
        internal int Status;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            if (Status == 0) { var failed = new TaskCompletionSource<HttpResponseMessage>(); failed.SetException(new HttpRequestException("simulated offline")); return failed.Task; }
            string body = Status == 200 ? "not-json" : Status == 201 ? "{\"choices\":[{\"message\":{\"content\":\"\"}}]}" :
                "{\"choices\":[{\"message\":{\"content\":\"重试成功\"}}]}";
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)Status) { Content = new StringContent(body) });
        }
    }
    sealed class SourceSwitchHandler : HttpMessageHandler
    {
        internal readonly List<Uri> Destinations = new List<Uri>();
        internal string LastBody;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Destinations.Add(request.RequestUri);
            LastBody = await request.Content.ReadAsStringAsync();
            if (request.RequestUri.IsLoopback) throw new HttpRequestException("Synthetic local failure");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"合成回复\"}}]}") };
        }
    }
    sealed class StalledModel : IChatModelClient
    {
        internal readonly List<TaskCompletionSource<string>> Calls = new List<TaskCompletionSource<string>>();
        internal readonly List<CancellationToken> Tokens = new List<CancellationToken>();
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        { var call = new TaskCompletionSource<string>(); Calls.Add(call); Tokens.Add(cancellation); return call.Task; }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation) { return Task.FromResult<IList<string>>(new[] { "fixture" }); }
        public void Dispose() { }
    }
    static void Save(string name)
    {
        var image = new RenderTargetBitmap((int)Math.Ceiling(bubble.ActualWidth * 2), (int)Math.Ceiling(bubble.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        image.Render(bubble); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
    static void Click(string label) { Find(thought).OfType<Button>().Single(b => (string)b.Content == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
    static Button VisibleButton(DependencyObject root, string label) { return Find(root).OfType<Button>().Single(button => button.IsVisible && Equals(button.Content, label)); }
    static void RaiseClick(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
    static IEnumerable<DependencyObject> Find(DependencyObject root)
    { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var next in Find(child)) yield return next; } }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static object Call(object target, string name, params object[] args)
    { return target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    static void Await(Task task, int milliseconds)
    { var watch = Stopwatch.StartNew(); while (!task.IsCompleted && watch.ElapsedMilliseconds < milliseconds) Pump(5); Require(task.IsCompleted, "Request completes within the test deadline"); task.GetAwaiter().GetResult(); }
    static void Pump(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        do { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame); Thread.Sleep(2); } while (watch.ElapsedMilliseconds < milliseconds);
    }
}
