using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Explicit opt-in smoke check against the local Ollama service. Never load the
// user's chat settings, credentials, character, memories or conversations.
internal static class AgentOllamaProbe
{
    private const string Loopback = "http://127.0.0.1:11434";

    private static void Main()
    {
        var config = new ChatSettings { UseLocalModel = true,
            LocalModel = new ChatLocalModelSettings { ServiceUrl = Loopback + "/v1", TimeoutSeconds = 120 } };
        using (var metadata = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(15) })
        using (var client = new ChatModelClient())
        {
            IList<string> models;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                models = client.ModelsAsync(config, timeout.Token).GetAwaiter().GetResult();
            var installed = ListModels(metadata, "/api/tags");
            Console.WriteLine("PASS local model list. Model API entries={0}; installed entries={1}", models.Count, installed.Count);
            string digest = "";
            foreach (string name in new[] { "qwen2.5-coder:3b", "qwen3:4b", "deepseek-r1:1.5b" })
            {
                var entry = installed.FirstOrDefault(item => Field(item, "name") == name);
                if (!models.Contains(name) || entry == null || HasRemoteMarker(entry)) continue;
                var info = ReadJson(metadata, "/api/show", name);
                var details = Value(info, "details") as Dictionary<string, object>;
                var capabilities = Value(info, "capabilities") as object[];
                if (details == null || HasRemoteMarker(info) || HasRemoteMarker(details) || Field(details, "format") != "gguf" ||
                    capabilities == null || !capabilities.Contains("completion") ||
                    !Regex.IsMatch(Field(info, "modelfile"), @"(?im)^FROM[ \t]+[^\r\n]*sha256-[a-f0-9]{64}[ \t\r]*$")) continue;
                digest = Field(entry, "digest");
                if (string.IsNullOrEmpty(digest)) continue;
                config.LocalModel.Model = name;
                Console.WriteLine("PASS installed model {0}, {1}, {2}, local GGUF blob, no remote/cloud markers",
                    name, Field(details, "parameter_size"), Field(details, "quantization_level"));
                break;
            }
            if (string.IsNullOrEmpty(config.LocalModel.Model))
            {
                Console.WriteLine("LIST ONLY: no suitable verified small local chat model, no inference attempted.");
                return;
            }

            var messages = new[] { new ChatMessage("user", "Reply with only READY") };
            string reply;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(config.ActiveTimeout)))
                reply = client.ReplyAsync(config, messages, timeout.Token).GetAwaiter().GetResult();
            Console.WriteLine("Local non-stream exact READY={0}", reply == "READY");
            int chunks = 0;
            config.LocalModel.StreamReplies = true;
            string streamed;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(config.ActiveTimeout)))
                streamed = client.ReplyStreamingAsync(config, messages, s => chunks++, timeout.Token).GetAwaiter().GetResult();
            Console.WriteLine("Local stream exact READY={0}; text updates={1}", streamed == "READY", chunks);
            if (reply != "READY" || streamed != "READY" || chunks == 0)
                throw new InvalidOperationException("The local replies did not both match READY.");
            bool loaded = ListModels(metadata, "/api/ps").Any(model => Field(model, "digest") == digest && !HasRemoteMarker(model));
            if (!loaded) throw new InvalidOperationException("The matching model was not reported by the local runner after inference.");
            Console.WriteLine("PASS both replies from {0}, loaded digest {1}; loopback only, no proxy, redirect, API key or chat storage", config.LocalModel.Model, digest);
        }
    }

    private static List<Dictionary<string, object>> ListModels(HttpClient client, string endpoint)
    {
        var entries = Value(ReadJson(client, endpoint), "models") as object[];
        if (entries == null) throw new InvalidOperationException("Ollama returned no model list.");
        return entries.OfType<Dictionary<string, object>>().ToList();
    }

    private static Dictionary<string, object> ReadJson(HttpClient client, string endpoint, string model = null)
    {
        using (var request = new HttpRequestMessage(model == null ? HttpMethod.Get : HttpMethod.Post, Loopback + endpoint))
        {
            if (model != null)
                request.Content = new StringContent(ChatStorage.Json().Serialize(new { model = model }), Encoding.UTF8, "application/json");
            using (var response = client.SendAsync(request).GetAwaiter().GetResult())
            {
                response.EnsureSuccessStatusCode();
                var result = ChatStorage.Json().DeserializeObject(response.Content.ReadAsStringAsync().GetAwaiter().GetResult()) as Dictionary<string, object>;
                if (result == null) throw new InvalidOperationException("Ollama returned invalid model metadata.");
                return result;
            }
        }
    }

    private static bool HasRemoteMarker(Dictionary<string, object> item)
    {
        return new[] { "remote_host", "remote_model", "cloud", "is_cloud" }.Select(key => Field(item, key))
            .Any(marker => marker.Length > 0 && !string.Equals(marker, "false", StringComparison.OrdinalIgnoreCase));
    }

    private static object Value(Dictionary<string, object> item, string key)
    { object value; return item.TryGetValue(key, out value) ? value : null; }

    private static string Field(Dictionary<string, object> item, string key)
    { return Convert.ToString(Value(item, key)).Trim(); }
}
