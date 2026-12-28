using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Explicit ProbeSource only; two model requests with synthetic statements and no production chat content.
internal static class ChatProfileLiveCheck
{
    private static int Main()
    {
        try { Run().GetAwaiter().GetResult(); Console.WriteLine("ALL LIVE PROFILE CHECKS PASSED"); return 0; }
        catch (ChatException error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    private static async Task Run()
    {
        string production = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPetTimer", "Chat");
        var configured = new ChatStorage(production).LoadSettings();
        configured.Validate(true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "synthetic-profile-live");
        var shared = new ChatStorage(folder);
        var storage = ChatCharacter.Sparxie.OpenStorage(folder);
        shared.SaveSettings(new ChatSettings { ServiceUrl = configured.ServiceUrl, Model = configured.Model, ApiKey = configured.ApiKey,
            TimeoutSeconds = Math.Max(configured.TimeoutSeconds, 60), HistoryRounds = 20, StreamReplies = configured.StreamReplies });
        var history = Enumerable.Range(0, 1200).Select(i => new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "测试记录 " + i, Assistant = "收到。" }).ToList();
        history[0].User = "我希望你叫我岚舟。";
        history[1].User = "我一直喜欢古典乐。";
        history[2].User = "每到周末，我常去博物馆看矿物标本，这已经坚持三年了。";
        history[3].User = "我的研究方向是多相流。";
        history[4].User = "我希望你每次先给结论，再给推导。";
        history[5].User = "假设我是飞行员，这只是我们讨论中的虚构例子。";
        storage.SaveHistory(history);
        if (Environment.GetEnvironmentVariable("DESKTOPPET_PROFILE_NICKNAME_CHECK") == "1")
        {
            using (var nickname = new ChatSession(storage, new ChatModelClient(), sharedStorage: shared))
            {
                nickname.SetProfileLearningMode(ChatProfileLearning.Automatic);
                await nickname.SendAsync("用你记得的称呼叫我，再聊一句我的研究方向。" );
                Require(nickname.State == ChatState.Replied && nickname.Reply.Contains("岚舟") && !nickname.Reply.Contains("搭档") && nickname.Reply.Contains("多相流"),
                    "Preferred name overrides the role's default address in a real answer");
                Console.WriteLine("Nickname-aware reply: " + nickname.Reply);
                return;
            }
        }
        using (var session = new ChatSession(storage, new ChatModelClient(), sharedStorage: shared))
        {
            session.SetAutomaticMemorySave(true);
            session.SetProfileLearningMode(ChatProfileLearning.Automatic);
            Require(await session.AnalyzeMemoryAsync(), "Real model completed joint memory and profile analysis");
            Require(session.MemoryAnalysis.AnalyzedKeys.Count == 24 && session.MemoryAnalysis.ProfileAnalyzedKeys.Count == 24 && session.ApprovedMemorySummary == null,
                "One model call advances both cursors and leaves summary pending");
            Require(session.EffectiveUserProfile.PreferredName == "岚舟" && session.EffectiveUserProfile.Background.Contains("多相流") &&
                session.EffectiveUserProfile.Interests.Contains("古典乐"), "Direct durable facts automatically enter the shared profile");
            var proposal = session.ProfileLearning.Entries.FirstOrDefault(item => !item.Resolved && item.Evidence.Contains("矿物标本"));
            Require(proposal != null && !proposal.Active && !session.EffectiveUserProfile.Interests.Contains("博物馆"), "Real model identifies less structured historical interests, with explicit source evidence and review required");
            Console.WriteLine("Model profile proposal: " + proposal.Text + " · source: " + proposal.Evidence);
            Require(!session.ProfileLearning.Entries.Any(item => item.Active && item.Text.Contains("飞行员")), "Hypothetical identity cannot be automatically learned");
            session.ResolveProfileEntry(proposal.Id, proposal.Text, true);
            Require(session.EffectiveUserProfile.Interests.Contains("博物馆") || session.EffectiveUserProfile.Interests.Contains("矿物"), "User approval adds the model-derived historical interest");
        }
        using (var session = new ChatSession(storage, new ChatModelClient(), sharedStorage: shared))
        {
            await session.SendAsync("你了解我的研究方向以及周末通常喜欢去哪里吗？请简短回答。");
            Require(session.State == ChatState.Replied && session.Reply.Contains("多相流") && (session.Reply.Contains("博物馆") || session.Reply.Contains("矿物")),
                "Real model uses the persisted learned profile after 1200 old turns and restart");
            Require(!session.Reply.Contains("搭档"), "The learned preferred name takes priority over the role default");
            Console.WriteLine("Profile-aware reply: " + session.Reply);
        }
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
