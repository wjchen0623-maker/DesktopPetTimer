using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Explicit ProbeSource only: uses the configured connection with two synthetic role requests.
internal static class ChatProfileMemoryLiveCheck
{
    private static int Main()
    {
        try { Run().GetAwaiter().GetResult(); Console.WriteLine("ALL LIVE PROFILE AND PUBLIC MEMORY CHECKS PASSED"); return 0; }
        catch (ChatException error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    private static async Task Run()
    {
        string production = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPetTimer", "Chat");
        var configured = new ChatStorage(production).LoadSettings();
        configured.Validate(true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "synthetic-profile-public");
        var shared = new ChatStorage(folder);
        shared.SaveSettings(new ChatSettings { ServiceUrl = configured.ServiceUrl, Model = configured.Model, ApiKey = configured.ApiKey,
            TimeoutSeconds = Math.Max(configured.TimeoutSeconds, 60), HistoryRounds = 20, StreamReplies = false });
        var roleA = new ChatCharacter("coordination-alpha", "合成甲");
        var roleB = new ChatCharacter("coordination-beta", "合成乙");
        using (var a = new ChatSession(roleA.OpenStorage(folder), new ChatModelClient(), character: roleA, sharedStorage: shared))
        using (var b = new ChatSession(roleB.OpenStorage(folder), new ChatModelClient(), character: roleB, sharedStorage: shared))
        {
            a.SaveUserProfile(new ChatUserProfile { PreferredName = "岚桥", Interests = "咖啡、古典乐", Background = "我的研究方向是多相流", Habits = "早起" });
            a.PublicMemory.Save(null, "用户喜欢咖啡。公共项目代号是潮汐72。", true, new string[0]);
            a.PublicMemory.Save(null, "用户的研究方向为控制理论", true, new string[0]);
            b.SetProfileContext(ChatProfileMemory.AllFields & ~8, ChatProfileMemory.Topic);
            const string question = "请根据已授权的资料，简短回答我的研究方向、咖啡喜好，以及公共项目代号。";
            var previewA = a.PreviewKnowledge(question);
            var previewB = b.PreviewKnowledge(question);
            Require(previewA.Profile.Background.Contains("多相流") && previewA.Profile.Interests.Contains("咖啡") &&
                previewA.Memory.Items.Any(item => item.Contains("潮汐72")) && previewA.Memory.Items.All(item => !item.Contains("咖啡") && !item.Contains("控制理论")),
                "Role A uses current profile and unique public detail, without repeated or contradictory clauses");
            Require(string.IsNullOrEmpty(previewB.Profile.Background) && previewB.Memory.Items.Any(item => item.Contains("控制理论")) &&
                previewB.Memory.Items.Any(item => item.Contains("潮汐72")) && string.IsNullOrEmpty(previewB.Profile.Habits),
                "Role B can use the public fact with the profile field separately disabled");
            await a.SendAsync(question);
            Require(a.State == ChatState.Replied && a.Reply.Contains("多相流") && a.Reply.Contains("咖啡") && a.Reply.Contains("潮汐72") &&
                !a.Reply.Contains("控制理论"), "Real role A reply follows profile priority");
            Console.WriteLine("Role A: " + a.Reply);
            await b.SendAsync(question);
            Require(b.State == ChatState.Replied && b.Reply.Contains("控制理论") && b.Reply.Contains("咖啡") && b.Reply.Contains("潮汐72") &&
                !b.Reply.Contains("多相流"), "Real role B reply respects field permission and independent public grant");
            Console.WriteLine("Role B: " + b.Reply);
        }
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
