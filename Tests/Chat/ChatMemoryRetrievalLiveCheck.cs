using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Explicit ProbeSource only. Uses configured connection details and solely synthetic chat data.
internal static class ChatMemoryRetrievalLiveCheck
{
    private static int Main()
    {
        try { Run().GetAwaiter().GetResult(); Console.WriteLine("ALL LIVE MEMORY RETRIEVAL CHECKS PASSED"); return 0; }
        catch (ChatException error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    private static async Task Run()
    {
        string production = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPetTimer", "Chat");
        var configured = new ChatStorage(production).LoadSettings();
        configured.Validate(true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "synthetic-retrieval-live");
        var shared = new ChatStorage(folder);
        var storage = ChatCharacter.Sparxie.OpenStorage(folder);
        shared.SaveSettings(new ChatSettings { ServiceUrl = configured.ServiceUrl, Model = configured.Model, ApiKey = configured.ApiKey,
            HistoryRounds = 20, TimeoutSeconds = Math.Max(configured.TimeoutSeconds, 60), StreamReplies = false });
        var history = Enumerable.Range(0, 1200).Select(i => new ChatTurn { Id = "turn-" + i, User = "合成闲聊记录 " + i, Assistant = "收到。",
            UserTimeUtc = DateTimeOffset.UtcNow.AddMinutes(-1400 + i).ToString("o"), TimeUtc = DateTimeOffset.UtcNow.AddMinutes(-1400 + i).AddSeconds(1).ToString("o") }).ToList();
        history[0].User = "PIV 粒子图像测速实验的标定流速为 0.35 m/s，采样频率为 173 Hz。";
        storage.SaveHistory(history);
        var notes = Enumerable.Range(0, 2000).Select(i => new ChatMemoryNote { Id = "noise-" + i,
            Text = i % 2 == 0 ? "科研项目实验流速监控第" + i + "项，设备清单已归档" : "气象装置采样频率记录第" + i + "项，已整理文件",
            ConversationIds = new List<string> { "default" }, RetrieveWhenRelevant = true }).ToList();
        notes.AddRange(new[] {
            new ChatMemoryNote { Id = "velocity", Text = "PIV 粒子图像测速实验标定流速为 0.35 m/s", ConversationIds = new List<string> { "default" }, RetrieveWhenRelevant = true },
            new ChatMemoryNote { Id = "frequency", Text = "PIV 粒子图像测速实验采样频率为 173 Hz", ConversationIds = new List<string> { "default" }, RetrieveWhenRelevant = true },
            new ChatMemoryNote { Id = "unauthorized", Text = "PIV 粒子图像测速实验标定流速为 99 m/s，采样频率为 999 Hz", ConversationIds = new List<string> { "other" }, RetrieveWhenRelevant = true }
        });
        storage.SaveMemory(notes);
        var client = new ChatModelClient();
        using (var session = new ChatSession(storage, client, sharedStorage: shared))
        {
            session.SetMemoryRetrievalLevel(ChatMemorySearch.Light);
            const string first = "请回忆我之前告诉你的 PIV 粒子图像测速实验的标定流速。只回答具体数值和单位。";
            PrintPreview(session, first, "velocity", "0.35");
            await session.SendAsync(first);
            Require(session.State == ChatState.Replied && session.Reply.Contains("0.35") && !session.Reply.Contains("99 m/s"), "Real model recalls exact old velocity");
            Console.WriteLine("Velocity reply: " + session.Reply + "; providerPromptTokens=" + (client.LastPromptTokens.HasValue ? client.LastPromptTokens.ToString() : "unreported"));
            const string second = "那它的采样频率呢？";
            PrintPreview(session, second, "frequency", "173");
            await session.SendAsync(second);
            Require(session.State == ChatState.Replied && session.Reply.Contains("173") && !session.Reply.Contains("999"), "Real model recalls separate frequency on follow-up");
            Console.WriteLine("Frequency reply: " + session.Reply + "; providerPromptTokens=" + (client.LastPromptTokens.HasValue ? client.LastPromptTokens.ToString() : "unreported"));
        }
    }

    private static void PrintPreview(ChatSession session, string query, string name, string expected)
    {
        var result = session.PreviewMemoryRetrieval(query);
        Require(result.Items.Count > 0 && result.Items[0].Contains(expected) && result.Items.All(item => !item.Contains("99 m/s") && !item.Contains("999 Hz")),
            "Local preview ranks intended " + name + " first among 2002 authorized notes");
        Console.WriteLine("PREVIEW {0}: eligible={1} matched={2} selected={3} chars={4} bytes={5} estimatedTokens={6}",
            name, result.EligibleCount, result.MatchedCount, result.RetrievedCount, result.Characters, result.Utf8Bytes, result.EstimatedTokens);
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
