using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class ChatCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
    static string root;
    static Application app;

    [STAThread]
    static int Main()
    {
        root = Path.Combine(output, "chat-check-" + DateTime.Now.ToString("yyyyMMddHHmmssfff"));
        Directory.CreateDirectory(root);
        app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            TestStorage();
            Await(TestHttp());
            Await(TestSession());
            TestUi();
            TestUnconfiguredEntry();
            Console.WriteLine("ALL CHAT CHECKS PASSED");
            app.Shutdown();
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }

    static ChatSettings Config()
    {
        return new ChatSettings { ServiceUrl = "http://127.0.0.1:12345/v1", Model = "local-fixture-model", ApiKey = "fixture-key-not-a-real-secret" };
    }

    static void TestStorage()
    {
        string folder = Path.Combine(root, "storage");
        var storage = new ChatStorage(folder);
        var settings = Config();
        settings.Persona += "\n可以开玩笑，但不要挖苦用户。";
        storage.SaveSettings(settings);
        storage.SaveDraft("尚未发送的中文草稿\n第二行");
        storage.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "你好", Assistant = "搭档，见到你真开心。", TimeUtc = DateTime.UtcNow.ToString("o") } });
        Require(!File.ReadAllText(Path.Combine(folder, "settings.json")).Contains(settings.ApiKey), "API key must not be saved in plaintext");
        Require(storage.LoadSettings().ApiKey == settings.ApiKey, "Windows user-bound encrypted key roundtrip");
        Require(storage.LoadSettings().Persona == settings.Persona, "Persona roundtrip");
        var legacy = Config(); legacy.Persona = ChatSettings.LegacyDefaultPersona;
        storage.SaveSettings(legacy);
        Require(storage.LoadSettings().Persona == ChatSettings.DefaultPersona, "Only the original default persona migrates to Sparxie");
        legacy.Persona += "我自定义的补充。";
        storage.SaveSettings(legacy);
        Require(storage.LoadSettings().Persona == legacy.Persona, "User-edited legacy persona stays unchanged");
        storage.SaveSettings(settings);
        Require(storage.LoadDraft().Contains("第二行") && storage.LoadHistory()[0].User == "你好", "Unicode history and draft persistence");
        settings.Persona += "\n保存修改后的性格。";
        storage.SaveSettings(settings);
        storage.SaveDraft("更新草稿");
        storage.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "第二条", Assistant = "更新后的回复" } });
        Require(storage.LoadSettings().Persona == settings.Persona && storage.LoadDraft() == "更新草稿" && storage.LoadHistory()[0].User == "第二条", "Repeated atomic file replacement persists new content");
        settings.ServiceUrl = "https://example.test/v1/";
        Require(settings.Endpoint(false).AbsoluteUri == "https://example.test/v1/chat/completions", "Base URL expansion");
        settings.ServiceUrl = "https://example.test/v1/chat/completions";
        Require(settings.Endpoint(false).AbsoluteUri == settings.ServiceUrl && settings.Endpoint(true).AbsoluteUri == "https://example.test/v1/models", "Full endpoint normalization");
        settings.ServiceUrl = "http://example.test/v1";
        try { settings.Endpoint(false); throw new Exception("Remote plaintext endpoint accepted"); } catch (ChatException) { }
        File.WriteAllText(Path.Combine(folder, "settings.json"), "not valid JSON");
        Require(storage.LoadSettings().Persona == ChatSettings.DefaultPersona && Directory.GetFiles(folder, "settings.json.unreadable-*").Length == 1, "Corrupt configuration preserved before fallback");
        Console.WriteLine("PASS encrypted credentials, Unicode settings/history/draft, endpoint normalization and corrupt-file preservation");
    }

    static async Task TestHttp()
    {
        Require((int)ServicePointManager.SecurityProtocol == 0, "HTTPS uses Windows system TLS defaults");
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        string received = null;
        Task serve = Task.Run(async delegate
        {
            using (TcpClient socket = await server.AcceptTcpClientAsync())
            using (NetworkStream stream = socket.GetStream())
            {
                var headerBytes = new List<byte>();
                var one = new byte[1];
                while (true)
                {
                    if (await stream.ReadAsync(one, 0, 1) == 0) throw new IOException("Unexpected EOF");
                    headerBytes.Add(one[0]);
                    int count = headerBytes.Count;
                    if (count >= 4 && headerBytes[count - 4] == 13 && headerBytes[count - 3] == 10 && headerBytes[count - 2] == 13 && headerBytes[count - 1] == 10) break;
                }
                string headers = Encoding.ASCII.GetString(headerBytes.ToArray());
                int length = int.Parse(headers.Split(new[] { "\r\n" }, StringSplitOptions.None).First(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
                byte[] body = new byte[length];
                for (int read = 0; read < length; ) read += await stream.ReadAsync(body, read, length - read);
                received = headers + Encoding.UTF8.GetString(body);
                byte[] result = Encoding.UTF8.GetBytes("{\"choices\":[{\"message\":{\"content\":\"搭档，连接成功。\"}}]}");
                byte[] responseHeader = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + result.Length + "\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(responseHeader, 0, responseHeader.Length);
                await stream.WriteAsync(result, 0, result.Length);
            }
        });
        try
        {
            using (var client = new ChatModelClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }))
            {
                var settings = Config(); settings.ServiceUrl = "http://127.0.0.1:" + port + "/v1";
                using (var cancellation = new CancellationTokenSource(5000))
                {
                    var history = new[] { new ChatTurn { User = "昨天的话题", Assistant = "明天继续", TimeUtc = "2026-11-21T09:00:00Z" } };
                    var messages = ChatContext.Build(settings, history, "你好", new DateTimeOffset(2026, 11, 22, 9, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc);
                    string reply = await client.ReplyAsync(settings, messages, cancellation.Token);
                    Require(reply == "搭档，连接成功。", "Real loopback HTTP response");
                }
                await serve;
                Require(received.Contains("POST /v1/chat/completions") && received.Contains("Bearer fixture-key-not-a-real-secret") && received.Contains("搭档") && received.Contains("local-fixture-model"), "HTTP route, auth and context payload");
                Require(received.Contains("2026-11-22") && received.Contains("2026-11-21") && received.Contains("上一轮回复在昨天"), "Current and historical dates reach the actual HTTP request");
            }
        }
        finally { server.Stop(); }
        using (var handler = new FixtureHandler())
        using (var client = new ChatModelClient(handler))
        {
            handler.Response = "{\"data\":[{\"id\":\"model-b\"},{\"id\":\"model-a\"}]}";
            var models = await client.ModelsAsync(Config(), CancellationToken.None);
            Require(models.Count == 2 && models[0] == "model-a" && handler.Url.EndsWith("/models"), "Model-list retrieval");
            handler.Status = HttpStatusCode.Unauthorized;
            try { await client.ReplyAsync(Config(), new[] { new ChatMessage("user", "test") }, CancellationToken.None); throw new Exception("Expected auth failure"); }
            catch (ChatException e) { Require(e.Message.Contains("401") && !e.Message.Contains(Config().ApiKey), "Safe auth error"); }
            handler.Status = HttpStatusCode.OK; handler.Response = "<html>wrong endpoint</html>";
            try { await client.ReplyAsync(Config(), new[] { new ChatMessage("user", "test") }, CancellationToken.None); throw new Exception("Expected format failure"); } catch (ChatException) { }
            handler.Delay = true;
            using (var cancellation = new CancellationTokenSource(30))
            {
                try { await client.ReplyAsync(Config(), new[] { new ChatMessage("user", "test") }, cancellation.Token); throw new Exception("Expected cancellation"); }
                catch (OperationCanceledException) { }
            }
        }
        Console.WriteLine("PASS real loopback Chat Completions request; model list, auth/format failures and HTTP cancellation");
    }

    static async Task TestSession()
    {
        var storage = new ChatStorage(Path.Combine(root, "session"));
        storage.SaveSettings(Config());
        var fake = new ControlledModel();
        var session = new ChatSession(storage, fake);
        session.Draft = "你好";
        Task first = session.SendAsync(session.Draft);
        Require(session.Busy && fake.Calls.Count == 1, "Waiting state");
        await session.SendAsync("重复发送");
        Require(fake.Calls.Count == 1, "Duplicate send prevented");
        fake.Calls[0].SetResult("搭档，好久不见！");
        await first;
        Require(session.History.Count == 1 && session.State == ChatState.Replied && storage.LoadHistory().Count == 1, "Successful pair is persisted once");
        Task old = session.SendAsync("旧问题");
        session.Stop();
        Require(session.State == ChatState.Cancelled && session.Draft == "旧问题", "Stop preserves input");
        Task newer = session.SendAsync("新问题");
        fake.Calls[1].SetResult("迟到的旧回复"); await old;
        Require(session.Busy && session.History.Count == 1, "Late cancelled reply ignored while new request runs");
        fake.Calls[2].SetResult("这是新回复"); await newer;
        Require(session.Reply == "这是新回复" && session.History.Count == 2, "New request wins");
        Require(fake.Messages[2][0].role == "system" && fake.Messages[2][0].content.Contains("搭档") && fake.Messages[2].Count == 4 && fake.Messages[2][3].content == "新问题", "Persona plus completed history plus current input");
        Task fail = session.SendAsync("保留这段输入");
        fake.Calls[3].SetException(new ChatException("模拟网络失败")); await fail;
        Require(session.State == ChatState.Error && session.Draft == "保留这段输入" && session.History.Count == 2, "Failure preserves draft and does not invent assistant history");
        Task retry = session.SendAsync(session.LastInput); fake.Calls[4].SetResult("重试成功"); await retry;
        Require(session.History.Count == 3, "Retry does not duplicate failed turn");
        var huge = new List<ChatTurn> { new ChatTurn { User = "older", Assistant = new string('x', 20000) }, new ChatTurn { User = "recent", Assistant = "small" } };
        var context = ChatContext.Build(Config(), huge, "current", DateTimeOffset.UtcNow, TimeZoneInfo.Local);
        Require(context.Count == 4 && context[1].content == "recent", "Context budget keeps newest whole pairs");
        var noMemory = Config(); noMemory.HistoryRounds = 0;
        Require(ChatContext.Build(noMemory, huge, "current", DateTimeOffset.UtcNow, TimeZoneInfo.Local).Count == 2, "Zero-history setting");
        session.Dispose();
        Console.WriteLine("PASS state transitions, duplicate prevention, cancel/late-reply race, retry, persona/history assembly and context budget");
    }

    static void TestUi()
    {
        Console.WriteLine("UI: creating test pet");
        string prefs = Path.Combine(root, "pet.txt");
        File.WriteAllLines(prefs, new[] { "False", "False", "portrait-original", "0", "100", "False" });
        var pet = new PetWindow(prefs); pet.Show(); Pump(50);
        Console.WriteLine("UI: creating session and controller");
        var storage = new ChatStorage(Path.Combine(root, "ui")); var config = Config(); config.AutoHideSeconds = 1; storage.SaveSettings(config);
        var fake = new ControlledModel(); var session = new ChatSession(storage, fake);
        Func<PetChatAnchor> anchor = delegate { return (PetChatAnchor)CallResult(pet, "ChatAnchor"); };
        var controller = new ChatController(pet, anchor, session, new ControlledModel());
        typeof(PetWindow).GetField("chat", Flags).SetValue(pet, controller);
        Console.WriteLine("UI: opening input bubble");
        controller.Open();
        Console.WriteLine("UI: input bubble opened");
        Pump(60);
        var bubble = (ChatBubbleWindow)Get(controller, "bubble");
        Require(bubble.IsVisible && bubble.Kind == ChatBubbleKind.Input && !bubble.ShowInTaskbar, "Input bubble, no taskbar");
        Call(controller, "SwitchToFull"); Pump(40);
        var emptyFull = (ChatWindow)Get(controller, "full");
        Require(emptyFull.IsVisible && session.History.Count == 0 &&
            ((Panel)Get(emptyFull, "messages")).Children.Count == 1,
            "First full conversation opens with an empty-history hint");
        session.SaveSettings(config); Pump(20);
        Require(emptyFull.IsVisible, "Empty conversation can refresh before its first message");
        Call(controller, "SwitchToBubble"); Pump(30);
        var input = (TextBox)Get(bubble, "input");
        Require(input.Template.FindName("Zero", input) == null, "Chat input must not inherit numeric zero watermark");
        input.Text = "我忙了一天，有点累。"; Pump(30);
        SaveImage(bubble, "chat-input.png");
        Task request = session.SendAsync(input.Text); Pump(60);
        Require(bubble.Kind == ChatBubbleKind.Thinking, "Thinking bubble while waiting");
        SaveImage(bubble, "chat-thinking.png");
        fake.Calls[0].SetResult("搭档，今天辛苦啦。先喝口水，休息两分钟，我陪你慢慢来。\n要不要先挑一件最轻松的小事？");
        Await(request); Pump(40);
        Require(bubble.Kind == ChatBubbleKind.Reply, "Reply replaces thinking bubble");
        Require(((TextBlock)Get(bubble, "title")).Text == "火花说", "Character label is Sparxie");
        SaveImage(bubble, "chat-reply.png");
        var reply = (TextBox)Get(bubble, "reply"); reply.Select(0, 2);
        Pump(1250);
        Require(bubble.IsVisible, "Selected reply pauses auto hide"); reply.Select(0, 0);
        Pump(1250);
        Require(!bubble.IsVisible, "Reply auto hides after interval");
        controller.Open(); Pump(20); input = (TextBox)Get(bubble, "input"); input.Text = "计时结束也要保留这段草稿。";
        double font = input.FontSize;
        foreach (int percent in new[] { 20, 120 })
        {
            Call(pet, "SetScalePercent", percent); Pump(50);
            Require(input.FontSize == font && Math.Abs(bubble.Width - 350) < 1, "Bubble stays readable independently of pet scale");
        }
        var work = anchor().WorkArea;
        foreach (Point position in new[] { work.TopLeft, new Point(work.Right - pet.Width, work.Top), new Point(work.Left, work.Bottom - pet.Height), new Point(work.Right - pet.Width, work.Bottom - pet.Height) })
        {
            pet.Left = position.X; pet.Top = position.Y; Pump(50);
            Require(bubble.Left >= work.Left && bubble.Top >= work.Top && bubble.Left + bubble.ActualWidth <= work.Right + 1 && bubble.Top + bubble.ActualHeight <= work.Bottom + 1, "Bubble stays within current monitor");
        }
        Call(pet, "StartCountdown", TimeSpan.FromSeconds(1)); Pump(1300);
        Require((bool)Get(pet, "alerting") && pet.Topmost && !bubble.IsVisible, "Timer alert takes visual priority");
        Require(session.Draft.Contains("草稿"), "Timer alert retains draft");
        Call(pet, "StopAlert"); Pump(40);
        Require(bubble.IsVisible && bubble.Kind == ChatBubbleKind.Input && ((TextBox)Get(bubble, "input")).Text.Contains("草稿"), "Draft returns after acknowledging timer");
        Call(controller, "SwitchToFull"); Pump(40);
        var full = (ChatWindow)Get(controller, "full");
        Require(full.IsVisible && !bubble.IsVisible && session.History.Count == 1, "Full view shares conversation");
        SaveImage(full, "chat-full.png");
        Call(controller, "SwitchToBubble"); Pump(30);
        controller.OpenSettings(); Pump(40);
        var settings = (ChatSettingsWindow)Get(controller, "settings");
        SaveImage(settings, "chat-settings.png");
        var persona = (TextBox)Get(settings, "persona"); persona.Text = "自定义人设：温和，称呼用户为搭档。";
        Call(settings, "Save"); Pump(40);
        Require(session.Settings.Persona.StartsWith("自定义人设"), "Settings UI saves persona: " + ((TextBlock)Get(settings, "status")).Text);
        controller.Open(); Pump(20);
        request = session.SendAsync("关闭后不要重新弹出来"); Pump(20);
        Call(pet, "OpenSettings"); Pump(30);
        var timerSettings = (TimerDialog)Get(pet, "settingsDialog");
        Require(timerSettings.IsVisible && !bubble.IsVisible && session.Busy, "Switching to timer conceals thinking without cancelling its request");
        fake.Calls[1].SetResult("后台已收到，但不重新弹出。"); Await(request); Pump(30);
        Require(!bubble.IsVisible && timerSettings.IsVisible && session.History.Count == 2, "Late successful reply stays hidden while timer settings are open");
        Call(pet, "OpenChat", false); Pump(20);
        Require(Get(pet, "settingsDialog") == null && bubble.IsVisible, "Reopening chat closes settings after a background reply");
        controller.Open(); Pump(20); bubble.Close(); Pump(20);
        controller.Open(); Pump(20);
        Require(((ChatBubbleWindow)Get(controller, "bubble")).IsVisible, "Native bubble close can be reopened");
        controller.OpenSettings(); Pump(20);
        pet.Close(); Pump(30);
        Require(app.Windows.Count == 0, "Closing pet cleans chat windows");
        Console.WriteLine("PASS rendered settings/input/thinking/reply/full UI; expiry pause, placement/scale, timer priority, draft/history persistence and clean close");
    }

    static void TestUnconfiguredEntry()
    {
        string folder = Path.Combine(root, "unconfigured"); Directory.CreateDirectory(folder);
        var pet = new PetWindow(Path.Combine(folder, "pet.txt")); pet.Show(); Pump(30);
        Call(pet, "OpenChat", false); Pump(30);
        var controller = (ChatController)Get(pet, "chat");
        var session = (ChatSession)Get(controller, "session");
        Await(session.SendAsync("还没有设置模型")); Pump(20);
        var bubble = (ChatBubbleWindow)Get(controller, "bubble");
        Require(session.State == ChatState.Error && bubble.Kind == ChatBubbleKind.Error && session.Draft == "还没有设置模型", "Unconfigured first use guides user and preserves input");
        Call(pet, "OpenChat", true); Pump(30);
        Require(((ChatSettingsWindow)Get(controller, "settings")).IsVisible, "Production menu entry opens configuration");
        pet.Close(); Pump(30);
        Require(app.Windows.Count == 0, "Pet exit closes configuration without reopening bubbles");
        Console.WriteLine("PASS production menu entry without credentials, missing-configuration guidance and shutdown with settings open");
    }

    sealed class ControlledModel : IChatModelClient
    {
        internal readonly List<TaskCompletionSource<string>> Calls = new List<TaskCompletionSource<string>>();
        internal readonly List<IList<ChatMessage>> Messages = new List<IList<ChatMessage>>();
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        { var task = new TaskCompletionSource<string>(); Calls.Add(task); Messages.Add(messages); return task.Task; }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation) { return Task.FromResult<IList<string>>(new[] { "fixture-model" }); }
        public void Dispose() { }
    }
    sealed class FixtureHandler : HttpMessageHandler
    {
        internal string Response, Url; internal bool Delay; internal HttpStatusCode Status = HttpStatusCode.OK;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Url = request.RequestUri.AbsoluteUri;
            if (Delay) await Task.Delay(10000, cancellation);
            return new HttpResponseMessage(Status) { Content = new StringContent(Response ?? "{}") };
        }
    }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static object CallResult(object target, string name, params object[] args)
    { return target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Call(object target, string name, params object[] args) { CallResult(target, name, args); }
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    static void Await(Task task)
    {
        var clock = Stopwatch.StartNew(); while (!task.IsCompleted && clock.ElapsedMilliseconds < 15000) Pump(10);
        if (!task.IsCompleted) throw new TimeoutException("Test task timeout");
        task.GetAwaiter().GetResult();
    }
    static void Pump(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame); Thread.Sleep(5);
        } while (clock.ElapsedMilliseconds < milliseconds);
    }
    static void SaveImage(Window window, string name)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2), (int)Math.Ceiling(window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
}
