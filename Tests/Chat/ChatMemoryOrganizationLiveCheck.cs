using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Explicit ProbeSource only: one model analysis with exclusively synthetic history.
internal static class ChatMemoryOrganizationLiveCheck
{
    private static int Main()
    {
        try { Run().GetAwaiter().GetResult(); Console.WriteLine("ALL LIVE MEMORY QUALITY CHECKS PASSED"); return 0; }
        catch (ChatException error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    private static async Task Run()
    {
        string production = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPetTimer", "Chat");
        var configured = new ChatStorage(production).LoadSettings();
        configured.Validate(true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "synthetic-memory-quality");
        var shared = new ChatStorage(folder);
        var storage = ChatCharacter.Sparxie.OpenStorage(folder);
        shared.SaveSettings(new ChatSettings { ServiceUrl = configured.ServiceUrl, Model = configured.Model, ApiKey = configured.ApiKey,
            HistoryRounds = 20, TimeoutSeconds = Math.Max(configured.TimeoutSeconds, 60), StreamReplies = false });
        var history = Enumerable.Range(0, 24).Select(i => new ChatTurn { Id = "synthetic-" + i, User = "谢谢。", Assistant = "好。" }).ToList();
        history[0].User = "我希望你叫我星港。";
        history[1].User = "我的研究方向是多相流。";
        history[2].User = "每到周末，我都会去博物馆看矿物标本，这已经坚持三年了。";
        history[3].User = "今天吃了苹果。";
        history[4].User = "今晚临时要买水果。";
        history[5].User = "我喜欢古典乐。";
        history[6].User = "我一直喜欢古典乐。";
        history[7].User = "请记住，项目代号是雾港17。";
        storage.SaveHistory(history);
        using (var session = new ChatSession(storage, new ChatModelClient(), sharedStorage: shared))
        {
            Require(await session.AnalyzeMemoryAsync(), "Configured model completes the synthetic mixed-quality history analysis");
            var candidates = session.Memory.Candidates.Where(item => !item.Resolved).ToList();
            Require(candidates.Any(item => item.Text.Contains("矿物") || item.Text.Contains("博物馆")) &&
                candidates.Any(item => item.Text.Contains("多相流") || item.Text.Contains("雾港17") || item.Text.Contains("星港")),
                "Semantic analysis identifies durable interests and concrete personal or project facts");
            Require(candidates.All(item => !item.Text.Contains("苹果") && !item.Text.Contains("水果") && !item.Text.Contains("谢谢")),
                "Short-term events and greetings are absent from long-term proposals");
            Require(session.Memory.Notes.Count == 0 && session.ApprovedMemorySummary == null, "Model proposals remain pending until user confirmation");
            Console.WriteLine("Candidate count: " + candidates.Count);
            foreach (var item in candidates)
            {
                var assessment = ChatMemoryQuality.Assess(item.Text, item.Evidence);
                Console.WriteLine(ChatMemoryQuality.CategoryLabel(assessment.Category) + " / " +
                    ChatMemoryQuality.ImportanceLabel(assessment.Importance) + " / " + item.Text);
            }
        }
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
