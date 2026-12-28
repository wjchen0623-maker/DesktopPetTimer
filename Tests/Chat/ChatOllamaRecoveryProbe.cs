using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

// Explicit opt-in. Only synthetic chat data and existing Ollama on 127.0.0.1:11434.
internal static class ChatOllamaRecoveryProbe
{
    private const string Ollama = "http://127.0.0.1:11434";
    private const string Model = "qwen2.5-coder:3b";
    private const string Prompt = "Reply with only READY";
    private const string TestKey = "synthetic-inactive-provider-key";

    private static void Main()
    {
        if (Environment.GetEnvironmentVariable("DESKTOPPET_OLLAMA_NAVIGATION_ONLY") != "1")
        {
            Run(false).GetAwaiter().GetResult();
            return;
        }
        var oldContext = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            Task run = Run(true);
            CheckRunner.Until(() => run.IsCompleted, "Ollama navigation probe did not finish", 180000);
            run.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
    }

    private static async Task Run(bool navigationOnly)
    {
        using (var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            { Timeout = Timeout.InfiniteTimeSpan })
        {
            var installed = await ModelList(http, "/api/tags");
            var entry = installed.SingleOrDefault(item => Field(item, "name") == Model);
            Require(entry != null && !HasRemoteMarker(entry), "The approved local model is not in the installed list");
            var info = await Metadata(http, "/api/show", Model);
            var details = Value(info, "details") as Dictionary<string, object>;
            var capabilities = Value(info, "capabilities") as object[];
            Require(details != null && !HasRemoteMarker(info) && !HasRemoteMarker(details) && Field(details, "format") == "gguf" &&
                capabilities != null && capabilities.Contains("completion") &&
                Regex.IsMatch(Field(info, "modelfile"), @"(?im)^FROM[ \t]+[^\r\n]*sha256-[a-f0-9]{64}[ \t\r]*$"),
                "The approved model does not have a verified local completion manifest");
            string digest = Field(entry, "digest");
            Require(digest.Length == 64, "The installed model has no stable digest");
            var running = await ModelList(http, "/api/ps");
            Require(running.All(item => Field(item, "digest") == digest), "Another model is loaded. Stop the probe to avoid displacing it");
            Console.WriteLine("PASS installed local GGUF model {0}, digest {1}, other loaded models=0, target resident before test={2}",
                Model, digest, running.Count > 0);
            if (navigationOnly)
            {
                await CheckNavigation(http, false);
                await CheckNavigation(http, true);
            }
            else await CheckSession(http);
            Require((await ModelList(http, "/api/ps")).Any(item => Field(item, "digest") == digest && !HasRemoteMarker(item)),
                "The local Ollama runner did not report the same model digest");
            Console.WriteLine("PASS Ollama reports the installed model digest after two real loopback requests");
        }
    }

