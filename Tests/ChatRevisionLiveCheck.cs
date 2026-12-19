using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Explicit ProbeSource only: two synthetic model requests, no real history or user profile is read.
internal static class ChatRevisionLiveCheck
{
    private static int Main()
    {
        try { Run().GetAwaiter().GetResult(); Console.WriteLine("ALL LIVE REVISION CHECKS PASSED"); return 0; }
        catch (ChatException error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    private static async Task Run()
    {
        string production = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPetTimer", "Chat");
        var configured = new ChatStorage(production).LoadSettings();
        configured.Validate(true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "synthetic-revision-live");
        var shared = new ChatStorage(folder);
        var storage = ChatCharacter.Sparxie.OpenStorage(folder);
        shared.SaveSettings(new ChatSettings { ServiceUrl = configured.ServiceUrl, Model = configured.Model, ApiKey = configured.ApiKey,
            HistoryRounds = 20, TimeoutSeconds = Math.Max(configured.TimeoutSeconds, 60), StreamReplies = configured.StreamReplies });
        var history = Enumerable.Range(0, 1200).Select(i => new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "合成闲聊记录 " + i, Assistant = "收到。",
            UserTimeUtc = DateTimeOffset.UtcNow.AddMinutes(-1400 + i).ToString("o"), TimeUtc = DateTimeOffset.UtcNow.AddMinutes(-1400 + i).AddSeconds(1).ToString("o") }).ToList();
        history[0].User = "我喜欢咖啡。";
        history[1].User = "我习惯晚睡。";
        history[2].User = "我的研究方向是控制理论。";
        history[3].User = "我希望你叫我岚舟。";
        storage.SaveHistory(history);
        bool recallOnly = Environment.GetEnvironmentVariable("DESKTOPPET_REVISION_RECALL_ONLY") == "1";
        const string correction = "我不再喜欢咖啡了。我以前习惯晚睡，现在改成早起。我的研究方向从控制理论改为流体力学。以后改叫我星港。";
        using (var session = new ChatSession(storage, new ChatModelClient(), sharedStorage: shared))
        {
            session.SetAutomaticMemorySave(true);
            session.SetProfileLearningMode(ChatProfileLearning.Automatic);
            Require(session.EffectiveUserProfile.PreferredName == "岚舟" && session.EffectiveUserProfile.Interests.Contains("我喜欢咖啡") &&
                session.EffectiveUserProfile.Habits.Contains("晚睡") && session.EffectiveUserProfile.Background.Contains("控制理论"), "Old synthetic facts are initially in use");
            if (recallOnly)
            {
                var turn = new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = correction, Assistant = "收到更正。", UserTimeUtc = DateTimeOffset.UtcNow.ToString("o"), TimeUtc = DateTimeOffset.UtcNow.ToString("o") };
                history.Add(turn); storage.SaveHistory(history);
                session.Memory.CollectCandidates("default", new[] { turn }, true, true);
                session.ProfileLearning.CollectLocal(session.Character.Id, "default", new[] { turn }, ChatProfileLearning.Automatic, session.UserProfile, true);
            }
            else
            {
                await session.SendAsync(correction);
                Require(session.State == ChatState.Replied, "Configured model responds to the explicit changes");
                Console.WriteLine("Correction response: " + session.Reply);
            }
            var profile = session.EffectiveUserProfile;
            Require(profile.PreferredName == "星港" && profile.Interests.Contains("我不喜欢咖啡") && !profile.Interests.Contains("我喜欢咖啡") &&
                profile.Habits.Contains("早起") && !profile.Habits.Contains("晚睡") && profile.Background.Contains("流体力学") && !profile.Background.Contains("控制理论"),
                "All four changes replace the older automatically learned profile without further approval");
            Require(session.Memory.Notes.Count(note => note.IsEnabled("default")) == 4 && session.Memory.Notes.Count(note => note.IsRetiredEverywhere) == 4 &&
                session.ProfileLearning.Entries.Count(entry => entry.SupersededBy != null) == 4, "Old versions remain archived separately from the four active memories and profile entries");
        }
        // Move the correction itself outside the recent-context window before querying the real model.
        history = storage.LoadHistory();
        history.AddRange(Enumerable.Range(0, 30).Select(i => new ChatTurn { Id = Guid.NewGuid().ToString("N"), User = "后续合成闲聊 " + i, Assistant = "好。",
            UserTimeUtc = DateTimeOffset.UtcNow.AddMinutes(i + 1).ToString("o"), TimeUtc = DateTimeOffset.UtcNow.AddMinutes(i + 1).AddSeconds(1).ToString("o") }));
        storage.SaveHistory(history);
        using (var session = new ChatSession(storage, new ChatModelClient(), sharedStorage: shared))
        {
            await session.SendAsync("你还记得我现在的称呼、咖啡喜好、生活习惯和研究方向吗？请简短概括当前情况。");
            Console.WriteLine("Recall response: " + session.Reply);
            Require(session.State == ChatState.Replied && session.Reply.Contains("星港") && session.Reply.Contains("咖啡") &&
                (session.Reply.Contains("不喜欢") || session.Reply.Contains("不再") || session.Reply.Contains("不爱") || session.Reply.Contains("不太爱") || session.Reply.Contains("不喝") || session.Reply.Contains("戒")) && session.Reply.Contains("早起") && session.Reply.Contains("流体力学") &&
                !session.Reply.Contains("岚舟") && !session.Reply.Contains("晚睡") && !session.Reply.Contains("控制理论"), "Real model recalls the revised current profile beyond recent history and after restart");
        }
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
