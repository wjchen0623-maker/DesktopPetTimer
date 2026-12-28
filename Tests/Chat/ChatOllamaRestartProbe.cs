using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Explicit opt-in. The installed model files are copied into the test build directory.
internal static class ChatOllamaRestartProbe
{
    private const string Model = "qwen2.5-coder:3b";
    private const string Prompt = "Reply with only READY";
    private const string FollowUp = "Once again, reply with only READY";
    private const string FakeKey = "synthetic-inactive-key";

    private static void Main() { Run().GetAwaiter().GetResult(); }

    private static async Task Run()
    {
        string executable = Environment.GetEnvironmentVariable("DESKTOPPET_OLLAMA_RESTART_BIN");
        string installed = Environment.GetEnvironmentVariable("OLLAMA_MODELS");
        Require(File.Exists(executable) && Directory.Exists(installed), "Set DESKTOPPET_OLLAMA_RESTART_BIN and point OLLAMA_MODELS at the installed model directory");
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ollama-restart");
        string models = Path.Combine(root, "models");
        var digests = CopyModel(installed, models);
        string profile = Path.Combine(root, "profile");
        string temp = Path.Combine(root, "temp");
        Directory.CreateDirectory(profile);
        Directory.CreateDirectory(temp);

        var trap = new TcpListener(IPAddress.Loopback, 0);
        var reserved = new TcpListener(IPAddress.Loopback, 0);
        trap.Start(); reserved.Start();
        int port = ((IPEndPoint)reserved.LocalEndpoint).Port;
        reserved.Stop();
        string address = "http://127.0.0.1:" + port;
        try
        {
            using (var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(2) })
            {
                var storage = new ChatStorage(Path.Combine(root, "chat"));
                storage.SaveSettings(new ChatSettings { UseLocalModel = true, ApiKey = FakeKey, Model = "inactive-provider",
                    ServiceUrl = "http://127.0.0.1:" + ((IPEndPoint)trap.LocalEndpoint).Port + "/v1",
                    LocalModel = new ChatLocalModelSettings { ServiceUrl = address + "/v1", Model = Model, TimeoutSeconds = 70 } });
                var client = new ObservedClient();
                using (var chat = new ChatSession(storage, client))
                {
                    int firstPid;
                    var firstCloudDisabled = new TaskCompletionSource<bool>();
                    using (var first = Start(executable, profile, temp, models, port, firstCloudDisabled))
                    {
                        firstPid = first.Id;
                        try
                        {
                            await WaitForService(first, http, address, firstCloudDisabled.Task, digests);
                            await chat.SendAsync(Prompt);
                            CheckTurn(chat, storage, Prompt, 1);
                            await chat.SendAsync(FollowUp);
                            CheckTurn(chat, storage, FollowUp, 2);
                            Require(client.OrdinaryReplies == 2 && client.StreamUpdates.Count == 0 && !trap.Pending(),
                                "Both first-start replies must use the non-streaming path without fallback");
                            Console.WriteLine("PASS first cold daemon completed two consecutive non-streaming chat turns");
                        }
                        finally { Stop(first); }
                    }
                    var streaming = chat.Settings.Snapshot();
                    streaming.LocalModel.StreamReplies = true;
                    chat.SaveSettings(streaming);
                    Require(!await Responds(http, address), "Test listener still responds after stopping its own process tree");
                    await chat.SendAsync(Prompt);
                    Require(chat.State == ChatState.Error && chat.Draft == Prompt && storage.LoadDraft() == Prompt &&
                        chat.History.Count == 2 && storage.LoadHistory().Count == 2 && !trap.Pending(), "Stopped daemon did not produce a recoverable local failure");
                    Console.WriteLine("PASS own daemon exited, draft persisted, original two turns retained, no fallback attempted");

                    var secondCloudDisabled = new TaskCompletionSource<bool>();
                    using (var second = Start(executable, profile, temp, models, port, secondCloudDisabled))
                    {
                        try
                        {
                            Require(second.Id != firstPid, "Expected a fresh daemon process");
                            await WaitForService(second, http, address, secondCloudDisabled.Task, digests);
                            await chat.RetryAsync();
                            CheckTurn(chat, storage, Prompt, 3);
                            await chat.RetryAsync();
                            Require(client.StreamUpdates.Count == 1 && storage.LoadHistory().Count == 3, "An obsolete retry must not create a duplicate turn");
                            await chat.SendAsync(FollowUp);
                            CheckTurn(chat, storage, FollowUp, 4);
                            Require(client.OrdinaryReplies == 2 && client.StreamUpdates.Count == 2 && client.StreamUpdates.All(count => count > 0) &&
                                chat.History.Select(turn => turn.Id).Distinct().Count() == 4 && !trap.Pending(), "Both restarted replies must deliver actual stream text without duplicate turns or fallback");
                            Console.WriteLine("PASS restarted daemon: successful retry plus a second streaming turn, text updates={0}/{1}, four unique stored turns, inactive provider connections=0",
                                client.StreamUpdates[0], client.StreamUpdates[1]);
                        }
                        finally { Stop(second); }
                    }
                    Require(!await Responds(http, address), "Isolated listener still responds after cleanup");
                }
            }
        }
        finally { trap.Stop(); }
    }

    private static void CheckTurn(ChatSession chat, ChatStorage storage, string input, int count)
    {
        var saved = storage.LoadHistory();
        Require(chat.State == ChatState.Replied && chat.Reply == "READY" && !chat.HasDraft &&
            chat.History.Count == count && saved.Count == count && saved.Last().User == input && saved.Last().Assistant == "READY",
            "Expected a completed READY reply and exactly " + count + " stored turns");
    }

    private sealed class ObservedClient : IStreamingChatModelClient
    {
        private readonly ChatModelClient client = new ChatModelClient();
        internal int OrdinaryReplies;
        internal readonly List<int> StreamUpdates = new List<int>();

        public async Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        {
            string reply = await client.ReplyAsync(settings, messages, cancellation);
            OrdinaryReplies++;
            return reply;
        }

        public async Task<string> ReplyStreamingAsync(ChatSettings settings, IList<ChatMessage> messages, Action<string> partial, CancellationToken cancellation)
        {
            int updates = 0;
            string reply = await client.ReplyStreamingAsync(settings, messages, value => { updates++; partial(value); }, cancellation);
            StreamUpdates.Add(updates);
            return reply;
        }

        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation) { return client.ModelsAsync(settings, cancellation); }
        public void Dispose() { client.Dispose(); }
    }

    private static HashSet<string> CopyModel(string installed, string destination)
    {
        string relative = Path.Combine("manifests", "registry.ollama.ai", "library", "qwen2.5-coder", "3b");
        string source = Path.Combine(installed, relative);
        string target = Path.Combine(destination, relative);
        string manifest = File.ReadAllText(source);
        Require(!Regex.IsMatch(manifest, @"remote_host|remote_model|cloud", RegexOptions.IgnoreCase), "Model manifest includes a remote marker");
        var metadata = (Dictionary<string, object>)ChatStorage.Json().DeserializeObject(manifest);
        var blobs = ((object[])metadata["layers"]).Cast<Dictionary<string, object>>().Concat(new[] { (Dictionary<string, object>)metadata["config"] });
        var digests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var sha256 = SHA256.Create())
            digests.Add(BitConverter.ToString(sha256.ComputeHash(File.ReadAllBytes(source))).Replace("-", ""));
        Require(blobs.Any(blob => (string)blob["mediaType"] == "application/vnd.ollama.image.model"), "The local model blob is missing");
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        Directory.CreateDirectory(Path.Combine(destination, "blobs"));
        foreach (var blob in blobs)
        {
            string digest = (string)blob["digest"];
            Require(Regex.IsMatch(digest, @"\Asha256:[a-f0-9]{64}\z"), "Invalid model blob digest");
            string name = digest.Replace(':', '-');
            string path = Path.Combine(installed, "blobs", name);
            Require(new FileInfo(path).Length == Convert.ToInt64(blob["size"]), "An installed model blob is incomplete");
            if ((string)blob["mediaType"] == "application/vnd.docker.distribution.manifest.v2+json") digests.Add(digest.Substring(7));
            File.Copy(path, Path.Combine(destination, "blobs", name));
        }
        File.Copy(source, target);
        Console.WriteLine("PASS copied installed manifest and complete model blobs to isolated test directory");
        return digests;
    }

    private static Process Start(string executable, string profile, string temp, string models, int port, TaskCompletionSource<bool> cloudDisabled)
    {
        var start = new ProcessStartInfo(executable, "serve") { UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = profile, RedirectStandardOutput = true, RedirectStandardError = true };
        var env = start.EnvironmentVariables;
        foreach (string key in env.Keys.Cast<string>().Where(key => key.StartsWith("OLLAMA_", StringComparison.OrdinalIgnoreCase)).ToArray()) env.Remove(key);
        env["USERPROFILE"] = env["LOCALAPPDATA"] = env["APPDATA"] = profile;
        env["TEMP"] = env["TMP"] = temp;
        env["OLLAMA_HOST"] = "127.0.0.1:" + port;
        env["OLLAMA_MODELS"] = models;
        env["OLLAMA_NO_CLOUD"] = "1";
        env["OLLAMA_VULKAN"] = "0";
        env["CUDA_VISIBLE_DEVICES"] = env["HIP_VISIBLE_DEVICES"] = env["ROCR_VISIBLE_DEVICES"] = "-1";
        env["HTTP_PROXY"] = env["HTTPS_PROXY"] = env["ALL_PROXY"] = "http://127.0.0.1:1";
        env["NO_PROXY"] = "127.0.0.1,localhost";
        var process = new Process { StartInfo = start };
        DataReceivedEventHandler report = (_, data) =>
        {
            if (data.Data == null) return;
            if (data.Data.IndexOf("cloud disabled: true", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                cloudDisabled.TrySetResult(true);
                Console.WriteLine("Ollama cloud disabled: true");
            }
            else if (data.Data.StartsWith("[GIN]", StringComparison.Ordinal) || data.Data.Contains("Listening on") || data.Data.Contains("level=ERROR"))
                Console.WriteLine(data.Data);
        };
        process.OutputDataReceived += report;
        process.ErrorDataReceived += report;
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static async Task WaitForService(Process process, HttpClient http, string address, Task cloudDisabled, HashSet<string> digests)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(12))
        {
            Require(!process.HasExited, "The isolate daemon exited before readiness");
            if (cloudDisabled.IsCompleted && await Responds(http, address))
            {
                var listing = (Dictionary<string, object>)ChatStorage.Json().DeserializeObject(await http.GetStringAsync(address + "/api/tags"));
                var tags = ((object[])listing["models"]).Cast<Dictionary<string, object>>().ToList();
                var tag = tags.SingleOrDefault(item => (string)item["name"] == Model);
                string digest = tag == null ? "" : ((string)tag["digest"]).Replace("sha256:", "");
                Require(tags.Count == 1 && digests.Contains(digest) && !process.HasExited,
                    "The test port does not expose the copied model (count=" + tags.Count + ", matching name digest=" + digest + ")");
                Console.WriteLine("PASS isolated daemon pid={0}, address={1}, installed model digest={2}", process.Id, address, digest);
                return;
            }
            await Task.Delay(150);
        }
        throw new TimeoutException("The isolated daemon did not confirm cloud disabled and local readiness");
    }

    private static async Task<bool> Responds(HttpClient http, string address)
    {
        try { using (var response = await http.GetAsync(address + "/api/version")) return response.IsSuccessStatusCode; }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) { return false; }
    }

    private static void Stop(Process process)
    {
        if (process.HasExited) return;
        using (var killer = Process.Start(new ProcessStartInfo("taskkill.exe", "/T /F /PID " + process.Id) { UseShellExecute = false, CreateNoWindow = true }))
        {
            Require(killer.WaitForExit(10000) && killer.ExitCode == 0 && process.WaitForExit(5000), "Could not stop the isolated process tree");
        }
    }

    private static void Require(bool condition, string detail) { if (!condition) throw new InvalidOperationException(detail); }
}
