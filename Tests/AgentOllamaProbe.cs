using System;
using System.Threading;

// Explicit opt-in smoke check against the local Ollama service. Never load the
// user's chat settings, credentials, character, memories or conversations.
internal static class AgentOllamaProbe
{
    private static void Main()
    {
        var config = new ChatSettings { ServiceUrl = "http://127.0.0.1:11434/v1", TimeoutSeconds = 120 };
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120)))
        using (var client = new ChatModelClient())
        {
            var models = client.ModelsAsync(config, timeout.Token).GetAwaiter().GetResult();
            foreach (string name in new[] { "qwen2.5-coder:3b", "qwen3:4b", "deepseek-r1:1.5b" })
                if (models.Contains(name)) { config.Model = name; break; }
            if (config.Model == "") throw new InvalidOperationException("No local test model installed.");
            Console.WriteLine("PASS local model list includes " + config.Model);
            var messages = new[] { new ChatMessage("user", "Reply with only the word READY.") };
            string reply = client.ReplyAsync(config, messages, timeout.Token).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(reply)) throw new Exception("Empty reply.");
            Console.WriteLine("PASS local reply without API key or chat storage");
            int chunks = 0;
            reply = client.ReplyStreamingAsync(config, messages, s => chunks++, timeout.Token).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(reply) || chunks == 0) throw new Exception("No stream.");
            Console.WriteLine("PASS streaming local reply");
        }
    }
}