    private static async Task CheckNavigation(HttpClient http, bool switchRole)
    {
        string boundary = switchRole ? "role" : "conversation";
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ollama-navigation-" + boundary);
        var shared = new ChatStorage(folder);
        var originalRole = ChatCharacter.Sparxie;
        var targetRole = switchRole ? new ChatCharacter("synthetic-second-role", "测试角色乙") : originalRole;
        var origin = originalRole.OpenStorage(folder);
        var destination = targetRole.OpenStorage(folder);
        const string targetDraft = "合成目的地草稿";
        const string targetHistory = "合成目的地历史";
        string prompt = "Reply with exactly these words: READY FOR THE " + boundary.ToUpperInvariant() + " SWITCH";
        var relay = new TcpListener(IPAddress.Loopback, 0);
        var inactive = new TcpListener(IPAddress.Loopback, 0);
        var resume = new TaskCompletionSource<bool>();
        relay.Start(); inactive.Start();
        try
        {
            shared.SaveSettings(new ChatSettings { UseLocalModel = true, ServiceUrl = Endpoint(inactive), Model = "inactive-provider", ApiKey = TestKey,
                LocalModel = new ChatLocalModelSettings { ServiceUrl = Endpoint(relay), Model = Model, StreamReplies = true, TimeoutSeconds = 100 } });
            using (var client = new ChatModelClient())
            {
                var observed = new UncooperativeStream(client);
                var original = new ChatSession(origin, observed, character: originalRole, sharedStorage: shared);
                ChatSession replacement = null;
                bool originalDisposed = false;
                try
                {
                    string destinationId = ChatStorage.DefaultConversationId;
                    if (!switchRole)
                    {
                        original.CreateConversation();
                        destinationId = original.CurrentConversation.Id;
                        original.Draft = targetDraft;
                        original.SwitchConversation(ChatStorage.DefaultConversationId);
                    }
                    else destination.SaveDraft(targetDraft);
                    destination.SaveHistory(new List<ChatTurn> { new ChatTurn { User = targetHistory, Assistant = "合成目的地回复" } }, destinationId);

                    var transfer = RelayOnce(relay, http, false, resume.Task, prompt);
                    var sending = original.SendAsync(prompt);
                    Require(await Task.WhenAny(observed.FirstText.Task, Task.Delay(75000)) == observed.FirstText.Task,
                        "No real stream text before the switch");
                    CheckRunner.Until(() => !string.IsNullOrEmpty(original.StreamingReply), "The first real chunk was not dispatched to the original session");
                    Require(original.Busy && !observed.Response.IsCompleted, "The original reply must still be streaming at the navigation boundary");

                    if (switchRole)
                    {
                        original.Dispose();
                        originalDisposed = true;
                        replacement = new ChatSession(destination, new ChatModelClient(), character: targetRole, sharedStorage: shared);
                    }
                    else original.SwitchConversation(destinationId);
                    var active = replacement ?? original;
                    await sending;
                    int chunksBeforeTail = observed.Updates;
                    string previousPreview = active.StreamingReply;
                    Require(observed.Cancellation.IsCancellationRequested && !observed.Response.IsCompleted && active.State == ChatState.Ready,
                        "Navigation cancels the old session wait before the tail is released");
                    resume.TrySetResult(true);
                    await transfer;
                    string completed = await observed.Response;
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    Require(!string.IsNullOrWhiteSpace(completed) && observed.Updates > chunksBeforeTail && active.StreamingReply == previousPreview,
                        "Real late text and the final result must be ignored after navigation");

                    var retry = active.RetryAsync();
                    Require(retry.IsCompleted, "A stale retry started another request after navigation");
                    await retry;
                    Require(active.History.Single().User == targetHistory && active.Draft == targetDraft &&
                        destination.LoadHistory(destinationId).Single().User == targetHistory && destination.LoadDraft(destinationId) == targetDraft &&
                        origin.LoadHistory().Count == 0 && origin.LoadDraft() == prompt && !inactive.Pending() && !relay.Pending(),
                        "Late data changed source or destination history, crossed drafts, or sent to another endpoint");
                    Console.WriteLine("PASS {0} switch after real preview: ignored {1} late text updates and full result; source draft retained, destination unchanged, inactive-provider connections=0",
                        boundary, observed.Updates - chunksBeforeTail);
                }
                finally
                {
                    resume.TrySetResult(true);
                    if (replacement != null) replacement.Dispose();
                    if (!originalDisposed) original.Dispose();
                }
            }
        }
        finally { relay.Stop(); inactive.Stop(); }
    }

    // Deliver the real tail after cancellation to stress the session's request ownership checks.
    private sealed class UncooperativeStream : IStreamingChatModelClient
    {
        private readonly ChatModelClient client;
        internal readonly TaskCompletionSource<bool> FirstText = new TaskCompletionSource<bool>();
        internal CancellationToken Cancellation;
        internal Task<string> Response;
        internal int Updates;

        internal UncooperativeStream(ChatModelClient client) { this.client = client; }

