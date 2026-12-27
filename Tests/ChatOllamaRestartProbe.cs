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
using System.Threading.Tasks;

// Explicit opt-in. The installed model files are copied into the test build directory.
internal static class ChatOllamaRestartProbe
{
    private const string Model = "qwen2.5-coder:3b";
    private const string Prompt = "Reply with only READY";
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
                    LocalModel = new ChatLocalModelSettings { ServiceUrl = address + "/v1", Model = Model, StreamReplies = true, TimeoutSeconds = 70 } });
                using (var chat = new ChatSession(storage, new ChatModelClient()))
                {
                    int firstPid;
                    var firstCloudDisabled = new TaskCompletionSource<bool>();
                    using (var first = Start(executable, profile, temp, models, port, firstCloudDisabled))
                    {
                        firstPid = first.Id;
                        try { await WaitForService(first, http, address, firstCloudDisabled.Task, digests); }
                        finally { Stop(first); }
                    }
                    Require(!await Responds(http, address), "Test listener still responds after stopping its own process tree");
                    await chat.SendAsync(Prompt);
                    Require(chat.State == ChatState.Error && chat.Draft == Prompt && storage.LoadDraft() == Prompt &&
                        chat.History.Count == 0 && storage.LoadHistory().Count == 0 && !trap.Pending(), "Stopped daemon did not produce a recoverable local failure");
                    Console.WriteLine("PASS own daemon exited, same endpoint unavailable, draft persisted, no turn written or fallback attempted");

                    var secondCloudDisabled = new TaskCompletionSource<bool>();
                    using (var second = Start(executable, profile, temp, models, port, secondCloudDisabled))
                    {
                        try
                        {
                            Require(second.Id != firstPid, "Expected a fresh daemon process");
                            await WaitForService(second, http, address, secondCloudDisabled.Task, digests);
                            await chat.RetryAsync();
                            Require(chat.State == ChatState.Replied && chat.Reply == "READY" && !chat.HasDraft &&
                                storage.LoadHistory().Count == 1 && storage.LoadHistory()[0].User == Prompt, "New daemon did not complete exactly one reply after retry");
                            await chat.RetryAsync();
                            Require(chat.History.Count == 1 && storage.LoadHistory().Count == 1 && !trap.Pending(), "Unexpected repeated reply or fallback connection");
                            Console.WriteLine("PASS cold restarted daemon replied READY at same address, one completed turn, inactive provider connections=0");
                        }
                        finally { Stop(second); }
                    }
                    Require(!await Responds(http, address), "Isolated listener still responds after cleanup");
                }
            }
        }
        finally { trap.Stop(); }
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
