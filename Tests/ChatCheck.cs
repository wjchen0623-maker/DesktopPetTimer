using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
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
            Await(TestModelSources());
            Await(TestHttp());
            Await(TestSession());
            Await(TestConversations());
            Await(TestConversationPersonas());
            Await(TestUserProfile());
            TestSparxieStorageMigration();
            Await(TestSharedPreferences());
            Await(TestCharacterChatStorage());
            Await(TestRoleDefaultPersonas());
            Await(TestTopicLibrary());
            Await(TestTopicFeeds());
            Await(TestSharedMemory());
            Await(TestLongHistoryMemory());
            TestRetrievedMemory();
            TestLargeMemoryRetrieval();
            TestMemoryOrganization();
            TestAutomaticMemoryLearning();
            TestMemoryRevisions();
            Await(TestMemoryAnalysis());
            Await(TestProfileLearning());
            TestProfileRevisions();
            Await(TestRevisionContext());
            TestPersonalizedTopics();
            TestAdaptiveHabits();
            TestKnowledgeTransfer();
            Await(TestAutomaticKnowledgeExchange());
            Await(TestGroupAndStreaming());
            Await(TestWebOutbox());
            Await(TestLocalOutboxStreamRetry());
            Require(ChatHistoryWindow.Matches(new ChatTurn { User = "科研项目", Assistant = "收到", TimeUtc = DateTimeOffset.Now.ToString("o") }, "科研", DateTime.Today),
                "History search matches keyword and local day");
            Await(TestStickers());
            Await(TestBackup());
            Await(TestFolderSync());
            Await(Task.Run((Action)TestWebDav));
            TestProactiveChat();
            TestModelSourceUi();
            TestUi();
            TestCharacterChatUi();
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
        Require(storage.LoadSettings().AutoHideSeconds == 0, "New users keep replies visible by default");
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
        var received = new string[3];
        Task serve = Task.Run(async delegate
        {
            for (int request = 0; request < received.Length; request++)
            {
                using (TcpClient socket = await server.AcceptTcpClientAsync())
                using (NetworkStream stream = socket.GetStream())
                {
                    received[request] = await ReadHttpFixtureRequest(stream);
                    string status = request == 0 ? "200 OK" : "302 Found\r\nLocation: http://127.0.0.1:" + port + "/unexpected-redirect";
                    byte[] result = request == 0 ? Encoding.UTF8.GetBytes("{\"choices\":[{\"message\":{\"content\":\"搭档，连接成功。\"}}]}") : new byte[0];
                    byte[] responseHeader = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + result.Length + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(responseHeader, 0, responseHeader.Length);
                    await stream.WriteAsync(result, 0, result.Length);
                }
            }
        });
        try
        {
            using (var client = new ChatModelClient())
            {
                var settings = Config();
                settings.UseLocalModel = true;
                settings.LocalModel = new ChatLocalModelSettings { ServiceUrl = "http://127.0.0.1:" + port + "/v1", Model = "offline-fixture" };
                using (var cancellation = new CancellationTokenSource(5000))
                {
                    var history = new[] { new ChatTurn { User = "昨天的话题", Assistant = "明天继续", TimeUtc = "2026-11-21T09:00:00Z" } };
                    var messages = ChatContext.Build(settings, history, "你好", new DateTimeOffset(2026, 11, 22, 9, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc);
                    string reply = await client.ReplyAsync(settings, messages, cancellation.Token);
                    Require(reply == "搭档，连接成功。", "Real loopback HTTP response");
                    try { await client.ModelsAsync(settings, cancellation.Token); throw new Exception("Model-list redirect was accepted"); }
                    catch (ChatException error) { Require(error.Message.Contains("302"), "The local model-list client rejects redirects"); }
                    try { await client.ReplyStreamingAsync(settings, messages, null, cancellation.Token); throw new Exception("Streaming redirect was accepted"); }
                    catch (ChatException error) { Require(error.Message.Contains("302"), "The local streaming client rejects redirects"); }
                }
                await serve;
                Require(received[0].Contains("POST /v1/chat/completions") && received[0].Contains("搭档") && received[0].Contains("offline-fixture"),
                    "Local model receives conversation context and the selected local model name");
                Require(received[1].Contains("GET /v1/models") && received[2].Contains("POST /v1/chat/completions") &&
                    received.All(request => request.IndexOf("Authorization:", StringComparison.OrdinalIgnoreCase) < 0 &&
                        !request.Contains("fixture-key-not-a-real-secret") && !request.Contains("/unexpected-redirect")),
                    "Local reply, model list and streaming never attach third-party credentials or follow a redirect");
                Require(received[0].Contains("2026-11-22") && received[0].Contains("2026-11-21") && received[0].Contains("上一轮回复在昨天"), "Current and historical dates reach the actual HTTP request");
            }
        }
        finally { server.Stop(); }
        using (var handler = new FixtureHandler())
        using (var client = new ChatModelClient(handler))
        {
            handler.Response = "{\"data\":[{\"id\":\"model-b\"},{\"id\":\"model-a\"}]}";
            var models = await client.ModelsAsync(Config(), CancellationToken.None);
            Require(models.Count == 2 && models[0] == "model-a" && handler.Url.EndsWith("/models") &&
                handler.Authorization == "Bearer " + Config().ApiKey, "Third-party model-list retrieval keeps its own credential");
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
        Console.WriteLine("PASS real loopback reply; model-list and SSE redirects, credential isolation, auth/format failures and HTTP cancellation");
    }

    static async Task<string> ReadHttpFixtureRequest(NetworkStream stream)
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
        string lengthHeader = headers.Split(new[] { "\r\n" }, StringSplitOptions.None).FirstOrDefault(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        var body = new byte[lengthHeader == null ? 0 : int.Parse(lengthHeader.Split(':')[1])];
        for (int read = 0; read < body.Length; )
        {
            int bytes = await stream.ReadAsync(body, read, body.Length - read);
            if (bytes == 0) throw new IOException("Unexpected EOF");
            read += bytes;
        }
        return headers + Encoding.UTF8.GetString(body);
    }

    static async Task TestModelSources()
    {
        string folder = Path.Combine(root, "model-sources");
        var storage = new ChatStorage(folder);
        storage.Write("settings.json", "{\"ServiceUrl\":\"http://localhost:12345/v1\",\"Model\":\"legacy-local\",\"TimeoutSeconds\":82,\"StreamReplies\":true}");
        var legacy = storage.LoadSettings();
        Require(legacy.UseLocalModel && legacy.ActiveModel == "legacy-local" && legacy.ActiveTimeout == 82 && legacy.ActiveStreaming &&
            legacy.Endpoint(false).Host == "localhost" && legacy.ApiKey == "", "Legacy keyless loopback settings migrate to the local source");
        var remote = Config();
        storage.SaveSettings(remote);
        var retained = storage.LoadSettings();
        Require(!retained.UseLocalModel && retained.ActiveModel == remote.Model && retained.ApiKey == remote.ApiKey,
            "Legacy authenticated loopback remains usable with the third-party profile");
        remote.ServiceUrl = "https://provider.example/v1";
        storage.SaveSettings(remote);
        retained = storage.LoadSettings();
        Require(!retained.UseLocalModel && retained.Endpoint(false).Host == "provider.example" && retained.ApiKey == remote.ApiKey,
            "Legacy HTTPS configuration keeps the original source and credential");

        var local = retained.Snapshot();
        local.LocalModel = legacy.LocalModel;
        local.UseLocalModel = true;
        var fake = new ControlledModel();
        var role = new ChatCharacter("model-check", "合成角色");
        using (var session = new ChatSession(role.OpenStorage(folder), fake, character: role, sharedStorage: storage))
        {
            Task old = session.SendAsync("切换前未完成的消息");
            Require(session.Busy && fake.Calls.Count == 1, "Third-party request pending before switching");
            session.SaveSettings(local);
            await old;
            fake.Calls[0].SetResult("应被忽略的旧来源回复");
            Require(session.State == ChatState.Cancelled && session.Draft == "切换前未完成的消息" && session.History.Count == 0,
                "Switch cancels the pending request and preserves its draft, ignoring the late result");
            Task next = session.SendAsync("本机模型收到的消息");
            Require(fake.Calls.Count == 2 && fake.Connections[1].UseLocalModel && fake.Connections[1].ApiKey == "",
                "Next request exclusively uses the selected local configuration");
            fake.Calls[1].SetResult("本机回复");
            await next;
            Require(session.History.Single().Assistant == "本机回复", "Only the new source's reply is committed to the conversation");
        }
        var other = new ChatCharacter("other-model-check", "合成角色乙");
        var otherStorage = other.OpenStorage(folder);
        var recovery = new ControlledModel();
        using (var restarted = new ChatSession(otherStorage, recovery, character: other, sharedStorage: storage))
        {
            Require(restarted.Settings.UseLocalModel && restarted.Settings.ActiveModel == "legacy-local" && restarted.History.Count == 0,
                "Source persists across restart and roles share configuration without sharing history");
            const string unsent = "只留在本机的合成草稿";
            Task failure = restarted.SendAsync(unsent);
            Require(recovery.Calls.Count == 1 && recovery.Connections[0].UseLocalModel, "The original request selects the local source");
            recovery.Calls[0].SetException(new ChatException("模拟本机流式连接失败"));
            await failure;
            Require(restarted.State == ChatState.Error && otherStorage.LoadDraft() == unsent, "The failed request is eligible for retry and holds its draft");
            var switched = restarted.Settings.Snapshot(); switched.UseLocalModel = false;
            restarted.SaveSettings(switched);
            Require(restarted.Settings.ApiKey == remote.ApiKey && restarted.Settings.ServiceUrl == remote.ServiceUrl &&
                restarted.Settings.LocalModel.TimeoutSeconds == 82 && restarted.Settings.LocalModel.StreamReplies,
                "Switching back restores credentials and preserves the independent local request preferences");
            Task staleRetry = restarted.RetryAsync();
            Require(recovery.Calls.Count == 1, "The original local retry must not dispatch to the newly selected third-party endpoint");
            await staleRetry;
            Require(restarted.Draft == unsent && otherStorage.LoadDraft() == unsent && restarted.History.Count == 0,
                "Changing provider keeps the unsent local draft without creating a completed turn");
            const string explicitInput = "合成测试：明确发送给新来源";
            Task sent = restarted.SendAsync(explicitInput);
            Require(recovery.Calls.Count == 2 && !recovery.Connections[1].UseLocalModel && recovery.Messages[1].Last().content == explicitInput &&
                recovery.Messages[1].All(message => !message.content.Contains(unsent)), "Only a new explicit send reaches the selected third-party endpoint");
            recovery.Calls[1].SetResult("新来源测试回复");
            await sent;
            Require(otherStorage.LoadHistory().Single().User == explicitInput, "Only the explicit send is persisted");
        }
        Require(!File.ReadAllText(Path.Combine(folder, "settings.json")).Contains(remote.ApiKey), "No plaintext credential in the two-source file");
        using (var handler = new FixtureHandler())
        using (var client = new ChatModelClient(handler))
        {
            local.LocalModel.ServiceUrl = "https://provider.example/v1";
            try { await client.ModelsAsync(local, CancellationToken.None); throw new Exception("Local source accepted a remote address"); }
            catch (ChatException) { Require(handler.Url == null, "Local source rejects remote addresses before transmission"); }
            local.LocalModel.ServiceUrl = "http://[::1]:12345/v1";
            handler.Status = HttpStatusCode.ServiceUnavailable;
            try { await client.ReplyAsync(local, new[] { new ChatMessage("user", "test") }, CancellationToken.None); throw new Exception("Expected local failure"); }
            catch (ChatException error)
            {
                Uri request;
                Require(handler.Requests == 1 && Uri.TryCreate(handler.Url, UriKind.Absolute, out request) &&
                    request.HostNameType == UriHostNameType.IPv6 && request.IsLoopback && request.Port == 12345 && handler.Authorization == null,
                    "Local failure never contacts the third-party source and omits authorization: " + error.Message);
            }
        }
        Console.WriteLine("PASS two model profiles, legacy migration, role isolation and restart, cancellation, local-only requests, no fallback and no stale retry across providers");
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

    static void TestModelSourceUi()
    {
        var storage = new ChatStorage(Path.Combine(root, "model-source-ui"));
        var config = Config(); config.ServiceUrl = "https://provider.example/v1";
        storage.SaveSettings(config);
        using (var model = new ControlledModel { PendingModels = new TaskCompletionSource<IList<string>>() })
        using (var session = new ChatSession(storage, new ControlledModel()))
        {
            var window = new ChatSettingsWindow(session, model);
            window.Show(); Pump(25);
            try
            {
                var source = (ComboBox)Get(window, "modelSource");
                var address = (TextBox)Get(window, "address");
                var name = (TextBox)Get(window, "modelName");
                var key = (PasswordBox)Get(window, "key");
                var timeout = (TextBox)Get(window, "timeout");
                var stream = (CheckBox)Get(window, "streamReplies");
                var models = (ComboBox)Get(window, "availableModels");
                var scroll = LogicalDescendants(window).OfType<ScrollViewer>().Single(view => Equals(view.Tag, ChatSettingsPage.Connection));
                Require(key.IsVisible && source.SelectedIndex == 0 && scroll.ScrollableHeight == 0, "Default third-party layout fits the model settings page");
                address.Text = "https://provider.example/edited";
                ClickButton(window, "获取模型列表"); Pump(15);
                source.SelectedIndex = 1; Pump(25);
                model.PendingModels.SetResult(new[] { "outdated-cloud-model" }); Pump(25);
                Require(!key.IsVisible && key.Password == "" && address.Text == "" && !models.IsVisible && scroll.ScrollableHeight == 0,
                    "Local layout fits without showing remote key or an obsolete model-list result");
                window.Height = 544;
                models.Visibility = Visibility.Visible;
                var status = (TextBlock)Get(window, "status");
                status.Text = "已获取模型，请从列表中选择。";
                Pump(25);
                Require(scroll.ScrollableHeight == 0 && !key.IsVisible, "Local layout fits the model list and status at compact height");
                window.Height = 570;
                models.Visibility = Visibility.Collapsed;
                address.Text = "https://provider.example/v1";
                ClickButton(window, "保存设置"); Pump(15);
                Require(window.IsVisible && status.Text.Contains("回环"), "Local mode refuses a remote endpoint in the editor");
                address.Text = "http://127.0.0.1:12345/v1";
                name.Text = "offline-ui";
                timeout.Text = "78";
                stream.IsChecked = true;
                source.SelectedIndex = 0; Pump(25);
                Require(key.IsVisible && key.Password == config.ApiKey && address.Text.EndsWith("/edited") && timeout.Text == "60" && stream.IsChecked == false,
                    "Third-party editor restores its own unsaved edits and preferences");
                source.SelectedIndex = 1; Pump(25);
                Require(name.Text == "offline-ui" && timeout.Text == "78" && stream.IsChecked == true, "Local editor preserves its own unsaved preferences");
                ClickButton(window, "保存设置"); Pump(25);
                var reopened = storage.LoadSettings();
                Require(window.Saved && !window.IsVisible && reopened.UseLocalModel && reopened.ActiveModel == "offline-ui" &&
                    reopened.ServiceUrl.EndsWith("/edited") && reopened.ThirdPartyApiKey == config.ApiKey,
                    "Editor saves both profiles and restores the selected source");
            }
            finally { if (window.IsVisible) window.Close(); }
        }
        Console.WriteLine("PASS model settings UI source switch, isolated edits, invalid address, stale model list and saved selection");
    }

    static async Task TestConversations()
    {
        string folder = Path.Combine(root, "conversations");
        var storage = new ChatStorage(folder);
        storage.SaveSettings(Config());
        storage.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "只属于旧对话的问题", Assistant = "旧对话的回复" } });
        storage.SaveDraft("旧草稿");
        var fake = new ControlledModel();
        string newId;
        using (var session = new ChatSession(storage, fake))
        {
            Require(session.CurrentConversation.Id == ChatStorage.DefaultConversationId && session.History.Count == 1 && session.Draft == "旧草稿",
                "The original on-disk conversation becomes the default without migration");
            session.Draft = "刚编辑的旧对话草稿";
            session.CreateConversation();
            newId = session.CurrentConversation.Id;
            Require(newId != ChatStorage.DefaultConversationId && session.History.Count == 0 && session.Draft == "",
                "A newly created conversation starts with an empty transcript and draft");
            session.RenameConversation("实验记录");
            Task request = session.SendAsync("新对话的问题");
            Require(fake.Messages[0].Count == 2 && fake.Messages[0][1].content == "新对话的问题",
                "The first request in another conversation carries no old turns");
            fake.Calls[0].SetResult("新对话的回复");
            await request;
            Task pending = session.SendAsync("切换前还在等的消息");
            session.SwitchConversation(ChatStorage.DefaultConversationId);
            Require(session.State == ChatState.Ready && session.History[0].Assistant == "旧对话的回复" && session.Draft == "刚编辑的旧对话草稿",
                "Switching restores the selected history and draft while ending the previous request");
            fake.Calls[1].SetResult("属于上一对话的迟到回复");
            await pending;
            Require(session.History.Count == 1 && storage.LoadHistory(newId).Count == 1, "Late replies cannot land in either history after the switch");
            session.SwitchConversation(newId);
            Require(session.CurrentConversation.Title == "实验记录" && session.History[0].Assistant == "新对话的回复" &&
                session.Draft == "切换前还在等的消息", "The stopped request is recoverable in its original conversation");
        }
        using (var restarted = new ChatSession(new ChatStorage(folder), new ControlledModel()))
        {
            Require(restarted.Conversations.Count == 2 && restarted.CurrentConversation.Id == newId &&
                restarted.CurrentConversation.Title == "实验记录" && restarted.History.Count == 1 && restarted.Draft == "切换前还在等的消息",
                "A restart restores the conversation list, selection, title, transcript and draft");
            restarted.ClearHistory();
            restarted.SwitchConversation(ChatStorage.DefaultConversationId);
            Require(restarted.History.Count == 1 && storage.LoadHistory(newId).Count == 0, "Clear only operates on the selected conversation");
        }

        string blocked = Path.Combine(root, "blocked-draft");
        Directory.CreateDirectory(Path.Combine(blocked, "draft.json"));
        using (var session = new ChatSession(new ChatStorage(blocked), new ControlledModel()))
        {
            session.Draft = "这段草稿还没有存下";
            try { session.CreateConversation(); throw new InvalidOperationException("Created a conversation despite losing a draft"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Require(session.CurrentConversation.Id == ChatStorage.DefaultConversationId && session.Conversations.Count == 1 &&
                session.Draft == "这段草稿还没有存下", "A failed draft write leaves the original conversation and input intact");
        }
        Console.WriteLine("PASS conversation isolation, old-file compatibility, draft and selection persistence, cancellation and write-failure safety");
    }

    static async Task TestConversationPersonas()
    {
        var folder = Path.Combine(root, "conversation-personas");
        var storage = new ChatStorage(folder);
        var config = Config();
        const string common = "全局默认说话风格";
        const string custom = "研究对话使用简洁语气";
        config.Persona = common;
        storage.SaveSettings(config);
        var fake = new ControlledModel();
        string second;
        using (var session = new ChatSession(storage, fake))
        {
            Require((await CaptureSystemMessage(session, fake)).Contains(common), "Legacy conversations use the saved default persona");
            session.CreateConversation();
            second = session.CurrentConversation.Id;
            session.SaveConversationPersona(custom);
            string context = await CaptureSystemMessage(session, fake);
            Require(context.Contains(custom) && !context.Contains(common) && session.Settings.Persona == common,
                "The current conversation overrides the request without changing model settings");
            session.SwitchConversation(ChatStorage.DefaultConversationId);
            Require(!(await CaptureSystemMessage(session, fake)).Contains(custom), "Other conversations retain their own persona");
            session.SwitchConversation(second);
        }
        fake = new ControlledModel();
        using (var session = new ChatSession(new ChatStorage(folder), fake))
        {
            Require(session.CurrentConversation.Id == second && (await CaptureSystemMessage(session, fake)).Contains(custom),
                "The conversation persona survives restart");
            session.SaveConversationPersona(null);
            Require((await CaptureSystemMessage(session, fake)).Contains(common), "Clearing an override restores the default");
        }
        Console.WriteLine("PASS conversation persona override, old defaults, scope, restart and reset");
    }

    static async Task TestUserProfile()
    {
        string folder = Path.Combine(root, "user-profile");
        var storage = new ChatStorage(folder);
        storage.SaveSettings(Config());
        File.WriteAllText(Path.Combine(folder, "conversation-settings.json"), "{\"Persona\":\"旧设置保留性格\"}");
        var model = new ControlledModel();
        const string interest = "偏好纸质地图";
        const string update = "偏好电子地图";
        using (var session = new ChatSession(storage, model))
        {
            var context = await CaptureSystemMessage(session, model);
            Require(session.UsesUserProfile && context.Contains("旧设置保留性格") &&
                !context.Contains("【用户确认的基础画像】"), "Legacy settings gain the default and an empty profile adds no context");
            session.SaveUserProfile(new ChatUserProfile { Interests = interest, Communication = "先看结论" });
            session.SaveConversationPersona("独立性格");
            context = await CaptureSystemMessage(session, model);
            Require(context.Contains(interest) && context.Contains("独立性格") && context.Contains("优先于角色默认称呼") && context.Contains("交流偏好优先于角色默认表达习惯"),
                "The default profile and persona are separate context inputs with explicit user preference priority");
            session.CreateConversation();
            Require(session.UsesUserProfile && (await CaptureSystemMessage(session, model)).Contains(interest),
                "A new conversation uses the current profile by default");
            session.SetUserProfileEnabled(false);
            session.SaveUserProfile(new ChatUserProfile { Interests = update });
        }
        model = new ControlledModel();
        using (var session = new ChatSession(new ChatStorage(folder), model))
        {
            Require(!(await CaptureSystemMessage(session, model)).Contains(update), "A restart retains the active conversation's choice");
            session.SwitchConversation(ChatStorage.DefaultConversationId);
            var context = await CaptureSystemMessage(session, model);
            Require(context.Contains(update) && !context.Contains(interest), "Authorized conversations pick up edits to the shared profile");
            session.SetUserProfileEnabled(false);
            Require(!(await CaptureSystemMessage(session, model)).Contains(update), "Disabling the profile takes effect on the next request");
        }
        Console.WriteLine("PASS default-enabled user profile, legacy settings, per-conversation opt-out, persistence and corrections");
    }

    static void TestSparxieStorageMigration()
    {
        string chat = Path.Combine(root, "legacy-chat-layout");
        string target = Path.Combine(chat, "characters", "role-sparxie");
        var legacy = new ChatStorage(chat);
        legacy.SaveSettings(Config());
        legacy.SaveUserProfile(new ChatUserProfile { Interests = "共同画像" });
        legacy.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "原始消息", Assistant = "原始回复" } });
        legacy.SaveDraft("原始草稿");
        string transferId = legacy.DefaultBackupId();
        string conversationId = Guid.NewGuid().ToString("N");
        legacy.SaveConversationTitle(new ChatConversation(conversationId, "迁移会话"));
        legacy.SaveConversationOptions(conversationId, new ChatConversationOptions { Persona = "原会话性格" });
        legacy.SaveActiveConversation(conversationId);
        new ChatMemoryLibrary(legacy).Add("原会话记忆", conversationId);
        Directory.CreateDirectory(Path.Combine(chat, "stickers"));
        File.WriteAllText(Path.Combine(chat, "history.json.unreadable-20261202000000000"), "原异常记录副本");
        using (legacy.OpenBackupLock()) { }
        var firefly = new ChatCharacter("firefly", "流萤").OpenStorage(chat);
        firefly.SaveDraft("流萤自己的草稿");

        var migrated = ChatCharacter.Sparxie.OpenStorage(chat);
        Require(migrated.PrepareHistoryFolder(ChatStorage.DefaultConversationId) == target &&
            migrated.LoadHistory().Single().User == "原始消息" && migrated.LoadDraft() == "原始草稿" &&
            migrated.DefaultBackupId(false) == transferId, "Default history, draft and portable ID move into the Spark character directory");
        Require(migrated.LoadActiveConversation() == conversationId && migrated.LoadConversations().Any(item => item.Title == "迁移会话") &&
            migrated.LoadConversationOptions(conversationId).Persona == "原会话性格" &&
            new ChatMemoryLibrary(migrated).ForConversation(conversationId).Single() == "原会话记忆",
            "Migration preserves conversation identity, local options and memory permissions");
        Require(Directory.Exists(Path.Combine(target, "stickers")) && File.Exists(Path.Combine(target, "chat-backup.lock")) &&
            File.Exists(Path.Combine(target, "history.json.unreadable-20261202000000000")) &&
            !Directory.Exists(Path.Combine(chat, "conversations")) && !File.Exists(Path.Combine(chat, "history.json")),
            "Legacy directories and retained error copies are moved with the role");
        Require(legacy.LoadUserProfile().Interests == "共同画像" && legacy.LoadSettings().Model == Config().Model &&
            firefly.LoadDraft() == "流萤自己的草稿" && ChatCharacter.Sparxie.OpenStorage(chat).LoadHistory().Count == 1,
            "Shared settings and other roles stay intact, and reopening is idempotent");

        legacy.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "另一份原始消息", Assistant = "" } });
        legacy.SaveDraft("待迁移草稿");
        try
        {
            ChatCharacter.Sparxie.OpenStorage(chat);
            throw new InvalidOperationException("Conflicting legacy data should not be overwritten");
        }
        catch (ChatException error) { Require(error.Message.Contains("同名"), "A conflicting migration reports both layouts"); }
        Require(legacy.LoadHistory().Single().User == "另一份原始消息" && migrated.LoadHistory().Single().User == "原始消息" &&
            legacy.LoadDraft() == "待迁移草稿" && migrated.LoadDraft() == "原始草稿", "Collision preflight preserves both sets");
        Console.WriteLine("PASS Spark role-directory migration, preservation, idempotence and collision preflight");
    }

    static async Task TestSharedPreferences()
    {
        string folder = Path.Combine(output, "shared-prefs");
        string exchange = Directory.CreateDirectory(Path.Combine(folder, "exchange")).FullName;
        var shared = new ChatStorage(folder);
        var a = ChatCharacter.Sparxie.OpenStorage(folder);
        var firefly = new ChatCharacter("firefly", "流萤");
        var b = firefly.OpenStorage(folder);
        a.SaveWebDavSettings(new ChatWebDavSettings { Address = "https://example.test/old", UserName = "old" });
        b.SaveWebDavSettings(new ChatWebDavSettings { Address = "https://example.test/new", UserName = "new",
            RememberPassword = true, Password = "fixture-only" });
        File.SetLastWriteTimeUtc(Path.Combine(folder, "characters", "role-sparxie", "webdav-settings.json"), DateTime.UtcNow.AddDays(-2));
        a.SaveSyncFolder(exchange);
        var config = Config();
        config.DefaultUseUserProfile = false;
        shared.SaveSettings(config);
        shared.SaveUserProfile(new ChatUserProfile { Interests = "画像开关探针" });
        using (var first = new ChatSession(a, new ControlledModel(), sharedStorage: shared))
        {
            Require(first.LoadWebDavSettings().UserName == "new" && first.LoadWebDavSettings().Password == "fixture-only" &&
                first.LastSyncFolder == exchange, "Shared sync choices import the newest saved value independently");
            first.SaveSettingsTabOrder(new[] { "Dialogue", "Proactive", "Connection" });
            first.SaveWebDavSettings(new ChatWebDavSettings { Address = "https://example.test/edit", UserName = "updated" });
            exchange = Directory.CreateDirectory(Path.Combine(folder, "new-exchange")).FullName;
            await first.SyncFolderAsync(exchange);
            Require(!first.UsesUserProfile, "New role inherits a disabled global profile");
            first.SetUserProfileEnabled(true);
            Require(first.UsesUserProfile, "A conversation can explicitly enable its profile");
        }
        ChatCharacter.Sparxie.OpenStorage(folder);
        var model = new ControlledModel();
        using (var second = new ChatSession(b, model, character: firefly, sharedStorage: shared))
        {
            Require(second.LoadSettingsTabOrder().SequenceEqual(new[] { "Dialogue", "Proactive", "Connection" }),
                "Chat settings tab order is shared across characters");
            Require(second.LoadWebDavSettings().UserName == "updated" && second.LastSyncFolder == exchange &&
                string.IsNullOrEmpty(second.LoadWebDavSettings().Password) && second.History.Count == 0,
                "A second role sees shared sync settings, with its own empty history");
            Require(!(await CaptureSystemMessage(second, model)).Contains("画像开关探针"), "Global off excludes the profile from the request");
            config.DefaultUseUserProfile = true;
            second.SaveSettings(config);
            Require((await CaptureSystemMessage(second, model)).Contains("画像开关探针"), "Inherited conversations follow subsequent global changes");
            second.SetUserProfileEnabled(false);
            Require(!(await CaptureSystemMessage(second, model)).Contains("画像开关探针"), "Explicit off overrides global on");
            second.SetUserProfileEnabled(null);
            Require(second.UsesUserProfile && !second.CurrentOptions.UseUserProfile.HasValue, "Following the default clears a prior override");
            second.CreateConversation();
            Require(second.UsesUserProfile && !second.CurrentOptions.UseUserProfile.HasValue, "New conversations start in inherit mode");
            config.DefaultUseUserProfile = false;
            second.SaveSettings(config);
        }
        using (var first = new ChatSession(a, new ControlledModel(), sharedStorage: shared))
            Require(first.UsesUserProfile && !first.Settings.DefaultUseUserProfile, "Returning to the first role restores its explicit choice");
        Console.WriteLine("PASS shared sync migration and edits, isolated histories, global profile inheritance and three-way overrides");
    }

    static async Task TestCharacterChatStorage()
    {
        string folder = Path.Combine(root, "character-chat");
        string exchange = Path.Combine(folder, "exchange");
        Directory.CreateDirectory(exchange);
        var shared = new ChatStorage(folder);
        var config = Config();
        config.Persona = "火花原有性格";
        shared.SaveSettings(config);
        shared.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "火花旧记录", Assistant = "记下了" } });
        shared.SaveUserProfile(new ChatUserProfile { PreferredName = "称呼测试搭档" });

        var character = new ChatCharacter("test-imported", "测试角色", "测试角色用短句");
        var role = character.OpenStorage(folder);
        var model = new ControlledModel();
        string legacyPack = Path.Combine(exchange, ChatFolderSyncTransport.FileName);
        string rolePack = Path.Combine(exchange, ChatFolderSyncTransport.FileNameFor(character.Id));
        string roleBackup = Path.Combine(folder, "role-backup.zip");
        using (var legacy = new ChatSession(ChatCharacter.Sparxie.OpenStorage(folder), new ControlledModel(), sharedStorage: shared))
        using (var session = new ChatSession(role, model, character: character, sharedStorage: shared))
        {
            Require(legacy.History[0].User == "火花旧记录" && session.History.Count == 0 && session.Settings.Model == config.Model,
                "Legacy history is preserved and newly imported characters share only the connection and profile source");
            string context = await CaptureSystemMessage(session, model);
            Require(context.Contains(character.Name) && context.Contains("测试角色用短句") && !context.Contains(config.Persona) &&
                context.Contains("称呼测试搭档"), "Role identity and style stay scoped when using the shared profile by default");
            session.Memory.Add("角色专用记忆", session.CurrentConversation.Id);
            context = await CaptureSystemMessage(session, model);
            Require(context.Contains("称呼测试搭档") && context.Contains("角色专用记忆") && legacy.Memory.Notes.Count == 0,
                "A role can use the shared profile with consent and still has separate memory");
            await legacy.SyncFolderAsync(exchange);
            var before = File.ReadAllBytes(legacyPack);
            await session.SyncFolderAsync(exchange);
            Require(File.Exists(rolePack) && before.SequenceEqual(File.ReadAllBytes(legacyPack)),
                "Different roles use separate sync packages in the same folder");
            File.Copy(rolePack, Path.Combine(output, "web-sync-role.zip"), true);
            await session.ExportBackupAsync(roleBackup);
            try
            {
                await legacy.RestoreBackupAsync(roleBackup);
                throw new InvalidOperationException("A backup for a different role was restored");
            }
            catch (ChatException error) { Require(error.Message.Contains("另一位桌宠"), "Wrong-role backup is reported"); }
        }

        var revision = new ChatCharacter(character.Id, "更新后的测试角色");
        using (var session = new ChatSession(revision.OpenStorage(folder), new ControlledModel(), character: revision, sharedStorage: shared))
        {
            Require(session.History.Count == 2 && session.UsesUserProfile && session.Memory.Notes.Count == 1 &&
                session.PrepareCurrentHistoryFolder() == Path.Combine(folder, "characters", "role-test-imported"),
                "A role revision with the same stable ID reopens the same local data");
            File.Copy(legacyPack, rolePack, true);
            try
            {
                await session.SyncFolderAsync(exchange);
                throw new InvalidOperationException("A wrong-role sync package was accepted");
            }
            catch (ChatException error) { Require(error.Message.Contains("另一位桌宠"), "Wrong-role sync is rejected before merging"); }
            Require(session.History.Count == 2, "A wrong-role sync cannot alter local history");
        }
        Console.WriteLine("PASS stable character storage, shared settings and profile, role backup and synchronization separation");
    }

    static async Task TestRoleDefaultPersonas()
    {
        string folder = Path.Combine(root, "role-personas");
        var shared = new ChatStorage(folder);
        var config = Config();
        const string originalSparxie = "原有火花自定义性格";
        const string localPersona = "临时角色的自定义性格";
        const string packPersona = "角色包预填风格";
        config.Persona = originalSparxie;
        config.Proactive.Enabled = true;
        config.Proactive.GentlePacing = false; // This fixture calls the model directly to verify the persona.
        config.Proactive.QuietStartHour = config.Proactive.QuietEndHour = 0;
        shared.SaveSettings(config);
        var character = new ChatCharacter("future-role", "临时角色");
        var role = character.OpenStorage(folder);
        var model = new ControlledModel();
        using (var session = new ChatSession(role, model, character: character, sharedStorage: shared))
        {
            Require(session.DefaultPersona == "" && (await CaptureSystemMessage(session, model)).Contains(character.Name),
                "A new role can leave the default blank and still chat under its own identity");
            session.SaveSettings(session.Settings, "");
            Require(!File.Exists(Path.Combine(folder, "characters", "role-future-role", "role-settings.json")),
                "Saving general settings while the default is blank leaves the role open to future bundled defaults");
            session.SaveSettings(session.Settings, localPersona);
            string context = await CaptureSystemMessage(session, model);
            Require(context.Contains(localPersona) && context.Contains(character.Name) && !context.Contains(originalSparxie),
                "A role-local default and its identity both reach normal chat");
            session.SaveConversationPersona("当前会话的独立性格");
            Task<string> opening = session.GenerateOpeningAsync(ChatTopic.Next(session.Settings.Proactive, null), CancellationToken.None);
            string prompt = model.Messages.Last()[0].content;
            model.Calls.Last().SetResult("聊点什么？");
            Require(await opening == "聊点什么？" && prompt.Contains(character.Name) && prompt.Contains("当前会话的独立性格") &&
                !prompt.Contains(localPersona), "Proactive openings use the current conversation override ahead of the role default");
        }

        character = new ChatCharacter(character.Id, character.Name, packPersona);
        using (var session = new ChatSession(role, new ControlledModel(), character: character, sharedStorage: shared))
        using (var sparxie = new ChatSession(ChatCharacter.Sparxie.OpenStorage(folder), new ControlledModel(), sharedStorage: shared))
        {
            Require(session.DefaultPersona == localPersona && sparxie.DefaultPersona == originalSparxie,
                "Local role overrides survive restart and pack updates while the original Sparxie setting remains independent");
            session.SaveSettings(session.Settings, character.BundledPersona);
            sparxie.SaveSettings(sparxie.Settings, ChatCharacter.Sparxie.BundledPersona);
        }
        character = new ChatCharacter(character.Id, character.Name, "更新后的默认性格");
        using (var session = new ChatSession(role, new ControlledModel(), character: character, sharedStorage: shared))
        using (var sparxie = new ChatSession(ChatCharacter.Sparxie.OpenStorage(folder), new ControlledModel(), sharedStorage: shared))
        {
            Require(session.DefaultPersona == character.BundledPersona && sparxie.DefaultPersona == ChatSettings.DefaultPersona,
                "Reset follows later pack defaults and does not resurrect the original Sparxie customization");
        }
        Console.WriteLine("PASS role default persona fallback, isolation, persistence, proactive override and pack updates");
    }

    static async Task TestTopicFeeds()
    {
        var library = new ChatStorage(Path.Combine(root, "feeds")).OpenTopicLibrary();
        var now = new DateTimeOffset(2026, 6, 14, 12, 0, 0, TimeSpan.Zero);
        const string url = "http://127.0.0.1:12345/feed";
        string id = library.SaveFeed(url, "测试订阅", "study", true);
        library.SaveSettings(new ChatTopicLibrarySettings { Enabled = true });
        Require(library.DueFeed(now) == null, "A new subscription is inactive until explicitly enabled");
        library.SetSourceEnabled(id, true);
        Require(library.DueFeed(now) == id, "An enabled automatic subscription is eligible for refresh");
        const string rss = "<rss version=\"2.0\"><channel><item><guid>item-1</guid><title>科研动态</title><description>&lt;p&gt;测试摘录&lt;/p&gt;</description><link>https://example.invalid/a</link></item></channel></rss>";
        using (var handler = new FixtureHandler { Response = rss })
        using (var client = new ChatTopicFeedClient(handler))
        {
            Require(await library.RefreshFeedAsync(id, client, now, CancellationToken.None) == 1, "RSS is fetched and imported as a material");
            Require(await library.RefreshFeedAsync(id, client, now.AddMinutes(1), CancellationToken.None) == 1 && library.LoadItems(id).Count == 1,
                "A stable feed item is updated without duplication");
        }
        var material = library.LoadItems(id).Single();
        Require(material.Excerpt == "测试摘录" && material.Topics.Single() == "study" && library.DueFeed(now.AddHours(1)) == null && library.DueFeed(now.AddHours(7)) == id,
            "Feed HTML is cleaned, tagged and rate-limited");
        const string atom = "<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><id>atom-1</id><title>生活动态</title><summary>内容</summary><link href=\"/article\"/></entry></feed>";
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(atom)))
            Require(ChatTopicFeedClient.Parse(stream, new Uri("https://example.invalid/feed"), "life").Single().Url == "https://example.invalid/article", "Atom entries and relative links are supported");
        Console.WriteLine("PASS RSS and Atom feed import, stable items, source authorization and bounded refresh");
    }

    static async Task TestTopicLibrary()
    {
        string folder = Path.Combine(root, "topics");
        var shared = new ChatStorage(folder);
        var role = ChatCharacter.Sparxie.OpenStorage(folder);
        var library = shared.OpenTopicLibrary();
        var clock = new DateTimeOffset(2026, 6, 14, 11, 50, 0, TimeSpan.Zero);
        var study = ChatTopic.All.Single(item => item.Id == "study");
        var gossip = ChatTopic.All.Single(item => item.Id == "gossip");
        var sample = new ChatTopicMaterial { Id = "manual-1", Title = "测试科技动态", Excerpt = "手动素材的摘录", Topics = new[] { study.Id } };
        var imported = new ChatTopicMaterial { Id = "fixture-1", Title = "测试生活趣事", Excerpt = "导入来源的摘录", Topics = new[] { gossip.Id } };
        Require(library.Select(study, true, clock) == null && !Directory.Exists(Path.Combine(folder, "topic-library")),
            "The disabled library performs no first-run writes");
        library.Import(ChatTopicLibrary.ManualId, ChatTopicLibrary.ManualName, new[] { sample }, clock);
        library.Import("future-source", "测试来源", new[] { imported }, clock);
        string package = Path.Combine(folder, "source-package.json");
        File.WriteAllText(package, ChatStorage.Json().Serialize(new ChatTopicImportPackage { Version = 1, SourceId = "future-source", SourceName = "测试来源",
            Items = new List<ChatTopicMaterial> { imported } }));
        Require(library.ImportFile(package, clock.AddMinutes(1)) == "future-source" && library.ListImportedSources().Single().Id == "future-source",
            "Import packages expose a manageable source and reuse the stable source ID");
        Require(library.LoadItems("future-source").Single().ImportedUtc == clock.ToString("o"),
            "Ingestion with a stable source ID is idempotent");
        library.SaveSettings(new ChatTopicLibrarySettings { Enabled = true });
        Require(library.Select(study, false, clock) == null && library.Select(gossip, true, clock) == null,
            "Remote-model permission and new-source activation are independent opt-ins");
        library.SetSourceEnabled("future-source", true);
        Require(library.Select(gossip, true, clock).Material.Id == imported.Id, "The eligible source contributes its matching tag");
        library.SetSourceEnabled("future-source", false);
        Require(library.Select(gossip, true, clock) == null, "A disabled source yields no candidate for its tag");

        var config = Config();
        config.Proactive.Topics = new[] { study.Id };
        shared.SaveSettings(config);
        var model = new ControlledModel();
        using (var session = new ChatSession(role, model, () => clock, sharedStorage: shared))
        {
            Task requested = session.SendAsync("开个话题吧！");
            string prompt = model.Messages.Last()[0].content;
            Require(prompt.Contains(study.Label) && prompt.Contains(sample.Excerpt) && !prompt.Contains(imported.Excerpt),
                "An explicit opener uses the selected local topic without enabling automatic chat or including a different source");
            const string localReply = "根据摘录生成的本地开场";
            model.Calls.Last().SetResult(localReply);
            await requested;
            Require(session.History.Single().TopicMaterial.Title == sample.Title && library.Select(study, true, clock) == null,
                "The accepted reply retains its source and the same material is skipped for seven days");
            requested = session.SendAsync("为什么？");
            Require(model.Messages.Last().Any(message => message.content.Contains(localReply)),
                "A follow-up receives the authorized material opening in the current conversation");
            model.Calls.Last().SetResult("素材相关的后续解释");
            await requested;
            Require(session.History.Last().TopicMaterial != null, "Material-derived follow-ups retain the same local-only scope");

            clock = clock.AddDays(8);
            config.ServiceUrl = "https://example.invalid/v1";
            session.SaveSettings(config);
            requested = session.SendAsync("继续解释一下");
            Require(model.Messages.Last().All(message => !message.content.Contains(sample.Excerpt) && !message.content.Contains(localReply) && !message.content.Contains("素材相关的后续解释")),
                "An external model without permission cannot receive any stored material-derived turn");
            model.Calls.Last().SetResult("简单聊聊最近的科研进展？");
            await requested;
            Require(session.History.Last().TopicMaterial == null, "Preset fallback produces a normal chat turn");
            library.SaveSettings(new ChatTopicLibrarySettings { Enabled = true, AllowExternalModel = true });
            Require(library.Select(study, false, clock).Material.Id == sample.Id, "Explicit external-model permission permits a matching excerpt");

            var backup = new ChatBackupService(role).Snapshot(session.CurrentConversation, role.DefaultBackupId(), true);
            Require(backup.Turns.Count == 1 && backup.Turns[0].Assistant != localReply, "The portable snapshot never contains the material-derived turn");
            var normal = backup.Turns[0];
            string legacyWire = ChatStorage.Json().Serialize(new { normal.Id, normal.ConflictedFromId, normal.User, normal.Assistant,
                normal.UserStickerId, normal.AssistantStickerId, normal.UserTimeUtc, normal.TimeUtc, normal.IsOpening, normal.LocalOnlyOpening });
            Require(ChatBackupArchive.Fingerprint(normal) == ChatBackupArchive.Hash(Encoding.UTF8.GetBytes(legacyWire)),
                "Material metadata does not change the normal portable turn fingerprint");
            backup.Turns.Add(new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "同步消息", Assistant = "收到", TimeUtc = clock.ToString("o") });
            role.ApplySyncedConversation(session.CurrentConversation.Id, backup);
            Require(role.LoadHistory().Count == 4 && role.LoadHistory().Count(turn => turn.TopicMaterial != null) == 2,
                "Applying a merged conversation keeps device-local topics in history");
        }
        Console.WriteLine("PASS topic-library persistence, source consent, tags, cooldown, explicit opening and local-only history");
    }

    static async Task TestSharedMemory()
    {
        string folder = Path.Combine(root, "memory");
        var storage = new ChatStorage(folder);
        var config = Config();
        config.HistoryRounds = 0;
        storage.SaveSettings(config);
        var fake = new ControlledModel();
        const string common = "我希望先看实验对照。";
        const string separate = "另一个项目喜欢短摘要。";
        string commonId, separateId, secondId;
        using (var session = new ChatSession(storage, fake))
        {
            session.Memory.Add(common);
            session.Memory.Add(separate);
            commonId = session.Memory.Notes[0].Id;
            separateId = session.Memory.Notes[1].Id;
            Require(!(await CaptureSystemMessage(session, fake)).Contains(common), "Saving a note does not send it automatically");
            session.Memory.SetEnabled(commonId, ChatStorage.DefaultConversationId, true);
            string context = await CaptureSystemMessage(session, fake);
            Require(context.Contains(common) && !context.Contains(separate) && fake.Messages.Last().Count == 2,
                "Explicit memory is independent of the history limit and includes only checked notes");
            session.CreateConversation();
            secondId = session.CurrentConversation.Id;
            Require(!(await CaptureSystemMessage(session, fake)).Contains(common), "New conversations start without sharing permissions");
            session.Memory.SetEnabled(commonId, secondId, true);
            Require((await CaptureSystemMessage(session, fake)).Contains(common), "The same note can be enabled in two conversations");
            session.Memory.SetEnabled(separateId, secondId, true);
            session.Memory.SetEnabled(commonId, secondId, false);
            context = await CaptureSystemMessage(session, fake);
            Require(context.Contains(separate) && !context.Contains(common), "Unchecking a note removes it from the next request in this conversation");
        }
        fake = new ControlledModel();
        using (var restarted = new ChatSession(new ChatStorage(folder), fake))
        {
            Require(restarted.CurrentConversation.Id == secondId && (await CaptureSystemMessage(restarted, fake)).Contains(separate),
                "Each conversation's permission is restored from storage");
            restarted.SwitchConversation(ChatStorage.DefaultConversationId);
            string context = await CaptureSystemMessage(restarted, fake);
            Require(context.Contains(common) && !context.Contains(separate), "Revoking another conversation's permission does not change this one");
            restarted.Memory.SetEnabled(commonId, secondId, true);
            restarted.Memory.Remove(commonId);
            Require(restarted.Memory.ForConversation(ChatStorage.DefaultConversationId).Count == 0 &&
                restarted.Memory.ForConversation(secondId).SequenceEqual(new[] { separate }), "Deleting a note removes all of its permissions");
        }
        var budgeted = new ChatSettings { Persona = new string('p', 4000), HistoryRounds = 20 };
        var recent = new ChatTurn { User = new string('u', 3600), Assistant = new string('a', 1500) };
        var contextAtLimit = ChatContext.Build(budgeted, new[] { recent, recent }, new string('q', 4000),
            DateTimeOffset.UtcNow, TimeZoneInfo.Utc, new[] { new string('记', 400) });
        Require(contextAtLimit[0].content.Contains(new string('记', 400)) &&
            contextAtLimit.Sum(message => message.content.Length) <= ChatContext.CharacterBudget, "Shared memory fits inside the existing context budget");
        Console.WriteLine("PASS shared-memory opt-in, per-conversation scope, revocation, deletion, persistence and context budget");
    }

    static async Task<string> CaptureSystemMessage(ChatSession session, ControlledModel model)
    {
        Task request = session.SendAsync("继续聊一下。");
        string system = model.Messages.Last()[0].content;
        model.Calls.Last().SetResult("好的。");
        await request;
        return system;
    }

    static async Task TestWebOutbox()
    {
        string folder = Path.Combine(root, "web-outbox-check");
        string exchange = Path.Combine(folder, "exchange");
        string queue = Path.Combine(exchange, "web-outbox");
        Directory.CreateDirectory(queue);
        var storage = new ChatStorage(Path.Combine(folder, "chat"));
        storage.SaveSettings(Config());
        var id = Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(queue, id + ".json"), ChatStorage.Json().Serialize(new ChatWebRequest { Version = 1, Id = id,
            CharacterId = ChatCharacter.DefaultId, ConversationId = storage.DefaultBackupId(), Text = "网页来的消息", CreatedUtc = DateTimeOffset.UtcNow.ToString("o") }));
        var model = new ControlledModel();
        using (var session = new ChatSession(storage, model))
        {
            var processing = session.ProcessWebMessageAsync(exchange);
            for (int attempt = 0; attempt < 100 && model.Calls.Count == 0 && !processing.IsCompleted; attempt++) await Task.Delay(20);
            Require(model.Calls.Count == 1 && model.Messages[0].Last().content == "网页来的消息", "Web outbox reaches the ordinary chat model");
            model.Calls[0].SetResult("桌宠回复");
            Require(await processing && session.History.Any(turn => turn.Id == id && turn.Assistant == "桌宠回复"), "Outbox message persists and publishes with its stable ID");
            Require(!await session.ProcessWebMessageAsync(exchange) && model.Calls.Count == 1, "Repeating outbox processing does not regenerate completed messages");
            string completed = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(queue, completed + ".json"), ChatStorage.Json().Serialize(new ChatWebRequest { Version = 2, Id = completed,
                CharacterId = ChatCharacter.DefaultId, ConversationId = storage.DefaultBackupId(), Text = "网页直接提问", Assistant = "网页已有回复",
                CreatedUtc = DateTimeOffset.UtcNow.AddSeconds(-1).ToString("o"), RepliedUtc = DateTimeOffset.UtcNow.ToString("o") }));
            Require(await session.ProcessWebMessageAsync(exchange) && model.Calls.Count == 1 && session.History.Any(turn => turn.Id == completed && turn.Assistant == "网页已有回复"),
                "A completed web reply merges without another model call");
            Require(!await session.ProcessWebMessageAsync(exchange), "A completed web reply can only merge once");
            session.ClearHistory();
            Require(!await session.ProcessWebMessageAsync(exchange), "Deleted web messages do not reappear from an old queue");
        }
        Console.WriteLine("PASS browser outbox, model dispatch, synchronization, stable IDs and tombstone deduplication");
    }

    static async Task TestLocalOutboxStreamRetry()
    {
        string folder = Path.Combine(root, "web-outbox-local-retry");
        string exchange = Path.Combine(folder, "exchange");
        string queue = Path.Combine(exchange, "web-outbox");
        Directory.CreateDirectory(queue);
        var storage = new ChatStorage(Path.Combine(folder, "chat"));
        var local = new TcpListener(IPAddress.Loopback, 0);
        var inactive = new TcpListener(IPAddress.Loopback, 0);
        local.Start(); inactive.Start();
        try
        {
            var settings = Config();
            settings.ServiceUrl = "http://127.0.0.1:" + ((IPEndPoint)inactive.LocalEndpoint).Port + "/v1";
            settings.TimeoutSeconds = 10;
            settings.UseLocalModel = true;
            settings.LocalModel = new ChatLocalModelSettings { ServiceUrl = "http://127.0.0.1:" + ((IPEndPoint)local.LocalEndpoint).Port + "/v1",
                Model = "local-stream-fixture", StreamReplies = true, TimeoutSeconds = 10 };
            storage.SaveSettings(settings);
            string id = Guid.NewGuid().ToString("N");
            var queued = new ChatWebRequest { Version = 1, Id = id, CharacterId = ChatCharacter.DefaultId,
                ConversationId = storage.DefaultBackupId(), Text = "合成网页待发消息", CreatedUtc = DateTimeOffset.UtcNow.ToString("o") };
            File.WriteAllText(Path.Combine(queue, id + ".json"), ChatStorage.Json().Serialize(queued));
            var received = new string[2];
            var serving = Task.Run(async delegate
            {
                for (int attempt = 0; attempt < received.Length; attempt++)
                using (var socket = await local.AcceptTcpClientAsync())
                using (var stream = socket.GetStream())
                {
                    received[attempt] = await ReadHttpFixtureRequest(stream);
                    string frames = attempt == 0 ? "data: {\"choices\":[{\"delta\":{\"content\":\"partial\"}}]}\n\n" :
                        "data: {\"choices\":[{\"delta\":{\"content\":\"READY\"}}]}\n\ndata: [DONE]\n\n";
                    byte[] body = Encoding.UTF8.GetBytes(frames);
                    byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(header, 0, header.Length);
                    await stream.WriteAsync(body, 0, body.Length);
                }
            });
            using (var session = new ChatSession(storage, new ChatModelClient()))
            {
                bool syncStarted = false, switched = false;
                EventHandler switchAfterSync = delegate
                {
                    if (session.BackupBusy) syncStarted = true;
                    else if (syncStarted && !switched)
                    {
                        switched = true;
                        var anotherSource = settings.Snapshot();
                        anotherSource.UseLocalModel = false;
                        session.SaveSettings(anotherSource);
                    }
                };
                session.Changed += switchAfterSync;
                try { await session.ProcessWebMessageAsync(exchange); throw new InvalidOperationException("An old queue operation crossed the source switch"); }
                catch (ChatException error) { Require(error.Message.Contains("模型连接"), "Queue preparation reports the source change"); }
                finally { session.Changed -= switchAfterSync; }
                Require(switched && !inactive.Pending() && received[0] == null && session.History.Count == 0,
                    "A queued message preparing across a source switch sends to neither destination");
                session.SaveSettings(settings);

                try { await session.ProcessWebMessageAsync(exchange); throw new InvalidOperationException("An interrupted stream was accepted"); }
                catch (ChatException) { }
                Require(session.State == ChatState.Error && session.History.Count == 0 && storage.LoadHistory().Count == 0,
                    "A partial response is never stored or synchronized");
                bool copiedIntoDraft = session.HasDraft || !string.IsNullOrEmpty(storage.LoadDraft());
                Require(!copiedIntoDraft, "A failed web request must not fill the desktop draft");
                session.Draft = "另写的桌宠草稿";
                session.SaveDraft();
                await session.RetryAsync();
                Require(session.Draft == "另写的桌宠草稿" && storage.LoadDraft() == session.Draft && session.History.Count == 0 && received[1] == null,
                    "Retry leaves an unrelated desktop draft intact and waits to dispatch the queued web message");
                session.Draft = "";
                session.SaveDraft();
                await session.RetryAsync();
                Require(session.History.Count == 1 && session.History[0].Id == id && session.History[0].Assistant == "READY" && !session.HasDraft,
                    "Retry keeps the queued ID and leaves the desktop draft blank");
                await session.RetryAsync();
                Require(storage.LoadHistory().Count == 1 && !await session.ProcessWebMessageAsync(exchange),
                    "Reprocessing the outbox after recovery does not request or persist another response");
                using (var snapshot = File.OpenRead(Path.Combine(exchange, ChatFolderSyncTransport.FileName)))
                using (var archive = new ChatBackupArchive(snapshot, true, storage.CharacterId))
                {
                    var published = archive.ReadConversation(archive.Manifest.Conversations.Single()).Turns;
                    Require(published.Count == 1 && published[0].Id == id && published[0].Assistant == "READY",
                        "The sync bundle publishes only the completed reply under the original queued ID");
                }
            }
            await serving;
            Require(!local.Pending() && !inactive.Pending() && received.All(request => request.StartsWith("POST /v1/chat/completions ", StringComparison.Ordinal) &&
                request.Contains("local-stream-fixture") && request.Contains(queued.Text) && request.IndexOf("Authorization:", StringComparison.OrdinalIgnoreCase) < 0 &&
                !request.Contains(settings.ThirdPartyApiKey) && !request.Contains("partial")), "Both attempts stay local without secrets or an incomplete reply in the next prompt");
        }
        finally { local.Stop(); inactive.Stop(); }
        Console.WriteLine("PASS outbox source switch before dispatch, interrupted local SSE, draft isolation, retry through queued ID and one persisted response without fallback");
    }

    static async Task TestGroupAndStreaming()
    {
        var storage = new ChatStorage(Path.Combine(root, "group-test"));
        var first = new ChatCharacter("first-role", "甲");
        var second = new ChatCharacter("second-role", "乙");
        var group = await new ChatGroupService(storage).RunAsync(first, second, "科研趣事", (character, messages, token) =>
        {
            if (character.Id == second.Id) Require(messages.Any(message => message.content.Contains("甲角色回复")), "Second role receives only the exchange context");
            return Task.FromResult(character.Id == first.Id ? "甲角色回复" : "乙角色回复");
        }, null, CancellationToken.None);
        Require(group.Turns.Count == 2 && storage.Read<ChatGroupRecord>(Path.Combine("groups", group.Id, "history.json"), true).Turns.Count == 2,
            "Two-role exchange is independently persisted");
        var parts = new List<string>();
        using (var handler = new FixtureHandler { Response = "data: {\"choices\":[{\"delta\":{\"content\":\"你好\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"世界\"}}]}\n\ndata: [DONE]\n\n" })
        using (var model = new ChatModelClient(handler))
        {
            string reply = await model.ReplyStreamingAsync(Config(), new[] { new ChatMessage("user", "你好") }, parts.Add, CancellationToken.None);
            Require(reply == "你好世界" && parts.SequenceEqual(new[] { "你好", "你好世界" }), "Streaming SSE deltas accumulate and complete");
        }
        Console.WriteLine("PASS separate multi-role exchange and real streaming decoder");
    }

    static void TestKnowledgeTransfer()
    {
        string path = Path.Combine(root, "knowledge.json");
        var role = new ChatCharacter("test-knowledge", "资料测试");
        string a = Path.Combine(root, "knowledge-a"), b = Path.Combine(root, "knowledge-b");
        using (var first = new ChatSession(role.OpenStorage(a), new ControlledModel(), character: role, sharedStorage: new ChatStorage(a)))
        {
            first.Memory.Add("希望记住的知识", "default");
            first.SaveUserProfile(new ChatUserProfile { Interests = "天文学" });
            first.SaveSettings(first.Settings, "自定义性格");
            first.ExportKnowledge(path);
        }
        using (var second = new ChatSession(role.OpenStorage(b), new ControlledModel(), character: role, sharedStorage: new ChatStorage(b)))
        {
            second.SaveUserProfile(new ChatUserProfile { PreferredName = "本机称呼" });
            Require(second.ImportKnowledge(path) == 1 && second.ImportKnowledge(path) == 0, "Knowledge transfer deduplicates repeated imports");
            Require(second.UserProfile.Interests == "天文学" && second.UserProfile.PreferredName == "本机称呼" && second.DefaultPersona == "自定义性格", "Knowledge import supplements existing profile and persona");
            Require(second.Memory.Notes.Count == 1 && second.Memory.ForConversation("default").Count == 0, "Imported memory is not automatically authorized");
        }
        Console.WriteLine("PASS role knowledge package, profile merge, persona, idempotence and memory consent");
    }

    static async Task TestAutomaticKnowledgeExchange()
    {
        string folder = Path.Combine(root, "knowledge-exchange"); Directory.CreateDirectory(folder);
        var role = new ChatCharacter("test-knowledge-sync", "资料同步测试");
        string a = Path.Combine(root, "knowledge-device-a"), b = Path.Combine(root, "knowledge-device-b");
        var aRoot = new ChatStorage(a); var bRoot = new ChatStorage(b);
        using (var first = new ChatSession(role.OpenStorage(a), new ControlledModel(), character: role, sharedStorage: aRoot))
        using (var second = new ChatSession(role.OpenStorage(b), new ControlledModel(), character: role, sharedStorage: bRoot))
        {
            first.Memory.Add("喜欢天文", "default");
            first.SaveUserProfile(new ChatUserProfile { PreferredName = "甲端称呼", Interests = "天文" });
            first.SaveSettings(first.Settings, "甲端性格");
            Require(await first.ExchangeKnowledgeAsync(true) == 0 && !Directory.Exists(Path.Combine(folder, "knowledge-sync")), "Automatic exchange is disabled by default");
            first.SaveKnowledgeSyncOptions(new ChatKnowledgeSyncOptions { Directory = folder, Automatic = true, Memories = true, Profile = true, Persona = true });
            second.SaveKnowledgeSyncOptions(new ChatKnowledgeSyncOptions { Directory = folder, Memories = true, Profile = true });
            second.SaveUserProfile(new ChatUserProfile { PreferredName = "乙端称呼" });
            await first.ExchangeKnowledgeAsync(true);
            Require(await second.ExchangeKnowledgeAsync() == 1 && second.Memory.ForConversation("default").Count == 0,
                "Two devices exchange confirmed memories without conversation authorization");
            Require(second.UserProfile.PreferredName == "乙端称呼" && second.UserProfile.Interests == "天文" && second.DefaultPersona != "甲端性格",
                "Existing fields win and unselected persona remains local");
            string deviceA = ChatKnowledgeSync.DeviceId(aRoot), deviceB = ChatKnowledgeSync.DeviceId(bRoot);
            string roleFolder = ChatKnowledgeSync.Folder(first.LoadKnowledgeSync().Options, role.Id);
            Require(deviceA != deviceB && File.Exists(Path.Combine(roleFolder, deviceA + ".json")) && File.Exists(Path.Combine(roleFolder, deviceB + ".json")),
                "Each device has its own role-scoped snapshot");
            var saved = ChatKnowledgeTransfer.Read(Path.Combine(roleFolder, deviceB + ".json"), role.Id);
            Require(saved.Persona == "" && saved.Memories.All(note => note.ConversationIds.Count == 0), "Unselected data and conversation permissions never leave device");
            second.Memory.Remove(second.Memory.Notes[0].Id);
            first.Memory.Add("新的爱好", "default");
            Require(await first.ExchangeKnowledgeAsync(true) == 0 && ChatKnowledgeTransfer.Read(Path.Combine(roleFolder, deviceA + ".json"), role.Id).Memories.Count == 1,
                "Automatic exchange is paced");
            await first.ExchangeKnowledgeAsync();
            Require(await second.ExchangeKnowledgeAsync() == 1 && second.Memory.Notes.Single().Text == "新的爱好", "An old peer snapshot cannot recreate a deleted memory when it adds another one");
        }
        using (var second = new ChatSession(role.OpenStorage(b), new ControlledModel(), character: role, sharedStorage: bRoot))
        {
            Require(await second.ExchangeKnowledgeAsync() == 0 && second.Memory.Notes.Count == 1 && second.LoadKnowledgeSync().LastSuccessUtcTicks > 0,
                "Exchange state, deletion protection and idempotence survive restart");
        }
        Console.WriteLine("PASS automatic scoped device knowledge exchange, pacing, local precedence and deletion protection");
    }

    static void TestAdaptiveHabits()
    {
        var habit = new ChatActivityHabit();
        var now = new DateTimeOffset(2026, 6, 14, 20, 0, 0, TimeSpan.FromHours(8));
        habit.Observe(now.AddDays(-2));
        Require(habit.SuggestedDelay(now.AddHours(-8)) == 0, "Sparse usage does not alter proactive timing");
        habit.Observe(now.AddDays(-1)); habit.Observe(now);
        Require(habit.SuggestedDelay(now) == 0 && habit.SuggestedDelay(now.AddHours(-8)) == 30, "Repeated activity buckets identify a low-interest period with bounded deferral");
        var settings = Config(); settings.Proactive.Topics = new[] { "life", "gossip" };
        Require(ChatTopic.Personalized(settings.Proactive, null, "", new Dictionary<string, int> { { "life", -3 } }).Id == "gossip", "Explicit negative feedback reduces a category's priority");
        var prompt = ChatContext.BuildOpening(settings, ChatTopic.All[1], recent: new[] { "经授权的近期对话" });
        Require(prompt[0].content.Contains("经授权的近期对话"), "Recent conversation context can be included explicitly");
        Console.WriteLine("PASS bounded activity habits, explicit negative feedback and recent opening context");
    }

    static void TestPersonalizedTopics()
    {
        var settings = Config();
        settings.Proactive.Topics = new[] { "life", "study", "gossip" };
        var feedback = new Dictionary<string, int> { { "gossip", 2 } };
        Require(ChatTopic.Personalized(settings.Proactive, null, "科技科研", feedback).Id == "study", "Topic choice uses configured interests");
        Require(ChatTopic.Personalized(settings.Proactive, "study", "科技科研", feedback).Id == "gossip", "Choice avoids repetition and uses accepted-topic feedback");
        var topic = ChatTopic.RequestedTopic("聊科技！");
        Require(topic.Id == "study" && ChatTopic.IsOpeningRequest("换个话题吧"), "More natural explicit topic requests are recognized");
        var messages = ChatContext.BuildOpening(settings, topic, profile: new ChatUserProfile { Interests = "科研" }, memories: new[] { "获准的测试记忆" });
        Require(messages[0].content.Contains("科研") && messages[0].content.Contains("获准的测试记忆"), "Personalized request accepts verified profile and scoped memories");
        Console.WriteLine("PASS personalized topic ranking, feedback, explicit topic requests and contextual opening");
    }

    static async Task TestMemoryAnalysis()
    {
        var storage = new ChatStorage(Path.Combine(root, "memory-analysis"));
        storage.SaveSettings(Config());
        var history = Enumerable.Range(0, 25).Select(i => new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "科研项目" + i, Assistant = "进展讨论" }).ToList();
        history.Insert(0, new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "受限素材", Assistant = "私密回复", LocalOnlyOpening = true });
        storage.SaveHistory(history);
        var model = new ControlledModel();
        var clock = new DateTimeOffset(2026, 6, 14, 14, 0, 0, TimeSpan.Zero);
        using (var session = new ChatSession(storage, model, () => clock))
        {
            Require(!await session.AnalyzeMemoryAsync(true) && model.Calls.Count == 0, "Automatic analysis is off by default");
            session.SetAutomaticMemoryAnalysis(true);
            var batch = new ChatMemoryAnalysisBatch(session.History, session.MemoryAnalysis);
            Task<bool> analysis = session.AnalyzeMemoryAsync(true);
            Require(model.Calls.Count == 1 && !model.Messages[0].Last().content.Contains("受限素材"), "Restricted history is excluded from the authorized analysis batch");
            model.Calls[0].SetResult(ChatStorage.Json().Serialize(new ChatMemoryAnalysisReply { Summary = "已经讨论了多个科研项目。", Candidates =
                new List<ChatMemoryAnalysisItem> { new ChatMemoryAnalysisItem { Key = batch.Keys[0], Text = "用户在讨论科研项目" } } }));
            Require(await analysis && session.Memory.Candidates.Count == 1 && session.ApprovedMemorySummary == null,
                "Model analysis persists a candidate and a draft summary without silently authorizing either");
            session.SaveApprovedSummary("经过用户核对的科研摘要");
            string prompt = ChatContext.Build(Config(), session.History, "最近进展", clock, TimeZoneInfo.Utc, summary: session.ApprovedMemorySummary)[0].content;
            Require(prompt.Contains("经过用户核对的科研摘要") && !await session.AnalyzeMemoryAsync(true), "Confirmed summary enters context; the automatic analysis is rate-limited and incremental");
        }
        using (var refreshed = new ChatSession(storage, new ControlledModel()))
        {
            Require(refreshed.ApprovedMemorySummary == "经过用户核对的科研摘要" && refreshed.CurrentOptions.AutomaticMemoryAnalysis, "Summary and consent survive restart");
            refreshed.ClearHistory();
            Require(refreshed.ApprovedMemorySummary == null, "Clearing history invalidates the derived summary");
        }
        Console.WriteLine("PASS incremental semantic memory analysis, privacy, approval, pacing and persistence");
    }

    static void TestRetrievedMemory()
    {
        var storage = new ChatStorage(Path.Combine(root, "retrieval-memory"));
        var memory = new ChatMemoryLibrary(storage);
        memory.CollectCandidates("default", new[] { new ChatTurn { Id = "old", User = "我喜欢天文学和观测星空。今天天气很好。", Assistant = "好的" } });
        Require(memory.Candidates.Count == 1 && memory.ForRequest("default", "天文学").Count == 0, "Unconfirmed candidates stay outside model context");
        memory.ResolveCandidate(memory.Candidates[0].Id, "用户喜欢天文学和观测星空", true);
        memory = new ChatMemoryLibrary(storage);
        Require(memory.ForRequest("default", "你认为天文学如何").Single().Contains("观测星空") && memory.ForRequest("other", "天文学").Count == 0,
            "Confirmed memory is retrieved by relevance after restart and remains scoped to its source conversation");
        Require(memory.ForRequest("default", "今天吃什么").Count == 0, "Irrelevant confirmed memories are skipped");
        Require(memory.ForRequest("default", "你记不记得我以前的偏好？").SingleOrDefault() == "用户喜欢天文学和观测星空",
            "Explicit personal recall works even with no matching two-character keywords");
        Require(memory.ForRequest("other", "你记不记得我以前的偏好？").Count == 0 && memory.ForRequest("default", "你记得今天几号吗？").Count == 0,
            "Broad recall respects conversation authorization and ignores an ordinary date question");
        Require(memory.ForRequest("default", "你记不记得我以前的偏好？", false).Count == 0,
            "Synthetic proactive topic selection never activates broad personal recall");
        memory.Update(memory.Notes.Single().Id, "用户喜欢天文学和行星观测");
        Require(memory.ForRequest("default", "行星观测").Single().Contains("行星观测"), "Editing replaces the retrieved text");
        Console.WriteLine("PASS local memory candidates, user confirmation, relevance, conversation scope, edit and restart");
    }

    static void TestLargeMemoryRetrieval()
    {
        var storage = new ChatStorage(Path.Combine(root, "large-memory-search"));
        var notes = Enumerable.Range(0, 2000).Select(i => new ChatMemoryNote { Id = "noise-" + i,
            Text = i % 2 == 0 ? "科研项目实验流速监控第" + i + "项，设备清单已归档" : "科研实验耗材备份第" + i + "项",
            ConversationIds = new List<string> { "default" }, RetrieveWhenRelevant = true }).ToList();
        notes.AddRange(new[] {
            new ChatMemoryNote { Id = "piv", Text = "PIV 粒子图像测速实验流速为 0.35 m/s", ConversationIds = new List<string> { "default" }, RetrieveWhenRelevant = true },
            new ChatMemoryNote { Id = "movie", Text = "我喜欢电影星际穿越", ConversationIds = new List<string> { "default" }, RetrieveWhenRelevant = true },
            new ChatMemoryNote { Id = "coffee", Text = "我喜欢咖啡", ConversationIds = new List<string> { "default" }, RetrieveWhenRelevant = true },
            new ChatMemoryNote { Id = "coffee-dupe", Text = "我一直喜欢咖啡", ConversationIds = new List<string> { "default" }, RetrieveWhenRelevant = true },
            new ChatMemoryNote { Id = "scope", Text = "PIV 粒子图像测速实验流速为 99 m/s，仅其他会话", ConversationIds = new List<string> { "other" }, RetrieveWhenRelevant = true },
            new ChatMemoryNote { Id = "retired", Text = "PIV 粒子图像测速实验流速为 88 m/s", ConversationIds = new List<string>(), ReplacedBy = new Dictionary<string, string> { { "default", "piv" } }, RetrieveWhenRelevant = true },
            new ChatMemoryNote { Id = "pinned", Text = "用户手动指定的固定资料", ConversationIds = new List<string> { "default" } }
        });
        storage.SaveMemory(notes);
        var memory = new ChatMemoryLibrary(storage);
        var timer = Stopwatch.StartNew();
        var result = memory.RetrieveForRequest("default", "那个PIV实验的流速是多少");
        long cold = timer.ElapsedMilliseconds;
        Require(result.Items[0].Contains("固定资料") && result.Items[1].Contains("0.35") && result.Items.All(item => !item.Contains("99 m/s") && !item.Contains("88 m/s")),
            "Rare literal PIV ranks first among automatically retrieved notes, after authorized fixed memory");
        Require(memory.ForRequest("default", "去影院看哪部片").Any(item => item.Contains("星际穿越")), "Local topic expansion recalls film memory");
        Require(memory.ForRequest("default", "那它呢", true, ChatMemorySearch.Light, new[] { "PIV实验流速" }).Any(item => item.Contains("0.35")),
            "Elliptical follow-up can use the previous user topic");
        Require(memory.ForRequest("default", "今天吃什么", true, ChatMemorySearch.Light, new[] { "PIV实验流速" }).Count == 1,
            "A new unrelated question does not inherit the previous topic");
        Require(memory.ForRequest("default", "你还记得我以前的偏好吗？").Count(item => item.Contains("咖啡")) == 1,
            "Broad authorized recall deduplicates equivalent explicit preferences");
        for (int level = ChatMemorySearch.Light; level <= ChatMemorySearch.Rich; level++)
        {
            result = memory.RetrieveForRequest("default", "科研项目实验流速监控", true, level);
            Require(result.RetrievedCount == ChatMemorySearch.Limit(level) && result.Characters <= ChatMemoryLibrary.ContextBudget &&
                result.EstimatedTokens <= ChatMemorySearch.TokenLimit(level) && result.Utf8Bytes <= ChatMemorySearch.ByteLimit(level),
                "Automatic retrieval obeys per-conversation count and context budget");
            Console.WriteLine("MEMORY SEARCH level={0} eligible={1} matched={2} retrieved={3} chars={4} bytes={5} estimatedTokens={6}",
                level, result.EligibleCount, result.MatchedCount, result.RetrievedCount, result.Characters, result.Utf8Bytes, result.EstimatedTokens);
        }
        timer.Restart();
        for (int i = 0; i < 10; i++) memory.ForRequest("default", "PIV实验流速");
        Console.WriteLine("MEMORY SEARCH coldMs={0} warmTenMs={1}", cold, timer.ElapsedMilliseconds);
        memory.Update("piv", "PIV 粒子图像测速实验流速为 0.52 m/s，代号赤鹭");
        Require(memory.ForRequest("default", "赤鹭").Any(item => item.Contains("0.52")) &&
            memory.ForRequest("default", "PIV实验流速").All(item => !item.Contains("0.35")), "Editing invalidates the local index");
        memory.SetEnabled("piv", "default", false);
        Require(memory.ForRequest("default", "赤鹭").Count == 1, "Revoked authorization is immediately respected");
        storage.SaveMemory(Enumerable.Range(0, 40).Select(i => new ChatMemoryNote { Id = "long-" + i,
            Text = "流体实验参考资料 " + i + " " + new string((char)('甲' + i), 365),
            ConversationIds = new List<string> { "default" }, RetrieveWhenRelevant = true }).ToList());
        memory = new ChatMemoryLibrary(storage);
        var light = memory.RetrieveForRequest("default", "流体实验参考资料", true, ChatMemorySearch.Light);
        var rich = memory.RetrieveForRequest("default", "流体实验参考资料", true, ChatMemorySearch.Rich);
        Require(light.RetrievedCount > 0 && rich.RetrievedCount > light.RetrievedCount && rich.RetrievedCount < ChatMemorySearch.Limit(ChatMemorySearch.Rich) &&
            light.EstimatedTokens <= ChatMemorySearch.TokenLimit(ChatMemorySearch.Light) && rich.Characters <= ChatMemoryLibrary.ContextBudget &&
            rich.Utf8Bytes <= ChatMemorySearch.ByteLimit(ChatMemorySearch.Rich), "Long notes are reduced by content limits before count limits");
        Console.WriteLine("MEMORY SEARCH long light={0}/{1} tokens rich={2}/{3} tokens", light.RetrievedCount, light.EstimatedTokens, rich.RetrievedCount, rich.EstimatedTokens);
        Console.WriteLine("PASS 2007-note local retrieval, relevance, scope, deduplication and budgets");
    }

    static void TestMemoryOrganization()
    {
        var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        var storage = new ChatStorage(Path.Combine(root, "memory-organization"));
        var notes = new List<ChatMemoryNote>();
        Action<string, string, int, bool, bool> add = (id, text, age, automatic, relevant) =>
            notes.Add(new ChatMemoryNote { Id = id, Text = text, ConversationIds = new List<string> { "default", "other" },
                RetrieveWhenRelevant = relevant, Automatic = automatic, SourceObservedUtc = now.AddDays(-age).ToString("o") });
        add("coffee-old", "我喜欢咖啡", 100, true, true);
        add("coffee-new", "我一直喜欢咖啡", 1, true, true);
        add("stale", "今天安排火车票", 40, true, true);
        add("recent", "今晚要买水果", 3, true, true);
        add("stable", "我喜欢观测星空", 1000, true, true);
        add("manual", "今天我去图书馆", 100, false, true);
        add("pinned", "今天药品清单", 100, true, false);
        add("protected", "今天要整理实验材料", 90, true, true);
        notes.Last().ImportanceOverride = ChatMemoryQuality.Important;
        add("uncertain", "今天安排会议", 90, true, true);
        notes.Last().SourceObservedUtc = null;
        add("suspended", "今天没有时间", 90, true, true);
        add("name", "以后叫我星港", 200, true, true);
        add("background", "我的研究方向是流体力学", 100, true, true);
        add("communication", "我希望你回答时先给结论", 100, true, true);
        add("old-version", "我以前喜欢黑咖啡", 100, true, true);
        notes.Last().ConversationIds.Remove("default");
        notes.Last().ReplacedBy = new Dictionary<string, string> { { "default", "coffee-new" } };
        for (int i = 0; i < 1800; i++) add("stable-" + i, "我喜欢收藏不同的历史地图" + i, 100, true, true);
        storage.SaveMemory(notes);
        storage.SaveMemoryCandidates(new List<ChatMemoryCandidate> { new ChatMemoryCandidate { Id = "pending", Text = "更正", ConversationId = "default",
            RevisionTargets = new List<ChatRevisionTarget> { new ChatRevisionTarget { Id = "suspended", Text = "今天没有时间", ObservedUtc = now.AddDays(-90).ToString("o") } } } });
        var memory = new ChatMemoryLibrary(storage);
        var timer = Stopwatch.StartNew();
        var plan = memory.PreviewOrganization("default", now);
        Require(plan.Items.Select(item => item.Note.Id).OrderBy(id => id).SequenceEqual(new[] { "coffee-old", "stale" }) &&
            plan.HistoricalCount == 1 && plan.Categories.ContainsKey("Interests") && plan.Categories.ContainsKey("Background"),
            "Large organization plan identifies only redundant and old temporary automatic memory");
        Require(memory.Notes.Count == notes.Count && memory.Notes.Single(note => note.Id == "stale").IsEnabled("default"),
            "Preview does not mutate memory");
        memory.Organize("default", now);
        Console.WriteLine("MEMORY ORGANIZATION notes={0} active={1} important={2} normal={3} low={4} proposed={5} elapsedMs={6}",
            notes.Count, plan.ActiveCount, plan.ImportantCount, plan.NormalCount, plan.LowCount, plan.Items.Count, timer.ElapsedMilliseconds);
        memory = new ChatMemoryLibrary(storage);
        var old = memory.Notes.Single(note => note.Id == "coffee-old");
        Require(memory.Notes.Count == notes.Count && !old.IsEnabled("default") && old.IsEnabled("other") && old.ArchiveIn("default").DuplicateOf == "coffee-new" &&
            memory.Notes.Single(note => note.Id == "stale").ArchiveIn("default") != null && memory.PreviewOrganization("default", now).Items.Count == 0,
            "Archive is persistent, reversible, idempotent and scoped; source text remains");
        Require(!memory.ForRequest("default", "火车票").Any(text => text.Contains("今天安排火车票")) &&
            memory.ForRequest("other", "火车票").Any(text => text.Contains("今天安排火车票")), "Archive is excluded only from current conversation retrieval");
        memory.RestoreOrganized("stale", "default", now);
        Require(memory.Notes.Single(note => note.Id == "stale").IsEnabled("default") &&
            memory.PreviewOrganization("default", now.AddDays(60)).Items.All(item => item.Note.Id != "stale"), "Explicit restore protects memory from repeated automatic organization");
        memory.Update("stable", "我喜欢观测星空", ChatMemoryQuality.Important);
        Require(ChatMemoryQuality.Assess(memory.Notes.Single(note => note.Id == "stable")).Importance == ChatMemoryQuality.Important, "User importance override is honored");
        memory.CollectCandidates("default", new[] { new ChatTurn { Id = "trivial", User = "请记住，哈哈。", Assistant = "好。" },
            new ChatTurn { Id = "durable", User = "请记住，项目代号是雾港17。", Assistant = "好。" } }, true);
        Require(!memory.Notes.Any(note => note.Text.Contains("哈哈")) && memory.Notes.Any(note => note.Text.Contains("雾港17")), "Low-value explicit filler is not automatically saved while durable project fact is");
        var analysisBatch = new ChatMemoryAnalysisBatch(new[] {
            new ChatTurn { Id = "short", User = "今天吃了苹果。", Assistant = "好。" },
            new ChatTurn { Id = "long", User = "每周都会去博物馆看矿物标本。", Assistant = "好。" },
            new ChatTurn { Id = "music1", User = "我喜欢古典乐。", Assistant = "好。" },
            new ChatTurn { Id = "music2", User = "我一直喜欢古典乐。", Assistant = "好。" }
        }, new ChatMemoryAnalysisState());
        memory.AddAnalysisCandidates("default", analysisBatch, new ChatMemoryAnalysisReply { Candidates = new List<ChatMemoryAnalysisItem> {
            new ChatMemoryAnalysisItem { Key = analysisBatch.Keys[0], Text = "用户今天吃了苹果", Evidence = "今天吃了苹果" },
            new ChatMemoryAnalysisItem { Key = analysisBatch.Keys[1], Text = "用户每周去博物馆看矿物标本", Evidence = "每周都会去博物馆看矿物标本" },
            new ChatMemoryAnalysisItem { Key = analysisBatch.Keys[2], Text = "用户喜欢古典乐", Evidence = "我喜欢古典乐" },
            new ChatMemoryAnalysisItem { Key = analysisBatch.Keys[3], Text = "用户一直喜欢古典乐", Evidence = "我一直喜欢古典乐" }
        } });
        Require(memory.Candidates.All(item => !item.Text.Contains("苹果")) && memory.Candidates.Any(item => item.Text.Contains("矿物标本")) &&
            memory.Candidates.Count(item => item.Text.Contains("古典乐")) == 1, "Semantic proposals keep durable evidence, deduplicate equivalent facts and reject transient model proposals");
        using (var session = new ChatSession(storage, new ControlledModel(), () => now))
        {
            Require(session.OrganizeMemory(true) == null, "Automatic organization is off by default");
            var panel = new ChatMemoryPanel(session);
            panel.ShowFor(session.CurrentConversation.Id, session.Conversations);
            var rows = (Panel)Get(panel, "entries");
            Require(rows.Children.Count == 50 && ((Button)Get(panel, "nextNotes")).IsEnabled, "Large memory panel renders one bounded page");
            ((Button)Get(panel, "nextNotes")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(((TextBlock)Get(panel, "notePageStatus")).Text.StartsWith("2 /"), "Next memory page is accessible");
            ((ComboBox)Get(panel, "categoryFilter")).SelectedIndex = 1;
            Require(rows.Children.Count == 1 && LogicalDescendants(rows).OfType<CheckBox>().Any(check =>
                System.Windows.Automation.AutomationProperties.GetName(check) == "以后叫我星港"), "Category filters expose stored notes");
            ((ComboBox)Get(panel, "categoryFilter")).SelectedIndex = 0;
            ((ComboBox)Get(panel, "statusFilter")).SelectedIndex = 2;
            Require(rows.Children.Count == 1 && LogicalDescendants(rows).OfType<Button>().Any(button => Equals(button.Content, "恢复归档")),
                "Archived list exposes restore action");
            session.SetAutomaticMemoryOrganization(true);
            Require(session.OrganizeMemory(true) != null && session.OrganizeMemory(true) == null &&
                storage.LoadConversationOptions("default").AutomaticMemoryOrganization, "Weekly schedule persists and does not repeat");
        }
        using (var session = new ChatSession(storage, new ControlledModel(), () => now.AddDays(8)))
            Require(session.OrganizeMemory(true) != null, "Persisted weekly schedule runs again after restart and seven days");
        var conflict = new ChatMemoryLibrary(new ChatStorage(Path.Combine(root, "organized-conflict")));
        conflict.Add("我喜欢咖啡", "default");
        string archivedId = conflict.Notes.Single().Id;
        conflict.ArchiveMemory(archivedId, "default", now);
        conflict.Add("我不喜欢咖啡", "default");
        bool rejected = false;
        try { conflict.RestoreOrganized(archivedId, "default", now); }
        catch (ChatException) { rejected = true; }
        Require(rejected && !conflict.Notes.Single(note => note.Id == archivedId).IsEnabled("default"), "Restoring an archive cannot reactivate a contradicted fact");
        Console.WriteLine("PASS memory quality, large scoped organization, retention, restore, explicit importance and weekly schedule");
    }

    static void TestAutomaticMemoryLearning()
    {
        var storage = new ChatStorage(Path.Combine(root, "auto-memory-learning"));
        var memory = new ChatMemoryLibrary(storage);
        var turns = new[] {
            new ChatTurn { Id = "a", User = "我喜欢收集琥珀标本。", Assistant = "收到" },
            new ChatTurn { Id = "b", User = "请记住，项目代号是北岸42。", Assistant = "收到" },
            new ChatTurn { Id = "c", User = "我喜欢咖啡吗？请记住我的密码是测试密码。", Assistant = "收到" },
            new ChatTurn { Id = "d", User = "我喜欢蓝莓。我不喜欢蓝莓。", Assistant = "收到" },
            new ChatTurn { Id = "task", User = "我希望你以后帮我订票。", Assistant = "收到" },
            new ChatTurn { Id = "e", User = "我喜欢受限资料。", Assistant = "收到", LocalOnlyOpening = true } };
        memory.CollectCandidates("default", turns);
        Require(memory.Notes.Count == 0, "Unattended persistence requires opt-in");
        memory.CollectCandidates("default", turns, true);
        Require(memory.Notes.Count == 2 && memory.Notes.All(note => note.Automatic && note.SourceConversationId == "default" && !string.IsNullOrEmpty(note.SourceEvidence)),
            "Only explicitly stated durable facts become automatically retrieved memory with source provenance");
        Require(memory.Candidates.Count(item => !item.Resolved) == 5 && memory.ForRequest("other", "琥珀").Count == 0,
            "Question, sensitive statement, conflicting pair and unrelated action request stay in review; restricted material and unrelated conversation stay excluded");
        memory.CollectCandidates("default", new[] { new ChatTurn { Id = "repeat", User = "我一直喜欢收集琥珀标本。", Assistant = "收到" } }, true);
        Require(memory.Notes.Count == 2, "Equivalent explicit preferences do not create repeated automatic notes");
        memory.CollectCandidates("other", new[] { new ChatTurn { Id = "new-source", User = "我一直喜欢收集琥珀标本。", Assistant = "收到" } }, true);
        Require(memory.Notes.Count == 2 && memory.ForRequest("other", "琥珀").Count == 1, "A new direct statement with its own authorization can reuse the same memory in another conversation");
        var correction = new ChatTurn { Id = "f", User = "我不喜欢收集琥珀标本。", Assistant = "收到" };
        memory.CollectCandidates("default", new[] { correction }, true);
        var pending = memory.Candidates.Single(item => item.TurnId == "f");
        Require(!pending.Resolved && memory.HasConflict(pending), "A direct contradictory statement requires review without silently overwriting the earlier note");
        memory.ResolveCandidate(pending.Id, pending.Text, true);
        Require(memory.ForConversation("default").Contains(pending.Text) && !memory.ForConversation("default").Contains("我喜欢收集琥珀标本") && memory.ForConversation("other").Contains("我喜欢收集琥珀标本"),
            "Explicit confirmation of a correction deactivates the older automatic memory only in this conversation");
        var code = memory.Notes.Single(note => note.Text.Contains("北岸42"));
        memory.Remove(code.Id);
        memory = new ChatMemoryLibrary(storage);
        memory.CollectCandidates("default", turns, true);
        Require(!memory.Notes.Any(note => note.Text.Contains("北岸42")) && !memory.Notes.Any(note => note.Text.Contains("密码")), "Removed automatic notes stay removed after history rescan and restart");
        int bulk = memory.ConfirmNonConflicting("default", memory.Candidates.Where(item => !item.Resolved && item.TurnId == "d").ToDictionary(item => item.Id, item => item.Text));
        Require(bulk == 0, "Batch confirmation leaves contradictions for individual review");
        var backfill = new ChatStorage(Path.Combine(root, "auto-memory-backfill"));
        backfill.SaveHistory(new List<ChatTurn> { new ChatTurn { Id = "existing", User = "我一直喜欢观星。", Assistant = "收到" } });
        var model = new ControlledModel();
        using (var session = new ChatSession(backfill, model))
        {
            session.SetAutomaticMemorySave(true);
            Require(session.Memory.Notes.Count == 1 && session.Memory.Notes[0].Automatic && model.Calls.Count == 0,
                "Enabling automatic memory backfills existing local history without a model request");
        }
        Console.WriteLine("PASS opt-in automatic memory, evidence, ambiguous and conflicting review, source scope, correction, batch review and durable withdrawal");
    }

    static ChatTurn RevisionTurn(string id, string user, DateTimeOffset time)
    {
        return new ChatTurn { Id = id, User = user, Assistant = "收到", UserTimeUtc = time.ToString("o"), TimeUtc = time.AddSeconds(1).ToString("o") };
    }

    static void TestMemoryRevisions()
    {
        var change = ChatFactRevision.Parse("我以前喜欢咖啡，现在不喜欢了。");
        Require(change != null && change.Current.Evidence == "我不喜欢咖啡" && change.Replaces(ChatPersonalFact.Parse("我喜欢咖啡")), "Explicit elliptical correction is normalized to the current fact");
        Require(ChatFactRevision.Parse("我以前习惯晚睡，现在改成早起。").Current.Field == "Habits" &&
            ChatFactRevision.Parse("我的研究方向从控制改为流体。").Previous.Evidence == "我的研究方向是控制" &&
            ChatFactRevision.Parse("我已经毕业了。").Current.Field == "Background", "Routine and life-stage changes have explicit structured subjects");
        Require(ChatFactRevision.Parse("如果我不再喜欢咖啡？") == null && ChatFactRevision.Parse("我以前喜欢咖啡，现在更喜欢茶。") == null &&
            ChatFactRevision.Parse("今天我不再喜欢咖啡。") == null, "Temporary, hypothetical and comparative statements are not automatic revisions");

        var storage = new ChatStorage(Path.Combine(root, "memory-versions"));
        var library = new ChatMemoryLibrary(storage);
        var now = DateTimeOffset.UtcNow.AddMinutes(1);
        var first = RevisionTurn("first", "我喜欢咖啡。", now);
        var second = RevisionTurn("second", "我不再喜欢咖啡了。", now.AddMinutes(1));
        var third = RevisionTurn("third", "我现在喜欢咖啡了。", now.AddMinutes(2));
        library.CollectCandidates("default", new[] { first }, true, true);
        var original = library.Notes.Single(); library.SetEnabled(original.Id, "other", true);
        Require(!library.ForRequest("default", second.User).Contains(original.Text), "The current explicit correction suppresses the previous fact even before its model reply");
        library.CollectCandidates("default", new[] { second }, true, true);
        var negative = library.Notes.Single(note => note.IsEnabled("default"));
        Require(negative.Text == "我不喜欢咖啡" && negative.Automatic && library.Notes.Single(note => note.Id == original.Id).IsEnabled("other") &&
            !library.Notes.Single(note => note.Id == original.Id).IsEnabled("default"), "Explicit newer correction versions an automatic note only in its authorized conversation");
        library.CollectCandidates("default", new[] { third }, true, true);
        var newest = library.Notes.Single(note => note.IsEnabled("default"));
        Require(newest.Text == "我喜欢咖啡" && newest.Id != original.Id && library.ReplacedBy(library.Notes.Single(note => note.Id == negative.Id), "default") == newest.Id,
            "A later explicit reversion is a new observation rather than resurrecting the historical note");
        library = new ChatMemoryLibrary(storage);
        library.CollectCandidates("default", new[] { first, second, third, RevisionTurn("historical", "我不再喜欢咖啡。", now.AddMinutes(-1)) }, true);
        Require(library.Notes.Single(note => note.IsEnabled("default")).Id == newest.Id && !library.IsSuspended(newest, "default"), "An older correction cannot override or suspend a newer fact on rescan");
        library.RestoreVersion(negative.Id, "default");
        Require(library.Notes.Single(note => note.IsEnabled("default")).Id == negative.Id && library.Notes.Single(note => note.Id == original.Id).IsEnabled("other"), "User restores the prior scoped version without changing another conversation");

        library.Add("我喜欢绿茶", "default");
        var manual = library.Notes.Single(note => note.Text == "我喜欢绿茶");
        var manualChange = RevisionTurn("manual-change", "我不再喜欢绿茶。", now.AddMinutes(5));
        library.CollectCandidates("default", new[] { manualChange }, true, true);
        var pending = library.Candidates.Single(candidate => candidate.TurnId == manualChange.Id);
        Require(!pending.Resolved && library.IsSuspended(manual, "default") && !library.ForRequest("default", "绿茶").Contains(manual.Text) && manual.IsEnabled("default"),
            "A newer contradiction of a manually confirmed memory is suspended pending user review, not overwritten");
        library.ResolveCandidate(pending.Id, pending.Text, false);
        Require(!library.IsSuspended(manual, "default"), "Ignoring the proposed correction re-enables the prior context");
        library.CollectCandidates("default", new[] { RevisionTurn("manual-change-2", "我现在不喜欢绿茶了。", now.AddMinutes(6)) }, true, true);
        pending = library.Candidates.Single(candidate => candidate.TurnId == "manual-change-2");
        library.ResolveCandidate(pending.Id, pending.Text, true);
        Require(library.Notes.Any(note => note.Text == "我不喜欢绿茶" && note.IsEnabled("default")) && library.ReplacedBy(library.Notes.Single(note => note.Id == manual.Id), "default") != null,
            "A single explicit confirmation retires the protected old memory and activates the correction");
        library.CollectCandidates("default", new[] { RevisionTurn("plain-1", "我喜欢木工。", now.AddMinutes(7)) }, true, true);
        var woodworking = library.Notes.Single(note => note.Text == "我喜欢木工");
        library.CollectCandidates("default", new[] { RevisionTurn("plain-2", "我不喜欢木工。", now.AddMinutes(8)) }, true, true);
        Require(library.IsSuspended(woodworking, "default") && !library.Candidates.Single(candidate => candidate.TurnId == "plain-2").Resolved, "Plain direct contradiction is recognized and held for review instead of automatic revision");
        library.CollectCandidates("default", new[] { RevisionTurn("tea-a", "我喜欢薄荷茶。", now.AddMinutes(10)) }, true, true);
        library.CollectCandidates("other", new[] { RevisionTurn("tea-b", "我喜欢薄荷茶。", now.AddMinutes(20)) }, true, true);
        library.CollectCandidates("other", new[] { RevisionTurn("tea-early", "我不再喜欢薄荷茶。", now.AddMinutes(15)) }, true);
        var mint = library.Notes.Single(note => note.Text == "我喜欢薄荷茶");
        Require(mint.IsEnabled("other") && !library.IsSuspended(mint, "other"), "A newer reaffirmation in another conversation protects that scope against older evidence");
        string transfer = Path.Combine(root, "memory-versions-export.json");
        ChatKnowledgeTransfer.Export(transfer, ChatCharacter.DefaultId, new ChatUserProfile().Normalize(), "", library.Notes);
        var exchanged = ChatKnowledgeTransfer.Read(transfer, ChatCharacter.DefaultId);
        Require(!exchanged.Memories.Any(note => library.Notes.Any(local => local.Id == note.Id && local.IsRetiredEverywhere)), "Historical-only memory versions do not enter the existing knowledge exchange package");

        var historical = new ChatMemoryLibrary(new ChatStorage(Path.Combine(root, "historical-revisions")));
        historical.CollectCandidates("default", new[] { first, second, third }, true);
        Require(historical.Notes.Count(note => note.IsEnabled("default")) == 1 && historical.Notes.Single(note => note.IsEnabled("default")).Text == "我喜欢咖啡", "Historical backfill selects the last explicit change, not the first obsolete statement");
        var habit = new ChatMemoryLibrary(new ChatStorage(Path.Combine(root, "historical-habit-guard")));
        habit.CollectCandidates("default", new[] { RevisionTurn("only-current", "我以前习惯晚睡，现在改成早起。", now.AddMinutes(2)) }, true, true);
        habit.CollectCandidates("default", new[] { RevisionTurn("older", "我习惯晚睡。", now) }, true);
        var oldHabit = habit.Candidates.Single(item => item.TurnId == "older");
        Require(!oldHabit.Resolved && habit.HasConflict(oldHabit) && !habit.Notes.Any(note => note.IsEnabled("default") && note.Text.Contains("晚睡")),
            "An explicit replacement prevents stale different-subject habit from automatically reappearing even without an archived source note");
        Console.WriteLine("PASS explicit revision parsing, chronology, scoped versioning, suspension, protected confirmation, reversion and restart");
    }

    static void TestProfileRevisions()
    {
        var storage = new ChatStorage(Path.Combine(root, "profile-versions"));
        var profile = new ChatProfileLearning(storage);
        var manual = new ChatUserProfile { PreferredName = "旧称", Interests = "咖啡\n电影" }.Normalize();
        var now = DateTimeOffset.UtcNow.AddMinutes(1);
        var initial = new[] { RevisionTurn("i1", "我喜欢观星。", now), RevisionTurn("i2", "我习惯晚睡。", now.AddSeconds(1)),
            RevisionTurn("i3", "我的研究方向是控制。", now.AddSeconds(2)) };
        profile.CollectLocal("role-a", "default", initial, ChatProfileLearning.Automatic, manual, true);
        Require(profile.Effective(manual).Habits.Contains("晚睡") && profile.Effective(manual).Background.Contains("控制"), "Habit and background are current learned profile fields");
        var oldInterest = profile.Entries.Single(item => item.Text.Contains("观星"));
        var corrections = new[] { RevisionTurn("r1", "我不再喜欢观星。", now.AddMinutes(1)),
            RevisionTurn("r2", "我以前习惯晚睡，现在改成早起。", now.AddMinutes(2)), RevisionTurn("r3", "我的研究方向从控制改为流体。", now.AddMinutes(3)) };
        profile.CollectLocal("role-a", "default", corrections, ChatProfileLearning.Automatic, manual, true);
        var effective = profile.Effective(manual);
        Require(effective.Interests.Contains("我不喜欢观星") && !effective.Interests.Contains("我喜欢观星") && effective.Habits.Contains("早起") && !effective.Habits.Contains("晚睡") && effective.Background.Contains("流体") && !effective.Background.Contains("控制"),
            "Explicit newer automatic profile corrections replace earlier preference, habit and background globally");
        Require(profile.Entries.Single(item => item.Id == oldInterest.Id).SupersededBy != null, "Previous learned version is retained for restoration");
        profile.CollectLocal("role-b", "default", new[] { RevisionTurn("old-other-role", "我现在喜欢观星了。", now.AddMinutes(-1)) }, ChatProfileLearning.Automatic, manual);
        Require(profile.Effective(manual).Interests.Contains("我不喜欢观星") && !profile.IsSuspended(profile.Entries.Single(item => item.Active && item.Text.Contains("观星")), "role-b", "default"),
            "Historical evidence from another role cannot supersede newer global profile evidence");
        var nameChange = RevisionTurn("name", "以后改叫我新称。", now.AddMinutes(4));
        profile.CollectLocal("role-a", "default", new[] { nameChange }, ChatProfileLearning.Automatic, manual, true);
        var name = profile.Entries.Single(item => item.TurnId == nameChange.Id);
        Require(!name.Resolved && profile.Effective(manual, "role-a", "default").PreferredName == "" && profile.Effective(manual, "role-b", "default").PreferredName == "旧称",
            "A protected manual nickname is temporarily hidden only in the source conversation until reviewed");
        profile.Resolve(name.Id, name.Text, true, manual);
        Require(profile.Effective(manual).PreferredName == "新称" && manual.PreferredName == "旧称", "Confirmed global correction masks only the matching old manually entered value");
        var changedManual = new ChatUserProfile { PreferredName = "手动新称", Interests = manual.Interests }.Normalize();
        Require(profile.Effective(changedManual).PreferredName == "手动新称", "A later manual edit takes priority over a previously approved overlay");
        profile.Resolve(name.Id, null, false, manual);
        Require(profile.Effective(manual).PreferredName == "旧称", "Withdrawing a confirmed correction restores the original manual value");

        var coffee = RevisionTurn("coffee", "我不再喜欢咖啡。", now.AddMinutes(5));
        profile.CollectLocal("role-a", "default", new[] { coffee }, ChatProfileLearning.Automatic, manual, true);
        var coffeeCandidate = profile.Entries.Single(item => item.TurnId == coffee.Id);
        Require(!coffeeCandidate.Resolved && profile.Effective(manual, "role-a", "default").Interests.Contains("电影") && !profile.Effective(manual, "role-a", "default").Interests.Contains("咖啡") &&
            profile.Effective(manual, "role-b", "default").Interests.Contains("咖啡"), "Suspending one contradicted manual line retains unrelated interests and other roles' profile until confirmation");
        profile.Resolve(coffeeCandidate.Id, coffeeCandidate.Text, true, manual);
        Require(profile.Effective(manual).Interests.Contains("我不喜欢咖啡") && profile.Effective(manual).Interests.Contains("电影") && manual.Interests.Contains("咖啡"), "Review updates the effective profile while retaining the old hand-written source");
        profile = new ChatProfileLearning(storage);
        profile.CollectLocal("role-a", "default", initial.Concat(corrections), ChatProfileLearning.Automatic, manual);
        Require(profile.Effective(manual).Habits.Contains("早起") && profile.Effective(manual).Interests.Contains("我不喜欢观星"), "Version decisions persist across restart and rescan");
        profile.RestoreVersion(oldInterest.Id, manual);
        Require(profile.Effective(manual).Interests.Contains("我喜欢观星") && !profile.Effective(manual).Interests.Contains("我不喜欢观星"), "An explicitly selected historical learned profile version can be restored globally");
        profile.CollectLocal("role-a", "default", new[] { RevisionTurn("writing-1", "我喜欢书法。", now.AddMinutes(10)) }, ChatProfileLearning.Automatic, manual, true);
        profile.CollectLocal("role-b", "default", new[] { RevisionTurn("writing-2", "我喜欢书法。", now.AddMinutes(20)) }, ChatProfileLearning.Automatic, manual, true);
        profile.CollectLocal("role-a", "default", new[] { RevisionTurn("writing-old", "我不再喜欢书法。", now.AddMinutes(15)) }, ChatProfileLearning.Automatic, manual);
        Require(profile.Effective(manual).Interests.Contains("我喜欢书法") && !profile.Effective(manual).Interests.Contains("我不喜欢书法"), "A later reaffirmation of an unchanged shared profile protects it from stale corrections");
        profile.CollectLocal("role-a", "default", new[] { RevisionTurn("writing-3", "我不喜欢书法。", now.AddMinutes(21)) }, ChatProfileLearning.Automatic, manual, true);
        var plain = profile.Entries.Single(item => item.TurnId == "writing-3");
        Require(!plain.Resolved && !profile.Effective(manual, "role-a", "default").Interests.Contains("我喜欢书法") && profile.Effective(manual, "role-b", "default").Interests.Contains("我喜欢书法"),
            "Direct contradictory profile evidence without clear change wording waits for confirmation and only suspends the source conversation");
        var historyOnly = new ChatProfileLearning(new ChatStorage(Path.Combine(root, "historical-profile-habit-guard")));
        historyOnly.CollectLocal("role-a", "default", new[] { RevisionTurn("current", "我以前习惯晚睡，现在改成早起。", now.AddMinutes(2)) }, ChatProfileLearning.Automatic, manual, true);
        historyOnly.CollectLocal("role-a", "default", new[] { RevisionTurn("older", "我习惯晚睡。", now) }, ChatProfileLearning.Automatic, manual);
        Require(historyOnly.Entries.Count(item => item.Active) == 1 && historyOnly.Effective(manual).Habits == "我习惯早起", "An older abandoned habit cannot re-enter the learned profile just because its subject differs from the current value");
        Console.WriteLine("PASS shared profile version chronology, habits and life facts, manual protection, scoped review, restore and restart");
    }

    static async Task TestRevisionContext()
    {
        var storage = new ChatStorage(Path.Combine(root, "revision-context"));
        storage.SaveSettings(Config());
        var now = DateTimeOffset.UtcNow.AddMinutes(1);
        storage.SaveHistory(new List<ChatTurn> { RevisionTurn("source", "我喜欢咖啡。", now) });
        var model = new ControlledModel();
        using (var session = new ChatSession(storage, model, () => now.AddMinutes(1)))
        {
            session.SetAutomaticMemorySave(true);
            session.SetProfileLearningMode(ChatProfileLearning.Automatic);
            Task<bool> analysis = session.AnalyzeMemoryAsync();
            model.Calls[0].SetResult(ChatStorage.Json().Serialize(new ChatMemoryAnalysisReply { Summary = "旧摘要：用户喜欢咖啡。", Candidates = new List<ChatMemoryAnalysisItem>(), ProfileCandidates = new List<ChatProfileProposal>() }));
            Require(await analysis, "Initial summary produced"); session.SaveApprovedSummary(session.MemoryAnalysis.Draft);
            Task reply = session.SendAsync("我不再喜欢咖啡了。");
            string prompt = model.Messages[1][0].content;
            Require(!prompt.Contains("【用户已确认的本会话历史摘要】") && !prompt.Contains("我喜欢咖啡"), "Current correction excludes stale memory, profile and approved summary before sending the request");
            model.Calls[1].SetResult("我记住你不再喜欢咖啡了。"); await reply;
            Require(session.ApprovedMemorySummary == null && session.MemoryAnalysis.Approved.Contains("旧摘要"), "Explicit change invalidates the old approved summary without deleting its original text");
            bool staleApprovalBlocked = false;
            try { session.SaveApprovedSummary(session.MemoryAnalysis.Draft); }
            catch (ChatException) { staleApprovalBlocked = true; }
            Require(staleApprovalBlocked, "A summary which predates the latest revision cannot be reapproved before the updated history is analyzed");
            Task next = session.SendAsync("你记得我的偏好吗？");
            prompt = model.Messages[2][0].content;
            Require(prompt.Contains("我不喜欢咖啡") && !prompt.Contains("我喜欢咖啡") && !prompt.Contains("【用户已确认的本会话历史摘要】"),
                "New current memory and profile enter subsequent requests without stale summary");
            model.Calls[2].SetResult("你不喜欢咖啡。"); await next;
            var memoryOnly = ChatContext.Build(session.Settings, session.History, "你记得我的偏好吗？", now, TimeZoneInfo.Utc,
                session.Memory.ForRequest("default", "你记得我的偏好吗？"))[0].content;
            Require(memoryOnly.Contains("当前记忆优先于旧摘要") && memoryOnly.Contains("我不喜欢咖啡") && !memoryOnly.Contains("我喜欢咖啡"), "Memory-only prompts also prioritize current facts over obsolete history");
            Task<bool> updated = session.AnalyzeMemoryAsync();
            model.Calls[3].SetResult(ChatStorage.Json().Serialize(new ChatMemoryAnalysisReply { Summary = "新摘要：用户不喜欢咖啡。", Candidates = new List<ChatMemoryAnalysisItem>(), ProfileCandidates = new List<ChatProfileProposal>() }));
            Require(await updated, "New summary incorporates the latest correction");
            session.SaveApprovedSummary(session.MemoryAnalysis.Draft);
            Require(session.ApprovedMemorySummary == "新摘要：用户不喜欢咖啡。", "Reanalysis permits approval of the current summary");
        }
        Console.WriteLine("PASS correction-aware current and subsequent request context and stale summary invalidation");
    }

    static async Task TestProfileLearning()
    {
        string folder = Path.Combine(root, "profile-learning");
        var shared = new ChatStorage(folder);
        var role = new ChatCharacter("profile-test", "画像测试");
        var storage = role.OpenStorage(folder);
        shared.SaveSettings(Config());
        shared.SaveUserProfile(new ChatUserProfile { PreferredName = "手填称呼" });
        var history = Enumerable.Range(0, 25).Select(i => new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "讨论记录" + i, Assistant = "收到" }).ToList();
        history[0].User = "我希望你叫我星舟。";
        history[1].User = "我喜欢天文学。";
        history[2].User = "我的研究方向是流体力学。";
        history[3].User = "休息时我常去博物馆看展览。";
        history[4].User = "我习惯先看结论。";
        history[5].User = "我希望你以后帮我订票。";
        storage.SaveHistory(history);
        var model = new ControlledModel();
        using (var session = new ChatSession(storage, model, character: role, sharedStorage: shared))
        {
            Require(session.CurrentOptions.ProfileLearningMode == ChatProfileLearning.Off && !session.CurrentOptions.AutomaticMemorySave, "New and legacy conversations start with explicit learning consent off");
            Task<bool> first = session.AnalyzeMemoryAsync();
            model.Calls[0].SetResult(ChatStorage.Json().Serialize(new ChatMemoryAnalysisReply { Summary = "已经整理了第一批。", Candidates = new List<ChatMemoryAnalysisItem>() }));
            Require(await first && session.MemoryAnalysis.AnalyzedKeys.Count == 24 && session.ProfileLearning.Entries.Count == 0, "Normal analysis does not learn the global profile without permission");
            session.SaveApprovedSummary("经核对的旧摘要");
            session.SetProfileLearningMode(ChatProfileLearning.Review);
            Require(session.ProfileLearning.Entries.Count == 4 && model.Calls.Count == 1 && !session.ProfileLearning.Entries.Any(item => item.Active),
                "Enabling profile learning backfills explicit local history with no model request or silent approval");
            var batch = new ChatMemoryAnalysisBatch(session.History, session.MemoryAnalysis, true);
            Require(batch.ProcessProfile && !batch.ProcessMemory && batch.Turns[0].Id == history[0].Id, "New profile permission catches up previously analyzed history separately");
            Task<bool> profileAnalysis = session.AnalyzeMemoryAsync();
            model.Calls[1].SetResult(ChatStorage.Json().Serialize(new ChatMemoryAnalysisReply { Summary = "", Candidates = new List<ChatMemoryAnalysisItem>(), ProfileCandidates = new List<ChatProfileProposal> {
                new ChatProfileProposal { Field = "Interests", Key = batch.Keys[3], Text = "喜欢参观博物馆", Evidence = "休息时我常去博物馆看展览" },
                new ChatProfileProposal { Field = "Interests", Key = batch.Keys[3], Text = "喜欢跳伞", Evidence = "我喜欢跳伞" } } }));
            Require(await profileAnalysis && session.MemoryAnalysis.ProfileAnalyzedKeys.Count == 24 && session.MemoryAnalysis.AnalyzedKeys.Count == 24 &&
                session.ApprovedMemorySummary == "经核对的旧摘要", "Profile backfill advances independently and preserves approved summary");
            Require(session.ProfileLearning.Entries.Any(item => item.Text == "喜欢参观博物馆") && !session.ProfileLearning.Entries.Any(item => item.Text == "喜欢跳伞") &&
                !session.ProfileLearning.Entries.Any(item => item.Active), "Candidate evidence must be a literal source quote and review mode does not alter effective profile");
            int approved = session.ConfirmProfileEntries(session.ProfileLearning.Entries.ToDictionary(item => item.Id, item => item.Text));
            Require(approved == 4 && session.EffectiveUserProfile.PreferredName == "手填称呼" && session.EffectiveUserProfile.Interests.Contains("博物馆") &&
                session.EffectiveUserProfile.Background.Contains("流体力学") && session.EffectiveUserProfile.Communication.Contains("先看结论"), "Batch review adds four compatible fields and preserves a manually entered name");
            session.SetProfileLearningMode(ChatProfileLearning.Automatic);
            Task reply = session.SendAsync("我平时喜欢制作木工模型。");
            Require(model.Messages[2][0].content.Contains("博物馆") && model.Messages[2][0].content.Contains("流体力学"), "Effective profile enters an authorized normal request");
            model.Calls[2].SetResult("记住了。"); await reply;
            var addition = session.ProfileLearning.Entries.Single(item => item.Text.Contains("木工模型"));
            Require(addition.Active && addition.Automatic && session.EffectiveUserProfile.Interests.Contains("木工模型") && session.Memory.Notes.Count == 0,
                "Automatic profile learning stores explicit new preferences independently of memory permission");
            session.ResolveProfileEntry(addition.Id, null, false);
            session.CollectCurrentMemoryCandidates();
            Require(!session.EffectiveUserProfile.Interests.Contains("木工模型"), "An explicitly withdrawn profile contribution stays withdrawn after local rescan");
            session.ResetProfileAnalysis();
            Require(session.MemoryAnalysis.ProfileAnalyzedKeys.Count == 0 && session.MemoryAnalysis.AnalyzedKeys.Count == 24 && session.ApprovedMemorySummary != null,
                "User-triggered profile reanalysis resets only the profile cursor");
            session.CreateConversation();
            Require(session.CurrentOptions.ProfileLearningMode == ChatProfileLearning.Off && session.UsesUserProfile && session.EffectiveUserProfile.Interests.Contains("博物馆"),
                "Independent new conversation inherits only the shared effective profile, not profile learning permission");
            session.SetUserProfileEnabled(false);
            Task privateReply = session.SendAsync("随便聊聊");
            Require(!model.Messages[3][0].content.Contains("博物馆"), "Disabling profile use excludes learned profile from the model request");
            model.Calls[3].SetResult("好的"); await privateReply;
        }
        var second = new ChatCharacter("another-profile-role", "另一角色");
        using (var s = new ChatSession(second.OpenStorage(folder), new ControlledModel(), character: second, sharedStorage: shared))
            Require(s.EffectiveUserProfile.Interests.Contains("博物馆") && !s.EffectiveUserProfile.Interests.Contains("木工模型") && s.UserProfile.PreferredName == "手填称呼",
                "Learned user profile, manual precedence and withdrawal survive restart and role switching");
        Console.WriteLine("PASS profile consent, evidence, historical cursor, batch review, manual precedence, automatic enrichment, withdrawal and context isolation");
    }

    static async Task TestLongHistoryMemory()
    {
        string folder = Path.Combine(root, "long-history");
        var storage = new ChatStorage(folder);
        var config = Config();
        config.HistoryRounds = 20;
        storage.SaveSettings(config);
        const string firstMessage = "第一次聊天时提到过我喜欢无糖红茶。";
        const string pinned = "用户喜欢无糖红茶。";
        storage.SaveHistory(Enumerable.Range(0, 1200).Select(index => new ChatTurn
        {
            User = index == 0 ? firstMessage : "普通闲聊第 " + index + " 轮",
            Assistant = "好的。"
        }).ToList());
        using (var session = new ChatSession(storage, new ControlledModel()))
        {
            Require(session.PrepareCurrentHistoryFolder() == folder && File.Exists(Path.Combine(folder, "history.json")),
                "The default history shortcut resolves to the actual stored history");
            session.Memory.Add(pinned, session.CurrentConversation.Id);
        }

        var model = new ControlledModel();
        using (var session = new ChatSession(new ChatStorage(folder), model))
        {
            Require(session.History.Count == 1200 && session.History[0].User == firstMessage,
                "Long local history survives reopening");
            string context = await CaptureSystemMessage(session, model);
            var messages = model.Messages.Last();
            Require(context.Contains(pinned) && messages.Count == 42 && messages.All(message => !message.content.Contains(firstMessage)) &&
                storage.LoadHistory().Count == 1201, "Pinned preferences reach the model when the old turn is out of context");

            string conversation = session.CurrentConversation.Id;
            for (int i = 0; i < 4; i++) session.Memory.Add(new string('偏', 400), conversation);
            try
            {
                session.Memory.Add(new string('好', 400), conversation);
                throw new InvalidOperationException("An oversized pin was accepted");
            }
            catch (ChatException) { }
            Require(session.Memory.Notes.Count == 5 && storage.LoadMemory().Count == 5,
                "A failed pin leaves both saved notes and permissions unchanged");
        }
        Console.WriteLine("PASS 1200 saved turns, bounded recent context, durable pinned memory and atomic budget rejection");
    }

    static async Task TestStickers()
    {
        string folder = Path.Combine(root, "stickers-test");
        var storage = new ChatStorage(folder);
        storage.SaveSettings(Config());
        File.WriteAllText(Path.Combine(folder, "draft.txt"), "旧版本的纯文本草稿");
        string sourcePath = Path.Combine(folder, "import.png");
        using (var source = AppResources.Open("ChibiHappy.png"))
        using (var target = File.Create(sourcePath)) source.CopyTo(target);
        var fake = new ControlledModel();
        string importedId;
        using (var session = new ChatSession(storage, fake))
        {
            Require(session.Draft == "旧版本的纯文本草稿" && session.DraftStickerId == null, "Text-only drafts migrate with no attachment");
            string broken = Path.Combine(folder, "broken.png");
            File.WriteAllText(broken, "not a PNG");
            try { session.Stickers.Import(broken, "损坏图片", "测试"); throw new InvalidOperationException("Invalid image was accepted"); }
            catch (ChatException) { }
            int builtInCount = session.Stickers.Entries.Count;
            var imported = session.Stickers.Import(sourcePath, "收到", "认真确认，表示已收到消息");
            importedId = imported.Id;
            Require(builtInCount == 4 && session.Stickers.Entries.Count == 5 &&
                Math.Max(session.Stickers.Image(importedId).PixelWidth, session.Stickers.Image(importedId).PixelHeight) <= 256,
                "A local PNG is normalized and added without relying on the original file");

            session.Draft = "";
            session.DraftStickerId = importedId;
            Task request = session.SendAsync(session.Draft, session.DraftStickerId);
            Require(fake.Messages[0].Last().content.Contains(imported.Meaning) && !fake.Messages[0].Last().content.Contains(sourcePath),
                "Sticker-only requests describe the sticker without including a file path");
            fake.Calls[0].SetException(new ChatException("模拟网络错误")); await request;
            Require(session.State == ChatState.Error && session.DraftStickerId == importedId && session.Draft == "", "Failed sticker-only input is recoverable");
            request = session.RetryAsync(); fake.Calls[1].SetResult("[[sticker:happy]]"); await request;
            Require(session.State == ChatState.Replied && session.Reply == "" && session.ReplyStickerId == "happy" &&
                session.History[0].UserStickerId == importedId && session.History[0].AssistantStickerId == "happy", "Sticker-only replies are stored as stable IDs");
            request = session.SendAsync("确实收到啦。", importedId);
            Require(fake.Messages[2][1].content.Contains(imported.Meaning) && fake.Messages[2][2].content.Contains("分享好消息") &&
                fake.Messages[2].Last().content.StartsWith("确实收到啦。"), "Earlier stickers and text-plus-sticker input carry descriptive context");
            fake.Calls[2].SetResult("真棒。\n[[sticker:hello]]"); await request;
            Require(session.Reply == "真棒。" && session.ReplyStickerId == "hello", "Mixed replies separate text from the marker");
            session.Draft = "这条以后发";
            session.DraftStickerId = importedId;
            session.CreateConversation();
            Require(session.DraftStickerId == null && session.Draft == "", "A sticker draft stays in its own conversation");
            session.SwitchConversation(ChatStorage.DefaultConversationId);
        }
        File.Delete(sourcePath);
        using (var restarted = new ChatSession(new ChatStorage(folder), new ControlledModel()))
        {
            Require(restarted.Draft == "这条以后发" && restarted.DraftStickerId == importedId && restarted.History.Count == 2 &&
                restarted.Stickers.Image(importedId) != null, "A restart loads both draft parts, historical IDs and the imported copy");
            File.Delete(storage.StickerImagePath(importedId));
            Require(new ChatStickerLibrary(storage).Image(importedId) == null && restarted.Stickers.Find(importedId).Name == "收到",
                "Missing artwork can fall back to its saved semantic metadata");
        }
        string id;
        Require(ChatStickerLibrary.ParseResponse("保留这句。\n[[sticker:missing]]", out id) == "保留这句。" && id == null,
            "Unknown response IDs fall back to visible text");
        Require(ChatStickerLibrary.ParseResponse("讨论 [[sticker:happy]] 字样", out id) == "讨论 [[sticker:happy]] 字样" && id == null,
            "Inline examples remain literal text");
        Console.WriteLine("PASS sticker import, semantic requests, reply parsing, retry, isolation and persistence");
    }

    static async Task TestBackup()
    {
        string folder = Path.Combine(root, "bk");
        var source = new ChatStorage(Path.Combine(folder, "src"));
        var destination = new ChatStorage(Path.Combine(folder, "dst"));
        source.SaveSettings(Config());
        source.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "旧记录问题", Assistant = "旧记录回复" } });
        string image = Path.Combine(folder, "sample.png");
        using (var asset = AppResources.Open("ChibiHappy.png"))
        using (var file = File.Create(image)) asset.CopyTo(file);
        string package = Path.Combine(folder, "data.zip");
        string customId, projectId, originalTurn;
        using (var exporting = new ChatSession(source, new ControlledModel()))
        {
            exporting.Memory.Add("只有共享记忆中才有的标记");
            customId = exporting.Stickers.Import(image, "收到", "备份表情语义").Id;
            exporting.CreateConversation();
            exporting.RenameConversation("实验记录");
            projectId = exporting.CurrentConversation.Id;
            exporting.Draft = "未发送的文字";
            exporting.DraftStickerId = customId;
            Require(await exporting.ExportBackupAsync(package) == 2, "Export includes every conversation and the live composer");
            using (var file = File.OpenRead(package))
            using (var archive = new ChatBackupArchive(file))
            {
                var original = archive.ReadConversation(archive.Manifest.Conversations.Single(entry => entry.Id != projectId));
                originalTurn = original.Turns[0].Id;
                var project = archive.ReadConversation(archive.Manifest.Conversations.Single(entry => entry.Id == projectId));
                Require(archive.Manifest.Version == 1 && archive.Manifest.Attachments.Single().Id == customId &&
                    project.Draft.Text == "未发送的文字" && project.Draft.StickerId == customId, "The versioned stream exposes draft and attachment records");
            }
            using (var file = File.OpenRead(package))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                Require(zip.Entries.Count == 4 && zip.Entries.All(entry => entry.FullName == "manifest.json" ||
                    entry.FullName.StartsWith("conversations/") || entry.FullName.StartsWith("stickers/")), "The archive excludes settings, credentials and shared memory");
            Require((await exporting.RestoreBackupAsync(package)).Added == 0, "Restoring the unchanged backup to its origin adds nothing");
            await exporting.ExportBackupAsync(package);
            using (var file = File.OpenRead(package))
            using (var archive = new ChatBackupArchive(file))
                Require(archive.ReadConversation(archive.Manifest.Conversations.Single(entry => entry.Id != projectId)).Turns[0].Id == originalTurn,
                    "A second export gives the legacy turn the same portable identity");
        }

        destination.SaveSettings(Config());
        destination.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "已有本机记录", Assistant = "保持这份记录" } });
        destination.SaveConversationTitle(new ChatConversation(projectId, "本机实验记录"));
        destination.SaveSticker(new ChatSticker { Id = customId, Name = "本机同标识表情", Meaning = "本机定义" }, source.ReadBackupStickerImage(customId));
        using (var receiving = new ChatSession(destination, new ControlledModel()))
        {
            var imported = await receiving.RestoreBackupAsync(package);
            Require(imported.Added == 2 && imported.Copies == 1 && receiving.Conversations.Count == 4 &&
                receiving.CurrentConversation.Id == ChatStorage.DefaultConversationId && receiving.History[0].User == "已有本机记录",
                "Restore adds copies for conflicts and leaves the current local conversation intact");
            var copy = receiving.Conversations.Single(item => item.Title == "实验记录（恢复）");
            receiving.SwitchConversation(copy.Id);
            string copiedSticker = receiving.DraftStickerId;
            Require(receiving.Draft == "未发送的文字" && copiedSticker != customId && receiving.Stickers.Find(copiedSticker).Name == "收到" &&
                receiving.Stickers.Find(customId).Name == "本机同标识表情" && receiving.Stickers.Image(copiedSticker) != null,
                "Conflicting stickers get their own ID and the copied draft points to the right image");
            receiving.SwitchConversation(ChatStorage.DefaultConversationId);
            var again = await receiving.RestoreBackupAsync(package);
            Require(again.Added == 0 && again.Skipped == 2 && receiving.Conversations.Count == 4, "Restoring the same snapshot again is idempotent");
        }

        string damaged = Path.Combine(folder, "damaged.zip");
        File.Copy(package, damaged);
        using (var file = File.Open(damaged, FileMode.Open))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Update))
        {
            string entryPath = "conversations/" + projectId + ".json";
            zip.GetEntry(entryPath).Delete();
            using (var writer = new StreamWriter(zip.CreateEntry(entryPath).Open())) writer.Write("{\"broken\":true}");
        }
        var empty = new ChatStorage(Path.Combine(folder, "empty"));
        try { new ChatBackupService(empty).Restore(damaged); throw new InvalidOperationException("Corrupt backup was accepted"); }
        catch (ChatException e) { Require(e.Message.Contains("校验"), "Corrupt content reports failed validation"); }
        Require(empty.LoadConversations().Count == 1 && empty.LoadStickers().Count == 0, "A damaged late entry makes the whole restore stop before publishing data");
        Console.WriteLine("PASS backup version and identity, draft and attachments, restore without overwrite, repeat import and corrupt archive isolation");
    }

    static async Task TestFolderSync()
    {
        string folder = Path.Combine(root, "sync");
        string exchange = Path.Combine(folder, "share");
        Directory.CreateDirectory(exchange);
        string package = Path.Combine(exchange, ChatFolderSyncTransport.FileName);
        var aStorage = new ChatStorage(Path.Combine(folder, "a"));
        var bStorage = new ChatStorage(Path.Combine(folder, "b"));
        aStorage.SaveSettings(Config());
        bStorage.SaveSettings(Config());
        string png = Path.Combine(folder, "sticker.png");
        using (var resource = AppResources.Open("ChibiHappy.png"))
        using (var image = File.Create(png)) resource.CopyTo(image);
        var aModel = new ControlledModel();
        var bModel = new ControlledModel();
        using (var a = new ChatSession(aStorage, aModel))
        using (var b = new ChatSession(bStorage, bModel))
        {
            a.CreateConversation();
            a.RenameConversation("双端实验");
            string shared = a.CurrentConversation.Id;
            string aSticker = a.Stickers.Import(png, "同步表情", "收到").Id;
            string bSticker = b.Stickers.Import(png, "同步表情", "收到").Id;
            Require(aSticker != bSticker, "The two devices start with independent attachment IDs");
            await SendSyncTurn(a, aModel, "第一轮", "开始", aSticker);
            a.Draft = "甲端草稿只在本地";
            Require((await a.SyncFolderAsync(exchange)).Published, "The first device publishes its conversation");
            File.Copy(package, Path.Combine(output, "web-sync-initial.zip"), true);
            b.Draft = "乙端默认对话草稿";
            Require((await b.SyncFolderAsync(exchange)).UpdatedConversations == 1 && b.Draft == "乙端默认对话草稿",
                "The other device imports the conversation and keeps its local draft");
            b.SwitchConversation(shared);
            Require(b.Draft == "" && b.History[0].UserStickerId == bSticker && bStorage.LoadStickers().Count == 1,
                "An existing identical sticker is reused, and the remote draft stays out of the exchange");
            await SendSyncTurn(a, aModel, "甲端追加", "甲端回答");
            await SendSyncTurn(b, bModel, "乙端追加", "乙端回答");
            a.Draft = "甲端未发送";
            b.Draft = "乙端未发送";
            a.RenameConversation("实验补充");
            await b.SyncFolderAsync(exchange);
            await a.SyncFolderAsync(exchange);
            await b.SyncFolderAsync(exchange);
            Require(a.History.Select(turn => turn.Id).SequenceEqual(b.History.Select(turn => turn.Id)) && a.History.Count == 3 &&
                a.Draft == "甲端未发送" && b.Draft == "乙端未发送" && b.CurrentConversation.Title == "实验补充",
                "Independent messages converge and title changes propagate with device-private drafts");
            var again = await a.SyncFolderAsync(exchange);
            Require(!again.Published && again.UpdatedConversations == 0 && a.LastSyncFolder == exchange, "A repeat sync leaves both snapshots unchanged");
            File.Copy(package, Path.Combine(output, "web-sync-updated.zip"), true);

            var altered = bStorage.LoadHistory(shared);
            altered.Single(turn => turn.User == "甲端追加").Assistant = "乙端改写的回答";
            bStorage.SaveHistory(altered, shared);
            await b.SyncFolderAsync(exchange);
            await a.SyncFolderAsync(exchange);
            Require(a.History.Count == 4 && a.History.Count(turn => turn.ConflictedFromId != null) == 1 &&
                a.History.Any(turn => turn.Assistant == "甲端回答") && a.History.Any(turn => turn.Assistant == "乙端改写的回答"),
                "Divergent content under one ID keeps both versions and marks one conflict copy");
            Require(!(await b.SyncFolderAsync(exchange)).Published && b.History.Count == 4, "Conflict copies converge without multiplying");
            File.Copy(package, Path.Combine(output, "web-sync-conflict.zip"), true);

            a.ClearHistory();
            Require(a.History.Count == 0 && aStorage.LoadSyncState(shared, true).DeletedTurnIds.Count == 3,
                "Clearing records the original IDs behind visible variants");
            await SendSyncTurn(b, bModel, "离线新增", "这是另一端尚未见过的消息");
            await a.SyncFolderAsync(exchange);
            await b.SyncFolderAsync(exchange);
            await a.SyncFolderAsync(exchange);
            Require(a.History.Count == 1 && b.History.Count == 1 && a.History[0].User == "离线新增" && b.History[0].User == "离线新增",
                "Tombstones block old records, while unknown concurrent additions survive");
            File.Copy(package, Path.Combine(output, "web-sync-cleared.zip"), true);
            using (var file = File.Open(package, FileMode.Open))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Update))
            {
                string entry = "conversations/" + shared + ".json";
                zip.GetEntry(entry).Delete();
                using (var writer = new StreamWriter(zip.CreateEntry(entry).Open())) writer.Write("{}");
            }
            File.Copy(package, Path.Combine(output, "web-sync-corrupt.zip"), true);
            try { await a.SyncFolderAsync(exchange); throw new InvalidOperationException("Corrupt sync package was accepted"); }
            catch (ChatException e) { Require(e.Message.Contains("校验"), "Corrupt sync snapshot is reported"); }
            Require(aStorage.LoadHistory(shared).Single().User == "离线新增" && a.History.Count == 1, "Corrupt media cannot modify the active chat");
        }
        Console.WriteLine("PASS two-profile folder sync, attachment reuse, draft privacy, convergence, conflict copies, tombstones and corrupt-package rejection");
    }

    private static async Task SendSyncTurn(ChatSession session, ControlledModel model, string prompt, string answer, string sticker = null)
    {
        Task request = session.SendAsync(prompt, sticker);
        model.Calls.Last().SetResult(answer);
        await request;
    }

    static void TestWebDav()
    {
        const string secret = "webdav-fixture-secret";
        var options = new ChatWebDavSettings { Address = "https://example.test/Remote%20Folder", UserName = "fixture", Password = secret };
        string folder = Path.Combine(root, "dav");
        var a = new ChatStorage(Path.Combine(folder, "a"));
        var b = new ChatStorage(Path.Combine(folder, "b"));
        a.SaveWebDavSettings(options);
        string settingsFile = Path.Combine(folder, "a", "webdav-settings.json");
        Require(!File.ReadAllText(settingsFile).Contains(secret) && string.IsNullOrEmpty(a.LoadWebDavSettings().Password),
            "WebDAV passwords are not persisted by default");
        options.RememberPassword = true;
        a.SaveWebDavSettings(options);
        Require(!File.ReadAllText(settingsFile).Contains(secret) && a.LoadWebDavSettings().Password == secret &&
            a.LoadWebDavSettings().Address.EndsWith("/Remote%20Folder/"), "Optional DPAPI persistence and collection URL normalization");
        options.RememberPassword = false;
        a.SaveWebDavSettings(options);
        Require(string.IsNullOrEmpty(a.LoadWebDavSettings().ProtectedPassword), "Turning off remember removes stored password material");
        foreach (string address in new[] { "http://example.test/dav/", "https://name:key@example.test/dav/", "https://example.test/dav/?token=value" })
        {
            try { new ChatWebDavSettings { Address = address }.Validate(); throw new InvalidOperationException("Unsafe address was accepted"); }
            catch (ChatException) { }
        }

        string id = Guid.NewGuid().ToString("N");
        var first = new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "记录一", Assistant = "已收到" };
        a.SaveConversationTitle(new ChatConversation(id, "WebDAV 测试"));
        a.SaveHistory(new List<ChatTurn> { first }, id);
        a.SaveDraft("片段只能留在本机", id);
        string auth = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("fixture:" + secret));
        using (var server = new WebDavFixture(auth))
        {
            using (var probe = new ChatWebDavTransport(options, () => new MemoryStream(), server, false)) probe.CheckCollection();
            Require(server.Reads == 0 && server.Writes == 0 && server.Probes == 1 && server.SawDepthZero,
                "Connection testing only issues a depth-zero PROPFIND");
            Func<ChatStorage, ChatSyncResult> sync = store => new ChatSyncService(store).SynchronizeWithRetry(
                () => new ChatWebDavTransport(options, store.OpenSyncScratch, server, false));
            Require(sync(a).Published && server.Probes == 2 && server.SawCreateCondition && server.Accepted == 1 &&
                server.LastUrl.EndsWith("/Remote%20Folder/sparxie-chat-sync.zip"), "First publication checks the folder and creates with If-None-Match");
            Require(sync(b).UpdatedConversations == 1 && !b.LoadHistory(id).Any(turn => turn.User.Contains("片段")) &&
                b.LoadDraft(id) == "" && a.LoadDraft(id) == "片段只能留在本机", "A second profile pulls the same chat without receiving drafts");

            var mine = new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "甲端追加", Assistant = "甲端回答" };
            var theirs = new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "乙端同时追加", Assistant = "乙端回答" };
            a.SaveHistory(new List<ChatTurn> { first, mine }, id);
            using (var download = new MemoryStream(server.Bytes))
            using (var original = new ChatBackupArchive(download, true))
            using (var competitor = new MemoryStream())
            {
                var conversation = original.ReadConversation(original.Manifest.Conversations.Single());
                conversation.Turns.Add(theirs);
                ChatBackupArchive.Write(competitor, new[] { conversation }, _ => null, _ => null, true);
                server.Competing = competitor.ToArray();
            }
            int reads = server.Reads;
            Require(sync(a).Published && server.Rejected == 1 && server.Accepted == 2 && server.Reads - reads == 2 && server.SawReplaceCondition,
                "A failed If-Match causes a fresh GET, merge and conditional retry");
            Require(a.LoadHistory(id).Count == 3 && a.LoadHistory(id).Any(turn => turn.Id == theirs.Id), "The concurrent cloud addition survives the retry");
            Require(sync(b).UpdatedConversations == 1 && b.LoadHistory(id).Count == 3 && !sync(b).Published, "Pull and repeat sync converge without extra writes");

            server.WeakEtag = true;
            var unsent = b.LoadHistory(id);
            unsent.Add(new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "未上传", Assistant = "仍保存在本机" });
            b.SaveHistory(unsent, id);
            int writes = server.Writes;
            try { sync(b); throw new InvalidOperationException("Weak ETag was accepted for a PUT"); }
            catch (ChatException e) { Require(e.Message.Contains("ETag"), "Weak validators report a safe compatibility failure"); }
            Require(server.Writes == writes && b.LoadHistory(id).Count == 4, "A missing strong validator blocks uploads and keeps local data");

            server.WeakEtag = false;
            server.ForceConflict = true;
            writes = server.Writes;
            try { sync(b); throw new InvalidOperationException("Perpetual conflicts were accepted"); }
            catch (ChatException e) { Require(e.Message.Contains("多次更新"), "Conflicts eventually stop and report a retryable error"); }
            Require(server.Writes - writes == 3 && server.Accepted == 2, "Retry is bounded and never overwrites failed versions");
            server.ForceConflict = false;

            using (var wrong = new ChatWebDavTransport(new ChatWebDavSettings { Address = options.Address, UserName = "fixture", Password = "wrong" },
                () => new MemoryStream(), server, false))
            {
                try { wrong.CheckCollection(); throw new InvalidOperationException("Invalid credentials were accepted"); }
                catch (ChatException e) { Require(e.Message.Contains("认证") && !e.Message.Contains(secret) && !e.Message.Contains("wrong"), "Authentication errors omit credentials"); }
            }
            server.Redirect = true;
            using (var redirect = new ChatWebDavTransport(options, () => new MemoryStream(), server, false))
            {
                try { redirect.OpenSnapshot(); throw new InvalidOperationException("Redirect was accepted"); }
                catch (ChatException e) { Require(e.Message.Contains("跳转"), "Redirects are reported for explicit endpoint setup"); }
            }
        }
        Console.WriteLine("PASS WebDAV fixture, read-only probing, DPAPI configuration, conditional creation, safe retry, pull and credential errors");
    }

    static void TestProactiveChat()
    {
        var defaultProactive = new ChatProactiveSettings();
        Require(defaultProactive.IsQuiet(23) && defaultProactive.IsQuiet(7) && !defaultProactive.IsQuiet(8),
            "The default quiet period spans midnight and ends at the configured hour");
        string folder = Path.Combine(root, "proactive");
        string prefs = Path.Combine(folder, "pet.txt");
        string chat = Path.Combine(folder, "Chat");
        var shared = new ChatStorage(chat);
        shared.SaveSettings(Config());
        var storage = ChatCharacter.Sparxie.OpenStorage(chat);
        storage.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "私有的历史消息", Assistant = "私有回复" } });
        var pet = new PetWindow(prefs); pet.Show(); Pump(30);
        Require(Get(pet, "chat") == null, "Startup creates no chat controller when proactive chat is disabled");
        var fake = new ControlledModel();
        var clock = new DateTimeOffset(new DateTime(2026, 6, 14, 11, 50, 0));
        var session = new ChatSession(storage, fake, delegate { return clock; }, sharedStorage: shared);
        session.Memory.Add("私有记忆也只属于普通请求。");
        session.Memory.SetEnabled(session.Memory.Notes[0].Id, session.CurrentConversation.Id, true);
        Func<PetChatAnchor> anchor = delegate { return (PetChatAnchor)CallResult(pet, "ChatAnchor"); };
        var controller = new ChatController(pet, anchor, session, new ControlledModel(),
            delegate { return (ProactiveAvailability)CallResult(pet, "GetProactiveAvailability"); });
        typeof(PetWindow).GetField("chat", Flags).SetValue(pet, controller);
        Await(controller.CheckProactiveAsync());
        Require(fake.Calls.Count == 0, "An off setting never issues a proactive model request");

        controller.OpenSettings(); Pump(30);
        var settings = (ChatSettingsWindow)Get(controller, "settings");
        ClickButton(settings, "主动搭话"); Pump(30);
        var enabled = (CheckBox)Get(settings, "proactiveEnabled");
        Require(enabled.IsChecked == false, "The proactive switch defaults to off");
        enabled.IsChecked = true;
        var interval = (TextBox)Get(settings, "proactiveInterval");
        interval.Text = "";
        ClickButton(settings, "模型连接"); ClickButton(settings, "获取模型列表"); Pump(20);
        Require(((ComboBox)Get(settings, "availableModels")).IsVisible, "Model lookup works with another page's unfinished input");
        ClickButton(settings, "主动搭话");
        interval.Text = "5";
        ((TextBox)Get(settings, "quietStart")).Text = "11";
        ((TextBox)Get(settings, "quietEnd")).Text = "12";
        var choices = (Dictionary<string, CheckBox>)Get(settings, "proactiveTopics");
        foreach (var choice in choices) choice.Value.IsChecked = choice.Key == "study" || choice.Key == "gossip";
        Call(settings, "Save"); Pump(25);
        Require(shared.HasProactiveConsent() && session.Settings.Proactive.DailyLimit == 2, "Settings save consent, topics and the daily cap");
        session.TopicLibrary.Import(ChatTopicLibrary.ManualId, ChatTopicLibrary.ManualName, new[]
        {
            new ChatTopicMaterial { Id = "proactive-1", Title = "测试科研话题", Excerpt = "测试用：分享一个小技巧", Topics = new[] { "study" } }
        }, clock);
        session.TopicLibrary.SaveSettings(new ChatTopicLibrarySettings { Enabled = true });
        clock = clock.AddMinutes(5);
        Await(controller.CheckProactiveAsync());
        Require(fake.Calls.Count == 0, "Quiet hours block a due request");
        clock = clock.AddMinutes(5);
        Call(pet, "StartCountdown", TimeSpan.FromHours(1));
        Await(controller.CheckProactiveAsync());
        Require(fake.Calls.Count == 0, "A running countdown defers the request");
        typeof(PetWindow).GetField("deadline", Flags).SetValue(pet, null);
        clock = clock.AddMinutes(1);
        Await(controller.CheckProactiveAsync());
        Require(fake.Calls.Count == 0, "The pet must remain available for the interval before sending");

        clock = clock.AddMinutes(4);
        var animator = (PetIdleAnimator)Get(pet, "idleAnimator");
        Require(animator.PlayNow(), "Test starts a normal idle action");
        Await(controller.CheckProactiveAsync());
        Require(fake.Calls.Count == 0, "A due opening waits for an automatic action to finish");
        animator.Cancel();
        Require((DateTimeOffset)Get(controller, "nextOpening") <= clock,
            "An automatic action does not restart the full proactive interval");
        clock = clock.AddSeconds(15);
        Task attempt = controller.CheckProactiveAsync();
        Require(!animator.PlayNow(), "An automatic action cannot interrupt a pending opening request");
        var prompt = fake.Messages[0];
        Require(prompt.Count == 2 && prompt[1].content.Contains("知识、技能与科研") && prompt[1].content.Contains("测试用：分享一个小技巧") &&
            prompt.All(message => !message.content.Contains("私有")), "The proactive opening uses one matching excerpt and no private history or memory");
        fake.Calls[0].SetResult("搭档，最近学到什么值得分享的小技巧？");
        Await(attempt); Pump(30);
        var bubble = (ChatBubbleWindow)Get(controller, "bubble");
        Require(bubble.IsVisible && !bubble.ShowActivated && bubble.Kind == ChatBubbleKind.Opening && session.History.Count == 1,
            "The temporary opening uses a non-activating bubble and is not logged before acceptance");
        Require(LogicalDescendants(bubble).OfType<TextBlock>().Any(block => block.Text.Contains("测试科研话题")),
            "The opening bubble displays the selected material source");
        SaveImage(bubble, "chat-proactive-opening.png");
        ClickButton(bubble, "稍后"); Pump(20);
        clock = clock.AddMinutes(5);
        Await(controller.CheckProactiveAsync());
        Require(fake.Calls.Count == 1 && !bubble.IsVisible && session.History.Count == 1, "Snoozing defers another call and keeps the transcript intact");

        clock = clock.AddMinutes(5);
        attempt = controller.CheckProactiveAsync();
        Require(fake.Messages[1][1].content.Contains("八卦"), "Openers rotate among selected topics");
        fake.Calls[1].SetResult("搭档，最近有没有听到什么趣事？");
        Await(attempt); Pump(20);
        ClickButton(bubble, "聊两句"); Pump(20);
        Require(bubble.Kind == ChatBubbleKind.Input && session.History.Count == 2 && storage.LoadHistory().Last().IsOpening,
            "Accepting saves an assistant-only opening and brings up the ordinary conversation");
        Task reply = session.SendAsync("说来听听");
        Require(fake.Messages[2].Any(message => message.role == "assistant" && message.content.Contains("趣事")) &&
            fake.Messages[2].All(message => message.role != "user" || message.content != ""), "Ordinary follow-up includes the opener without a fake user message");
        fake.Calls[2].SetResult("我先听你说。"); Await(reply);
        controller.Conceal();
        clock = clock.AddMinutes(5);
        Await(controller.CheckProactiveAsync());
        Require(fake.Calls.Count == 3, "The daily cap applies only to proactive requests");
        using (var reopened = new ChatSession(ChatCharacter.Sparxie.OpenStorage(chat), new ControlledModel(), delegate { return clock; }, sharedStorage: shared))
        {
            Task<string> capped = reopened.GenerateOpeningAsync(ChatTopic.Next(reopened.Settings.Proactive, null), CancellationToken.None);
            Await(capped);
            Require(capped.Result == null, "The quota persists across session restarts");
        }

        clock = clock.AddDays(1);
        attempt = controller.CheckProactiveAsync();
        fake.Calls[3].SetException(new ChatException("模拟开场失败"));
        Await(attempt);
        Require(!bubble.IsVisible, "A failed background call does not surface a chat error");
        clock = clock.AddMinutes(5);
        attempt = controller.CheckProactiveAsync();
        Require(fake.Calls.Count == 5, "Failure leaves the next scheduled attempt available when budget remains");
        var disabled = session.Settings.Snapshot(); disabled.Proactive.Enabled = false; session.SaveSettings(disabled);
        fake.Calls[4].SetResult("关闭后的迟到开场");
        Await(attempt); Pump(25);
        Require(!bubble.IsVisible && session.History.Count == 3, "Turning off suppresses an in-flight opening and preserves history");
        clock = clock.AddMinutes(10);
        Await(controller.CheckProactiveAsync());
        Require(fake.Calls.Count == 5, "The timer stops making calls once disabled");
        var restart = disabled.Snapshot(); restart.Proactive.Enabled = true; session.SaveSettings(restart);
        clock = clock.AddMinutes(5);
        Await(controller.CheckProactiveAsync());
        Require(fake.Calls.Count == 5, "Failed and cancelled calls both count toward the persisted cap");
        pet.Close(); Pump(30);

        pet = new PetWindow(prefs); pet.Show(); Pump(30);
        Require(Get(pet, "chat") != null && ((ChatSession)Get(Get(pet, "chat"), "session")).Settings.Proactive.Enabled,
            "The production startup route restores saved consent without requiring the chat window to open");
        pet.Close(); Pump(30);
        Console.WriteLine("PASS proactive opt-in, quiet hours, countdown gate, rotation, snooze, acceptance, persistent quota and cancellation");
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
        ClickButton(emptyFull, "备份与恢复"); Pump(20);
        Require(LogicalDescendants(emptyFull).OfType<Button>().Any(button => button.IsVisible && Equals(button.Content, "导出备份")) &&
            LogicalDescendants(emptyFull).OfType<Button>().Any(button => button.IsVisible && Equals(button.Content, "恢复备份")) &&
            LogicalDescendants(emptyFull).OfType<Button>().Any(button => button.IsVisible && Equals(button.Content, "同步到文件夹")) &&
            LogicalDescendants(emptyFull).OfType<Button>().Any(button => button.IsVisible && Equals(button.Content, "打开聊天记录文件夹")),
            "History folder, backup, restore and sync can be reached from the complete chat window");
        SaveImage(emptyFull, "chat-backup.png");
        ClickButton(emptyFull, "WebDAV 同步"); Pump(25);
        var webDav = LogicalDescendants(emptyFull).OfType<ChatWebDavPanel>().Single();
        Require(webDav.IsVisible && LogicalDescendants(webDav).OfType<PasswordBox>().Single().Password == "" &&
            LogicalDescendants(webDav).OfType<Button>().Any(button => button.IsVisible && Equals(button.Content, "测试读取")),
            "The WebDAV panel opens from chat without a saved password and exposes a separate read-only test");
        SaveImage(emptyFull, "chat-webdav.png");
        ClickButton(emptyFull, "WebDAV 同步");
        ClickButton(emptyFull, "备份与恢复");
        Require(emptyFull.IsVisible && session.History.Count == 0 &&
            ((Panel)Get(emptyFull, "messages")).Children.Count == 1,
            "First full conversation opens with an empty-history hint");
        session.SaveSettings(config); Pump(20);
        Require(emptyFull.IsVisible, "Empty conversation can refresh before its first message");
        Call(controller, "SwitchToBubble"); Pump(30);
        var input = (TextBox)Get(bubble, "input");
        Require(input.Template.FindName("Zero", input) == null, "Chat input must not inherit numeric zero watermark");
        input.Text = "我喜欢喝茶。今天忙了一天，有点累。"; Pump(30);
        SaveImage(bubble, "chat-input.png");
        Task request = session.SendAsync(input.Text); Pump(60);
        Require(bubble.Kind == ChatBubbleKind.Thinking, "Thinking bubble while waiting");
        SaveImage(bubble, "chat-thinking.png");
        fake.Calls[0].SetResult("搭档，今天辛苦啦。先喝口水，休息两分钟，我陪你慢慢来。\n要不要先挑一件最轻松的小事？");
        Await(request); Pump(40);
        Require(bubble.Kind == ChatBubbleKind.Reply, "Reply replaces thinking bubble");
        Require(session.PendingMemoryCount == 1 && LogicalDescendants(bubble).OfType<TextBlock>().Any(block => block.Text.Contains("1 条待确认记忆")),
            "A locally extracted candidate is visible as a review reminder in the reply bubble");
        Require(((TextBlock)Get(bubble, "title")).Text == "火花说", "Character label is Sparxie");
        SaveImage(bubble, "chat-reply.png");
        var reply = (TextBox)Get(bubble, "reply"); reply.Select(0, 2);
        Pump(1250);
        Require(bubble.IsVisible, "Selected reply pauses auto hide"); reply.Select(0, 0);
        CheckRunner.Until(() => !bubble.IsVisible, "Reply did not auto-hide");
        Require(!bubble.IsVisible, "Reply auto hides after interval");
        controller.Open(); Pump(20); input = (TextBox)Get(bubble, "input"); input.Text = "计时结束也要保留这段草稿。";
        var previousReply = (TextBox)Get(bubble, "reply");
        Require(previousReply.IsVisible && previousReply.IsReadOnly && previousReply.Text == session.Reply && input.IsVisible,
            "Reopening after timed dismissal shows the latest reply above the composer");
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
        Call(pet, "StartCountdown", TimeSpan.FromSeconds(1)); CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000);
        Require((bool)Get(pet, "alerting") && pet.Topmost && !bubble.IsVisible, "Timer alert takes visual priority");
        Require(session.Draft.Contains("草稿"), "Timer alert retains draft");
        Call(pet, "StopAlert"); Pump(40);
        Require(bubble.IsVisible && bubble.Kind == ChatBubbleKind.Input && ((TextBox)Get(bubble, "input")).Text.Contains("草稿"), "Draft returns after acknowledging timer");
        Require(((TextBox)Get(bubble, "reply")).Text == previousReply.Text, "Timer alert also restores the previous reply beside the draft");
        Call(controller, "SwitchToFull"); Pump(40);
        var full = (ChatWindow)Get(controller, "full");
        Require(full.IsVisible && !bubble.IsVisible && session.History.Count == 1, "Full view shares conversation");
        SaveImage(full, "chat-full.png");
        Call(controller, "SwitchToBubble"); Pump(30);
        controller.OpenSettings(); Pump(40);
        var settings = (ChatSettingsWindow)Get(controller, "settings");
        ClickButton(settings, "对话设置"); Pump(20);
        SaveImage(settings, "chat-settings.png");
        var duration = (TextBox)Get(settings, "hideSeconds");
        Require(duration.Text == "1", "Opening settings preserves the configured numeric interval");
        ClickButton(settings, "一直显示");
        Require(duration.Text == "0", "Keep-visible shortcut selects the persistent setting");
        var persona = (TextBox)Get(settings, "persona"); persona.Text = "自定义人设：温和，称呼用户为搭档。";
        Call(settings, "Save"); Pump(40);
        Require(session.DefaultPersona.StartsWith("自定义人设"), "Settings UI saves persona: " + ((TextBlock)Get(settings, "status")).Text);
        Require(storage.LoadSettings().AutoHideSeconds == 0, "Keep-visible selection is saved");
        controller.Open(); Pump(20);
        request = session.SendAsync("关闭后不要重新弹出来"); Pump(20);
        Call(pet, "OpenSettings"); Pump(30);
        var timerSettings = (TimerDialog)Get(pet, "settingsDialog");
        Require(timerSettings.IsVisible && !bubble.IsVisible && session.Busy, "Switching to timer conceals thinking without cancelling its request");
        fake.Calls[1].SetResult("后台已收到，但不重新弹出。"); Await(request); Pump(30);
        Require(!bubble.IsVisible && timerSettings.IsVisible && session.History.Count == 2, "Late successful reply stays hidden while timer settings are open");
        Call(pet, "OpenChat", false); Pump(20);
        Require(Get(pet, "settingsDialog") == null && bubble.IsVisible, "Reopening chat closes settings after a background reply");
        Require(((TextBox)Get(bubble, "reply")).Text == "后台已收到，但不重新弹出。", "Reopened composer shows the latest background reply");
        request = session.SendAsync("保持在原处");
        string longReply = string.Join("\n", Enumerable.Repeat("这是需要滚动查看的长回复。", 30));
        fake.Calls[2].SetResult(longReply); Await(request); Pump(1250);
        Require(bubble.IsVisible && bubble.Kind == ChatBubbleKind.Reply, "Persistent reply survives the previously configured timeout");
        ClickButton(bubble, "继续聊"); Pump(30);
        reply = (TextBox)Get(bubble, "reply"); input = (TextBox)Get(bubble, "input");
        Require(reply.Text == longReply && input.IsKeyboardFocusWithin &&
            reply.TranslatePoint(new Point(0, reply.ActualHeight), bubble).Y < input.TranslatePoint(new Point(0, 0), bubble).Y,
            "Continue keeps a long, scrollable reply above the focused composer");
        SaveImage(bubble, "chat-continue.png");
        ClickButton(bubble, "对话列表"); Pump(30);
        var conversationWindow = (ChatWindow)Get(controller, "full");
        Require(LogicalDescendants(conversationWindow).OfType<Button>().Any(button => Equals(button.Content, "共享记忆（1待确认）")),
            "The full chat displays the pending memory count before review");
        var picker = (ComboBox)Get(conversationWindow, "conversations");
        var fullInput = (TextBox)Get(conversationWindow, "input");
        fullInput.Text = "默认对话留着的草稿";
        ClickButton(conversationWindow, "新建对话"); Pump(30);
        Require(picker.Items.Count == 2 && session.History.Count == 0 && fullInput.Text == "", "The window opens an empty second conversation");
        Require(session.PendingMemoryCount == 0 && LogicalDescendants(conversationWindow).OfType<Button>().Any(button => Equals(button.Content, "共享记忆")),
            "A different conversation does not show the original conversation's unconfirmed candidates");
        string createdFolder = Path.Combine(root, "ui", "conversations", session.CurrentConversation.Id);
        Require(Directory.Exists(createdFolder) && !File.Exists(Path.Combine(createdFolder, "history.json")) &&
            session.PrepareCurrentHistoryFolder() == createdFolder,
            "The folder shortcut follows the selected conversation");
        ClickButton(conversationWindow, "重命名");
        ((TextBox)Get(conversationWindow, "conversationTitle")).Text = "研究笔记";
        ClickButton(conversationWindow, "保存名称"); Pump(20);
        Require(((ChatConversation)picker.SelectedItem).Title == "研究笔记", "The picker displays the saved conversation title");
        SaveImage(conversationWindow, "chat-conversations.png");
        ClickButton(conversationWindow, "会话设置"); Pump(20);
        var options = (ChatConversationPanel)Get(conversationWindow, "conversationOptions");
        var learningMode = (ComboBox)Get(options, "learningMode");
        learningMode.SelectedIndex = ChatProfileLearning.Review;
        Require(session.CurrentOptions.ProfileLearningMode == ChatProfileLearning.Review, "Profile learning mode can be selected independently in the conversation settings UI");
        ((TextBox)Get(options, "persona")).Text = "给研究笔记用的问题式语气";
        ClickButton(options, "保存性格"); Pump(20);
        Require(session.CurrentOptions.Persona == "给研究笔记用的问题式语气", "The full window saves persona for the active conversation");
        ClickButton(options, "编辑用户画像");
        ((TextBox)Get(options, "preferredName")).Text = "搭档";
        ((TextBox)Get(options, "background")).Text = "流体力学研究";
        ClickButton(options, "保存用户画像");
        var useProfile = (ComboBox)Get(options, "useProfile");
        Require(session.UsesUserProfile && session.UserProfile.PreferredName == "搭档" && session.UserProfile.Background == "流体力学研究",
            "The profile saved from the window applies by default");
        useProfile.SelectedIndex = 2;
        Require(!session.UsesUserProfile, "The active conversation can turn off the profile from its settings");
        useProfile.SelectedIndex = 0;
        Require(session.UsesUserProfile && !session.CurrentOptions.UseUserProfile.HasValue, "The UI restores global inheritance");
        ClickButton(conversationWindow, "返回聊天");
        ClickButton(conversationWindow, "共享记忆"); Pump(20);
        var memory = (ChatMemoryPanel)Get(conversationWindow, "memory");
        var retrievalLevel = (ComboBox)Get(memory, "retrievalLevel");
        Require(retrievalLevel.SelectedIndex == ChatMemorySearch.Balanced, "Legacy conversation defaults to balanced memory retrieval");
        retrievalLevel.SelectedIndex = ChatMemorySearch.Light;
        Require(session.MemoryRetrievalLevel == ChatMemorySearch.Light &&
            storage.LoadConversationOptions(session.CurrentConversation.Id).MemoryRetrievalLevel == ChatMemorySearch.Light,
            "Retrieval mode is independently persisted from the memory panel");
        retrievalLevel.SelectedIndex = ChatMemorySearch.Balanced;
        var automaticOrganization = (CheckBox)Get(memory, "automaticOrganization");
        Require(automaticOrganization.IsChecked == false, "Legacy conversation has organization off");
        automaticOrganization.IsChecked = true;
        automaticOrganization.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(session.CurrentOptions.AutomaticMemoryOrganization && storage.LoadConversationOptions(session.CurrentConversation.Id).AutomaticMemoryOrganization,
            "The organization switch is independently persisted from the memory panel");
        automaticOrganization.IsChecked = false;
        automaticOrganization.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var automaticSave = (CheckBox)Get(memory, "automaticSave");
        automaticSave.IsChecked = true; automaticSave.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(session.CurrentOptions.AutomaticMemorySave, "Automatic memory saving is explicitly selectable in the memory panel");
        ((TextBox)Get(memory, "editor")).Text = "讨论实验时先看对照组。";
        ClickButton(memory, "添加记忆"); Pump(20);
        var permission = LogicalDescendants(memory).OfType<CheckBox>().Single(item =>
            System.Windows.Automation.AutomationProperties.GetName(item) == "讨论实验时先看对照组。");
        Require(permission.IsChecked == false, "A new note is unchecked in the UI");
        permission.IsChecked = true;
        permission.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        SaveImage(conversationWindow, "chat-shared-memory.png");
        picker.SelectedIndex = 0; Pump(30);
        Require(!session.CurrentOptions.AutomaticMemorySave && session.CurrentOptions.ProfileLearningMode == ChatProfileLearning.Off,
            "Different conversations keep independent automatic learning settings");
        Require(LogicalDescendants(memory).OfType<CheckBox>().Single(item => System.Windows.Automation.AutomationProperties.GetName(item) == "讨论实验时先看对照组。").IsChecked == false, "The memory panel follows the new conversation's permissions");
        Require(fullInput.Text == "默认对话留着的草稿" && session.History.Count == 3, "The picker restores the previous conversation");
        var sources = (ComboBox)Get(memory, "source");
        sources.SelectedIndex = 1;
        var inherited = LogicalDescendants(memory).OfType<CheckBox>().Single(item => System.Windows.Automation.AutomationProperties.GetName(item) == "讨论实验时先看对照组。");
        inherited.IsChecked = true;
        inherited.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(session.Memory.ForConversation(ChatStorage.DefaultConversationId).Contains("讨论实验时先看对照组。"),
            "A memory can be selected from a named conversation and enabled in the current one");
        sources.SelectedIndex = 0;
        picker.SelectedIndex = 1; Pump(20);
        Require(LogicalDescendants(memory).OfType<CheckBox>().Single(item => System.Windows.Automation.AutomationProperties.GetName(item) == "讨论实验时先看对照组。").IsChecked == true, "Selecting the original conversation restores its checkmark");
        ((TextBox)Get(memory, "editor")).Text = "闲聊时称我为搭档。";
        ClickButton(memory, "添加并用于本对话"); Pump(20);
        Require(session.Memory.ForConversation(session.CurrentConversation.Id).Contains("闲聊时称我为搭档。") &&
            !session.Memory.ForConversation(ChatStorage.DefaultConversationId).Contains("闲聊时称我为搭档。"),
            "Adding and using a note applies only to the selected conversation");
        ClickButton(conversationWindow, "返回聊天");
        ClickButton(conversationWindow, "切换气泡"); Pump(30);
        Require(((TextBlock)Get(bubble, "conversationTitle")).Text == "研究笔记" && Get(bubble, "reply") == null,
            "The bubble follows the selected conversation without showing the previous reply");
        ClickButton(bubble, "表情"); Pump(20);
        var stickerButton = LogicalDescendants(bubble).OfType<Button>().Single(item =>
            System.Windows.Automation.AutomationProperties.GetName(item) == "选择表情 开心");
        SaveImage(bubble, "chat-sticker-picker.png");
        stickerButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(20);
        Require(session.DraftStickerId == "happy" && session.Draft == "", "The bubble can compose a single sticker");
        int beforeSticker = fake.Calls.Count;
        ClickButton(bubble, "发送");
        CheckRunner.Until(() => fake.Calls.Count > beforeSticker, "Sticker request was not sent");
        Require(fake.Messages.Last().Last().content.Contains("分享好消息"), "The UI sends the selected sticker as semantic context");
        fake.Calls.Last().SetResult("[[sticker:hello]]");
        CheckRunner.Until(() => !session.Busy, "Sticker response still pending");
        Require(bubble.Kind == ChatBubbleKind.Reply && Get(bubble, "reply") == null &&
            LogicalDescendants(bubble).OfType<Image>().Any(image => Equals(image.ToolTip, "打招呼")), "A sticker-only reply displays an image in the bubble");
        ClickButton(bubble, "展开"); Pump(30);
        var withStickers = (ChatWindow)Get(controller, "full");
        Require(LogicalDescendants(withStickers).OfType<Image>().Any(image => Equals(image.ToolTip, "开心")) &&
            LogicalDescendants(withStickers).OfType<Image>().Any(image => Equals(image.ToolTip, "打招呼")), "Both stickers are visible in the full transcript");
        controller.Open(); Pump(20); bubble.Close(); Pump(20);
        controller.Open(); Pump(20);
        Require(((ChatBubbleWindow)Get(controller, "bubble")).IsVisible, "Native bubble close can be reopened");
        controller.OpenSettings(); Pump(20);
        pet.Close(); Pump(30);
        Require(app.Windows.Count == 0, "Closing pet cleans chat windows");
        Console.WriteLine("PASS rendered settings/input/thinking/reply/full UI; expiry pause, placement/scale, timer priority, draft/history persistence and clean close");
    }

    static void TestCharacterChatUi()
    {
        string folder = Path.Combine(root, "role-ui");
        var storage = new ChatStorage(Path.Combine(folder, "Chat"));
        var config = Config();
        config.FullWindow = true;
        storage.SaveSettings(config);
        storage.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "旧火花消息", Assistant = "原来的回复" } });
        var pet = new PetWindow(Path.Combine(folder, "preferences.txt"));
        pet.Show(); Pump(30);
        string chat = Path.Combine(folder, "Chat");
        Require(!File.Exists(Path.Combine(chat, "history.json")) && File.Exists(Path.Combine(chat, "characters", "role-sparxie", "history.json")),
            "The production window migrates Spark history at startup");
        Call(pet, "OpenChat", false); Pump(30);
        var original = (ChatController)Get(pet, "chat");
        var window = (ChatWindow)Get(original, "full");
        ((TextBox)Get(window, "input")).Text = "留在火花的草稿";
        ClickButton(window, "角色小屋"); Pump(20);
        var room = (AppearanceDialog)Get(pet, "appearanceDialog");
        var roomRoles = (ComboBox)Get(room, "character");
        roomRoles.SelectedItem = roomRoles.Items.Cast<PetCharacterPack>().Single(r => r.id == "firefly"); Pump(40);
        var switched = (ChatController)Get(pet, "chat");
        var session = (ChatSession)Get(switched, "session");
        var otherWindow = (ChatWindow)Get(switched, "full");
        Require(!ReferenceEquals(original, switched) && !window.IsVisible && otherWindow.IsVisible &&
            otherWindow.Title == "和流萤聊天" && session.History.Count == 0 && !session.HasDraft,
            "The full chat picker opens a separate character session and window");
        Require(room.IsVisible, "Room stays open while the full chat follows the new character");
        room.Close();
        switched.OpenSettings(); Pump(25);
        var settings = (ChatSettingsWindow)Get(switched, "settings");
        var persona = LogicalDescendants(settings).OfType<TextBox>().Single(item =>
            System.Windows.Automation.AutomationProperties.GetName(item) == "默认性格");
        var address = (TextBox)Get(settings, "address");
        Require(!persona.IsVisible && address.IsVisible && ((PasswordBox)Get(settings, "key")).Password == config.ApiKey,
            "Fresh settings open on the model page with the saved credentials");
        string editedAddress = "https://example.test/edited";
        address.Text = editedAddress;
        ClickButton(settings, "对话设置"); Pump(20);
        Require(!address.IsVisible && persona.IsVisible && !persona.IsReadOnly && persona.Text == session.Character.BundledPersona,
            "The dialogue page exposes the editable role persona and hides the connection");
        persona.Text = "流萤的本地性格";
        ((CheckBox)Get(settings, "defaultUseProfile")).IsChecked = false;
        var rounds = (TextBox)Get(settings, "rounds");
        string oldRounds = rounds.Text;
        rounds.Text = "99";
        ClickButton(settings, "主动搭话"); Pump(25);
        ClickButton(settings, "保存设置"); Pump(20);
        Require(rounds.IsVisible && settings.IsVisible && ((TextBlock)Get(settings, "status")).Text.Contains("0–20"),
            "Invalid input on a hidden page opens the page needing correction");
        rounds.Text = oldRounds;
        ClickButton(settings, "主动搭话"); Pump(20);
        Require(!persona.IsVisible && !address.IsVisible && address.Text == editedAddress && ((CheckBox)Get(settings, "proactiveEnabled")).IsVisible,
            "Only the proactive page is shown and the other two pages keep their edits");
        ClickButton(settings, "话题素材库"); Pump(25);
        var editor = LogicalDescendants(settings).OfType<ChatTopicLibraryPanel>().Single();
        var nav = (ChatSettingsTabs)Get(settings, "tabs");
        var scroller = LogicalDescendants(settings).OfType<ScrollViewer>().Single(v => Equals(v.Tag, ChatSettingsPage.Proactive));
        var saveButton = LogicalDescendants(settings).OfType<Button>().Single(b => Equals(b.Content, "保存设置"));
        var navTop = nav.TranslatePoint(new Point(), settings);
        var footerTop = saveButton.TranslatePoint(new Point(), settings);
        SaveImage(settings, "chat-library-manual.png");
        Require(editor.IsVisible && !((CheckBox)Get(settings, "proactiveEnabled")).IsVisible &&
            scroller.ScrollableHeight == 0, "Topic editor replaces proactive settings and fits the page");
        ClickButton(editor, "RSS / Atom 订阅"); Pump(25);
        SaveImage(settings, "chat-library-feed.png");
        Require(((TextBox)Get(editor,"feedUrl")).IsVisible && scroller.ScrollableHeight == 0 &&
            nav.TranslatePoint(new Point(), settings) == navTop && saveButton.TranslatePoint(new Point(), settings) == footerTop,
            "Subscription editor fits without shifting navigation or Save");
        ClickButton(editor, "手动录入"); Pump(20);
        ((TextBox)Get(editor, "title")).Text = "界面手动素材";
        ((TextBox)Get(editor, "excerpt")).Text = "一段用于本机选题的摘录";
        ClickButton(editor, "保存素材"); Pump(25);
        Require(session.TopicLibrary.LoadItems(ChatTopicLibrary.ManualId).Single().Title == "界面手动素材" &&
            File.Exists(Path.Combine(chat, "topic-library", "sources", "manual", "items.json")),
            "The production settings editor saves a manual source in shared chat storage");
        ClickButton(settings, "返回主动搭话"); Pump(20);
        Require(!editor.IsVisible && ((CheckBox)Get(settings, "proactiveEnabled")).IsVisible, "Return to proactive options");
        ClickButton(settings, "保存设置"); Pump(25);
        Require(!settings.IsVisible && session.DefaultPersona == "流萤的本地性格" &&
            File.Exists(Path.Combine(chat, "characters", "role-firefly", "role-settings.json")),
            "Firefly saves its persona from the actual settings window to its own role directory");
        var appearance = (PetAppearance)Get(pet, "appearance");
        var anotherPose = appearance.Character.Appearances.First(item => item.Id != appearance.Id);
        Call(pet, "SetAppearance", anotherPose); Pump(20);
        Require(ReferenceEquals(switched, Get(pet, "chat")), "Switching pose within a character keeps the conversation live");
        PickChatCharacter(otherWindow, ChatCharacter.DefaultId); Pump(40);
        var restored = (ChatSession)Get(Get(pet, "chat"), "session");
        Require(restored.Settings.ServiceUrl == editedAddress, "Saving from another page preserves connection edits");
        Require(!restored.UsesUserProfile && !restored.Settings.DefaultUseUserProfile,
            "The global profile switch in Firefly's settings applies when returning to Sparxie");
        Require(restored.History.Single().User == "旧火花消息" && restored.Draft == "留在火花的草稿" &&
            restored.DefaultPersona == restored.Character.BundledPersona,
            "Switching back restores the existing character's history and draft");
        var returnController = (ChatController)Get(pet, "chat");
        Call(returnController, "SwitchToBubble"); Pump(25);
        var sourceBubble = (ChatBubbleWindow)Get(returnController, "bubble");
        var picker = (ChatRoleSidebar)Get(sourceBubble, "sidebar");
        var inline = picker.Trigger;
        var roles = picker.Roles;
        var heading = (TextBlock)Get(sourceBubble, "title");
        Require(inline.IsVisible && inline.ActualWidth == inline.ActualHeight &&
            heading.IsVisible && heading.Text == "和火花说句话" &&
            inline.TranslatePoint(new Point(), sourceBubble).X < heading.TranslatePoint(new Point(), sourceBubble).X &&
            Equals(roles.SelectedValue, ChatCharacter.DefaultId) && roles.Items.Count > 1,
            "Bubble has a square portrait switch beside a plain title");
        var originalWidth = sourceBubble.ActualWidth;
        var originalHeight = sourceBubble.ActualHeight;
        inline.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(60);
        CheckSidebarLayout(sourceBubble, originalWidth, originalHeight);
        SaveImage(sourceBubble, "chat-role-switch.png");
        inline.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(20);
        Require(!roles.IsVisible && Math.Abs(sourceBubble.ActualWidth - originalWidth) < 2, "Click again restores compact chat");
        CheckLongSidebar(pet);
        ((TextBox)Get(sourceBubble, "input")).Text = "刚写的火花草稿";
        PickBubbleRole(sourceBubble, "firefly");
        var quick = (ChatController)Get(pet, "chat");
        var quickBubble = (ChatBubbleWindow)Get(quick, "bubble");
        var quickSession = (ChatSession)Get(quick, "session");
        Require(!sourceBubble.IsVisible && quickBubble.IsVisible && quickBubble.Kind == ChatBubbleKind.Input &&
            quickSession.Character.Id == "firefly" && Get(quick, "full") == null && quickSession.Draft != "刚写的火花草稿" &&
            ReferenceEquals(Get(pet,"appearance"), anotherPose), "Inline switching preserves bubble mode, pose and separate drafts");
        var otherSidebar = (ChatRoleSidebar)Get(quickBubble, "sidebar");
        Require(((TextBlock)Get(quickBubble, "title")).Text == "和流萤说句话", "Plain title follows the active character");
        SaveImage(quickBubble, "chat-avatar.png");
        otherSidebar.Trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(50);
        Require(Equals(otherSidebar.Roles.SelectedValue, "firefly"), "Sidebar highlights newly selected role");
        SaveImage(quickBubble, "chat-sidebar-firefly.png");
        ((TextBox)Get(quickBubble, "input")).Text = "流萤的新草稿";
        PickBubbleRole(quickBubble, ChatCharacter.DefaultId);
        sourceBubble = (ChatBubbleWindow)Get(Get(pet,"chat"), "bubble");
        Require(((TextBox)Get(sourceBubble, "input")).Text == "刚写的火花草稿" &&
            ((ChatSession)Get(Get(pet,"chat"),"session")).History.Single().User == "旧火花消息",
            "Immediate switch back restores draft before debounce and keeps role history separate");
        ClickButton(sourceBubble, "角色小屋"); Pump(20);
        room = (AppearanceDialog)Get(pet, "appearanceDialog");
        roomRoles = (ComboBox)Get(room, "character");
        roomRoles.SelectedItem = roomRoles.Items.Cast<PetCharacterPack>().Single(r => r.id == "firefly");
        Pump(25);
        var newController = (ChatController)Get(pet, "chat");
        var newBubble = (ChatBubbleWindow)Get(newController, "bubble");
        Require(room.IsVisible && !sourceBubble.IsVisible && newBubble.IsVisible && newBubble.Kind == ChatBubbleKind.Input &&
            Get(newController, "full") == null && ((ChatSession)Get(newController, "session")).Character.Id == "firefly" &&
            ((TextBox)Get(newBubble,"input")).Text == "流萤的新草稿",
            "The role room preserves bubble mode even when the default chat mode is the full window");
        pet.Close(); Pump(25);
        Console.WriteLine("PASS character picker, room access, fixed settings tabs and footer, cross-page validation and draft persistence");
    }

    static void CheckSidebarLayout(ChatBubbleWindow bubble, double width, double height)
    {
        var side = (Border)Get(bubble, "sidebar");
        var body = (Border)Get(bubble, "normalSurface");
        var a = new Rect(side.TranslatePoint(new Point(), bubble), side.RenderSize);
        var b = new Rect(body.TranslatePoint(new Point(), bubble), body.RenderSize);
        Require(side.IsVisible && side.ActualWidth > 70 && !a.IntersectsWith(b) &&
            Math.Abs(b.Width + 16 - width) < 2 && Math.Abs(bubble.ActualHeight - height) < 2,
            "Sidebar is beside the chat without covering or resizing its contents");
    }

    static void PickBubbleRole(ChatBubbleWindow bubble, string id)
    {
        var roles = ((ChatRoleSidebar)Get(bubble, "sidebar")).Roles;
        if (!roles.IsVisible) ((ChatRoleSidebar)Get(bubble, "sidebar")).Trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(30);
        var role = roles.Items.Cast<ChatCharacter>().Single(item => item.Id == id);
        roles.ScrollIntoView(role); Pump(30);
        var row = (ListBoxItem)roles.ItemContainerGenerator.ContainerFromItem(role);
        ((Button)row.Template.FindName("Pick", row)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(50);
    }

    static void CheckLongSidebar(Window owner)
    {
        var anchor = new PetChatAnchor { WorkArea = new Rect(0,0,1100,720), Body = new Rect(20,80,220,500), Head = new Point(130,160) };
        var characters = new List<ChatCharacter> { ChatCharacter.Sparxie };
        for (int i = 1; i <= 80; i++) characters.Add(new ChatCharacter("extra-" + i, "测试角色" + i));
        string picked = null;
        using (var session = new ChatSession(new ChatStorage(Path.Combine(root, "long-sidebar")), new ControlledModel()))
        {
            var bubble = new ChatBubbleWindow(owner, session, () => anchor, delegate {}, delegate {}, delegate {},
                characters: characters, selectCharacter: id => picked = id);
            bubble.Display(ChatBubbleKind.Input, true); Pump(25);
            double w = bubble.ActualWidth, h = bubble.ActualHeight;
            ((ChatRoleSidebar)Get(bubble, "sidebar")).Trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(35);
            var side = (Border)Get(bubble, "sidebar");
            CheckSidebarLayout(bubble, w, h);
            Require(DockPanel.GetDock(side) == Dock.Right && bubble.Left >= anchor.Body.Right, "Sidebar faces right at left edge");
            var list = ((ChatRoleSidebar)side).Roles;
            Require(list.ItemContainerGenerator.ContainerFromIndex(80) == null, "Off-screen rows are virtualized");
            anchor.Body = new Rect(860,80,220,500);
            bubble.Reposition(); Pump(35);
            CheckSidebarLayout(bubble, w, h);
            Require(DockPanel.GetDock(side) == Dock.Left && bubble.Left >= 0 && bubble.Left + bubble.ActualWidth <= anchor.Body.Left + 1,
                "Sidebar flips with pet at right edge");
            PickBubbleRole(bubble, "extra-80");
            Require(picked == "extra-80" && !side.IsVisible, "Last role in a long scrolling roster can be chosen");
            bubble.Close();
        }
    }

    static void PickChatCharacter(ChatWindow window, string id)
    {
        var picker = LogicalDescendants(window).OfType<ComboBox>().Single(item =>
            System.Windows.Automation.AutomationProperties.GetName(item) == "聊天角色");
        picker.SelectedItem = picker.Items.OfType<ChatCharacter>().Single(item => item.Id == id);
        ClickButton(window, "切换角色");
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
        internal readonly List<ChatSettings> Connections = new List<ChatSettings>();
        internal TaskCompletionSource<IList<string>> PendingModels;
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        { var task = new TaskCompletionSource<string>(); Calls.Add(task); Messages.Add(messages); Connections.Add(settings); return task.Task; }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation)
        { return PendingModels == null ? Task.FromResult<IList<string>>(new[] { "fixture-model" }) : PendingModels.Task; }
        public void Dispose() { }
    }
    sealed class FixtureHandler : HttpMessageHandler
    {
        internal string Response, Url, Authorization; internal int Requests; internal bool Delay; internal HttpStatusCode Status = HttpStatusCode.OK;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Url = request.RequestUri.AbsoluteUri;
            Authorization = request.Headers.Authorization == null ? null : request.Headers.Authorization.ToString();
            Requests++;
            if (Delay) await Task.Delay(10000, cancellation);
            return new HttpResponseMessage(Status) { Content = new StringContent(Response ?? "{}") };
        }
    }

    sealed class WebDavFixture : HttpMessageHandler
    {
        private readonly string authorization;
        private int revision;
        internal byte[] Bytes, Competing;
        internal int Reads, Writes, Accepted, Rejected, Probes;
        internal bool SawDepthZero, SawCreateCondition, SawReplaceCondition, WeakEtag, ForceConflict, Redirect;
        internal string LastUrl;

        internal WebDavFixture(string authorization) { this.authorization = authorization; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            LastUrl = request.RequestUri.AbsoluteUri;
            if (request.Headers.Authorization == null || request.Headers.Authorization.ToString() != authorization)
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (Redirect) return new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://unrelated.test/") } };
            if (request.Method.Method == "PROPFIND")
            {
                Probes++;
                SawDepthZero = request.Headers.GetValues("Depth").Single() == "0";
                return new HttpResponseMessage((HttpStatusCode)207)
                {
                    Content = new StringContent("<d:multistatus xmlns:d=\"DAV:\"><d:response><d:propstat><d:prop><d:resourcetype>" +
                        "<d:collection/></d:resourcetype></d:prop></d:propstat></d:response></d:multistatus>", Encoding.UTF8, "application/xml")
                };
            }
            if (request.Method == HttpMethod.Get)
            {
                Reads++;
                if (Bytes == null) return new HttpResponseMessage(HttpStatusCode.NotFound);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Bytes),
                    Headers = { ETag = new EntityTagHeaderValue(Tag, WeakEtag) } };
            }
            if (request.Method != HttpMethod.Put) return new HttpResponseMessage(HttpStatusCode.MethodNotAllowed);
            Writes++;
            SawCreateCondition |= request.Headers.IfNoneMatch.Any(tag => tag.Tag == "*");
            SawReplaceCondition |= request.Headers.IfMatch.Any();
            if (Competing != null) { Bytes = Competing; Competing = null; revision++; }
            if (ForceConflict || (Bytes == null ? !request.Headers.IfNoneMatch.Any(tag => tag.Tag == "*") :
                !request.Headers.IfMatch.Any(tag => !tag.IsWeak && tag.Tag == Tag)))
            {
                Rejected++;
                return new HttpResponseMessage(HttpStatusCode.PreconditionFailed);
            }
            var status = Bytes == null ? HttpStatusCode.Created : HttpStatusCode.NoContent;
            Bytes = await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            revision++;
            Accepted++;
            return new HttpResponseMessage(status);
        }

        private string Tag { get { return "\"v" + revision + "\""; } }
    }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static object CallResult(object target, string name, params object[] args)
    { return target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Call(object target, string name, params object[] args) { CallResult(target, name, args); }
    static void ClickButton(DependencyObject root, string label)
    {
        var button = LogicalDescendants(root).OfType<Button>().Single(b => Equals(b.Content, label));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (DependencyObject descendant in LogicalDescendants(child)) yield return descendant;
        }
    }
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