        public Task<string> ReplyStreamingAsync(ChatSettings settings, IList<ChatMessage> messages, Action<string> partial, CancellationToken cancellation)
        {
            Cancellation = cancellation;
            Response = client.ReplyStreamingAsync(settings, messages, value =>
            {
                Interlocked.Increment(ref Updates);
                partial(value);
                FirstText.TrySetResult(true);
            }, CancellationToken.None);
            return Response;
        }

        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation) { throw new InvalidOperationException("Unexpected non-streaming request"); }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation) { throw new InvalidOperationException("Unexpected model-list request"); }
        public void Dispose() { }
    }

    private static async Task CheckSession(HttpClient http)
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ollama-stream-recovery");
        string exchange = Path.Combine(folder, "exchange");
        string queue = Path.Combine(exchange, "web-outbox");
        Directory.CreateDirectory(queue);
        var storage = new ChatStorage(Path.Combine(folder, "chat"));
        var relay = new TcpListener(IPAddress.Loopback, 0);
        var inactive = new TcpListener(IPAddress.Loopback, 0);
        relay.Start(); inactive.Start();
        try
        {
            storage.SaveSettings(new ChatSettings { UseLocalModel = true, ServiceUrl = Endpoint(inactive), Model = "inactive-provider", ApiKey = TestKey,
                LocalModel = new ChatLocalModelSettings { ServiceUrl = Endpoint(relay), Model = Model, StreamReplies = true, TimeoutSeconds = 100 } });
            string id = Guid.NewGuid().ToString("N");
            var message = new ChatWebRequest { Version = 1, Id = id, CharacterId = ChatCharacter.DefaultId,
                ConversationId = storage.DefaultBackupId(), Text = Prompt, CreatedUtc = DateTimeOffset.UtcNow.ToString("o") };
            File.WriteAllText(Path.Combine(queue, id + ".json"), ChatStorage.Json().Serialize(message));
            Console.WriteLine("Isolated relay port={0}, inactive provider trap port={1}", ((IPEndPoint)relay.LocalEndpoint).Port, ((IPEndPoint)inactive.LocalEndpoint).Port);
            using (var session = new ChatSession(storage, new ChatModelClient()))
            {
                var first = RelayOnce(relay, http, cutAfterText: true);
                try { await session.ProcessWebMessageAsync(exchange); throw new InvalidOperationException("Unexpected completed turn after truncation"); }
                catch (ChatException) { }
                Require(session.State == ChatState.Error && session.Error.Contains("未完整结束") && !session.HasDraft &&
                    session.History.Count == 0 && storage.LoadHistory().Count == 0 && string.IsNullOrEmpty(storage.LoadDraft()) && !inactive.Pending(),
                    "Interrupted stream must leave the original queued message and no completed turn or desktop draft");
                await first;
                Console.WriteLine("PASS real SSE text received, relay closed before the terminal frame, no draft or completed turn persisted");

                var second = RelayOnce(relay, http, cutAfterText: false);
                await session.RetryAsync();
                Require(session.History.Count == 1 && session.History[0].Id == id && session.History[0].Assistant == "READY" && !session.HasDraft,
                    "Recovery must complete the same queued message exactly once");
                await second;
                await session.RetryAsync();
                Require(!await session.ProcessWebMessageAsync(exchange) && storage.LoadHistory().Count == 1 && !inactive.Pending() && !relay.Pending(),
                    "Completed queue processing must not start another request or call the inactive source");
                using (var snapshot = File.OpenRead(Path.Combine(exchange, ChatFolderSyncTransport.FileName)))
                using (var archive = new ChatBackupArchive(snapshot, true, storage.CharacterId))
                {
                    var turns = archive.ReadConversation(archive.Manifest.Conversations.Single()).Turns;
                    Require(turns.Count == 1 && turns[0].Id == id && turns[0].Assistant == "READY", "The shared bundle must contain only the complete retry reply");
                }
                Console.WriteLine("PASS real Ollama retry returned READY at the original queue ID; one stored turn, one shared turn, inactive-provider connections=0");
            }
        }
        finally { relay.Stop(); inactive.Stop(); }
    }

    private static async Task RelayOnce(TcpListener relay, HttpClient http, bool cutAfterText, Task resume = null, string prompt = Prompt)
    {
        using (var socket = await relay.AcceptTcpClientAsync())
        using (var downstream = socket.GetStream())
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90)))
        {
            downstream.ReadTimeout = 10000;
            string body = ReadChatRequest(downstream, prompt);
            using (var request = new HttpRequestMessage(HttpMethod.Post, Ollama + "/v1/chat/completions"))
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
                using (timeout.Token.Register(response.Dispose))
                {
                    response.EnsureSuccessStatusCode();
                    Require(response.Content.Headers.ContentType.MediaType == "text/event-stream", "Ollama did not return SSE");
                    await Write(downstream, "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n", timeout.Token);
                    using (var reader = new StreamReader(await response.Content.ReadAsStreamAsync(), Encoding.UTF8))
                    {
                        string line;
                        while ((line = await reader.ReadLineAsync()) != null)
                        {
                            timeout.Token.ThrowIfCancellationRequested();
                            string data = line.StartsWith("data:", StringComparison.Ordinal) ? line.Substring(5).Trim() : "";
                            if ((cutAfterText || resume != null) && data.Length > 0)
                            {
                                Require(data != "[DONE]", "Ollama completed before sending a separate text frame");
                                var packet = Parse(data);
                                var choices = Value(packet, "choices") as object[];
                                var choice = choices == null ? null : choices.OfType<Dictionary<string, object>>().FirstOrDefault();
                                Require(choice == null || Value(choice, "finish_reason") == null, "Ollama sent a terminal frame before the test cut");
                                var delta = choice == null ? null : Value(choice, "delta") as Dictionary<string, object>;
                                if (delta != null && Field(delta, "content").Length > 0)
                                {
                                    await Write(downstream, line + "\n\n", timeout.Token);
                                    if (cutAfterText) return;
                                    await resume;
                                    resume = null;
                                    continue;
                                }
                            }
                            await Write(downstream, line + "\n", timeout.Token);
                            if (data == "[DONE]") return;
                        }
                    }
                    throw new InvalidOperationException("Ollama stream ended before the expected text or completion frame");
                }
            }
        }
    }

    private static string ReadChatRequest(NetworkStream stream, string prompt)
    {
        var bytes = new List<byte>();
        while (true)
        {
            int next = stream.ReadByte();
            if (next < 0 || bytes.Count >= 8192) throw new IOException("Invalid relay request header");
            bytes.Add((byte)next);
            int count = bytes.Count;
            if (count >= 4 && bytes[count-4] == 13 && bytes[count-3] == 10 && bytes[count-2] == 13 && bytes[count-1] == 10) break;
        }
        string headers = Encoding.ASCII.GetString(bytes.ToArray());
        Require(headers.StartsWith("POST /v1/chat/completions ", StringComparison.Ordinal) &&
            headers.IndexOf("Authorization:", StringComparison.OrdinalIgnoreCase) < 0, "Unexpected relay route or credential");
        var lengthHeader = headers.Split(new[] { "\r\n" }, StringSplitOptions.None).Single(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        int length = int.Parse(lengthHeader.Substring(lengthHeader.IndexOf(':') + 1), CultureInfo.InvariantCulture);
        Require(length > 0 && length < 65536, "Unexpected relay payload length");
        var body = new byte[length];
        for (int offset = 0; offset < length; )
        {
            int read = stream.Read(body, offset, length - offset);
            if (read == 0) throw new IOException("Incomplete relay request");
            offset += read;
        }
        string json = Encoding.UTF8.GetString(body);
        var packet = Parse(json);
        var messages = ((object[])Value(packet, "messages")).OfType<Dictionary<string, object>>().ToList();
        Require(Field(packet, "model") == Model && object.Equals(Value(packet, "stream"), true) && !json.Contains(TestKey) &&
            messages.Count == 2 && Field(messages[0], "role") == "system" && Field(messages[1], "role") == "user" && Field(messages[1], "content") == prompt,
            "Only the selected local model and synthetic prompt may be relayed");
        return json;
    }

    private static Task Write(Stream stream, string text, CancellationToken token)
    { byte[] bytes = Encoding.UTF8.GetBytes(text); return stream.WriteAsync(bytes, 0, bytes.Length, token); }

    private static string Endpoint(TcpListener server) { return "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port + "/v1"; }

    private static async Task<List<Dictionary<string, object>>> ModelList(HttpClient http, string path)
    { return ((object[])Value(await Metadata(http, path), "models")).OfType<Dictionary<string, object>>().ToList(); }

    private static async Task<Dictionary<string, object>> Metadata(HttpClient http, string path, string model = null)
    {
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        using (var request = new HttpRequestMessage(model == null ? HttpMethod.Get : HttpMethod.Post, Ollama + path))
        {
            if (model != null) request.Content = new StringContent(ChatStorage.Json().Serialize(new { model = model }), Encoding.UTF8, "application/json");
            using (var response = await http.SendAsync(request, deadline.Token))
            {
                response.EnsureSuccessStatusCode();
                return Parse(await response.Content.ReadAsStringAsync());
            }
        }
    }

    private static bool HasRemoteMarker(Dictionary<string, object> item)
    {
        return new[] { "remote_host", "remote_model", "cloud", "is_cloud" }.Select(key => Field(item, key))
            .Any(value => value.Length > 0 && !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<string, object> Parse(string json) { return (Dictionary<string, object>)ChatStorage.Json().DeserializeObject(json); }
    private static object Value(Dictionary<string, object> item, string key) { object value; return item.TryGetValue(key, out value) ? value : null; }
    private static string Field(Dictionary<string, object> item, string key) { return Convert.ToString(Value(item, key)).Trim(); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
