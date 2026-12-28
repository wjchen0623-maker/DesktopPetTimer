using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

// Explicit ProbeSource only: two real opening requests with synthetic preferences and a simulated clock.
internal static class ChatProactivePlanningLiveCheck
{
    private static int Main()
    {
        try { Run().GetAwaiter().GetResult(); Console.WriteLine("ALL LIVE PROACTIVE PLANNING CHECKS PASSED"); return 0; }
        catch (ChatException error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    private static async Task Run()
    {
        string production = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPetTimer", "Chat");
        var configured = new ChatStorage(production).LoadSettings();
        configured.Validate(true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "synthetic-proactive-planner");
        var shared = new ChatStorage(folder);
        var settings = new ChatSettings { ServiceUrl = configured.ServiceUrl, Model = configured.Model, ApiKey = configured.ApiKey,
            TimeoutSeconds = Math.Max(configured.TimeoutSeconds, 60), HistoryRounds = 20, StreamReplies = false };
        settings.Proactive.Enabled = true; settings.Proactive.PersonalizedOpenings = true; settings.Proactive.UseRecentConversationForOpenings = true;
        settings.Proactive.OpeningDepth = ChatOpeningContent.Deep;
        settings.Proactive.IntervalMinutes = 5; settings.Proactive.DailyLimit = 2; settings.Proactive.QuietStartHour = 23; settings.Proactive.QuietEndHour = 8;
        settings.Proactive.Topics = new[] { "study", "interests" };
        shared.SaveSettings(settings);
        var role = new ChatCharacter("live-planning-role", "合成测试角色");
        var storage = role.OpenStorage(folder);
        var clock = new DateTimeOffset(new DateTime(2026, 12, 20, 10, 0, 0));
        storage.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "下次聊聊摄影吧。", Assistant = "好呀。", TimeUtc = clock.AddHours(-1).ToString("o") } });
        using (var session = new ChatSession(storage, new ChatModelClient(), () => clock, role, shared))
        {
            session.SaveUserProfile(new ChatUserProfile { PreferredName = "岚舟", Background = "我的研究方向是多相流", Interests = "古典乐" });
            session.Memory.Add("我长期从事PIV粒子图像测速实验", "default");
            session.PublicMemory.Save(null, "我喜欢观测星空", true, new string[0]);
            session.PublicMemory.Save(null, "我喜欢极限攀岩", false, new[] { "other-role" });
            var first = session.PlanOpening(settings.Proactive, null);
            Require(first != null && first.Subject != null && first.Direction.Depth == ChatOpeningContent.Deep, "Local planner chooses a concrete authorized subject and deep angle");
            string text1 = await session.GenerateOpeningAsync(first.Topic, CancellationToken.None, plan: first);
            Require(OpeningMatches(first, text1), "Real opener is relevant to the chosen research or interest topic");
            Console.WriteLine("First (" + first.Topic.Id + " / " + first.Subject + " / " + first.Source + " / " + first.Direction.Label + ", fallback=" +
                (text1 == first.Direction.BackupQuestion.Replace("{0}", first.Subject)) + "): " + text1);
            if (Environment.GetEnvironmentVariable("DESKTOPPET_PROACTIVE_FIRST_ONLY") == "1")
            {
                Require(first.Topic.Id != "study" || !text1.Contains("摄影"), "Research opening does not include an off-topic photography alternative");
                return;
            }
            string firstOffer = session.RecordOpeningShown(first, text1);
            Require(firstOffer != null, "First novel opener passes the display and duplicate gates");
            session.RecordOpeningOutcome(firstOffer, "accepted");
            Require(!session.CanOfferOpening(), "An accepted invitation does not trigger another immediate request");
            clock = clock.AddMinutes(5);
            var second = session.PlanOpening(settings.Proactive, null);
            Require(second != null && second.Topic.Id != first.Topic.Id && second.Subject != first.Subject,
                "Persisted feedback rotates the category and concrete subject");
            string text2 = await session.GenerateOpeningAsync(second.Topic, CancellationToken.None, plan: second);
            Require(OpeningMatches(second, text2) && text2 != text1, "Second real opener is relevant and distinct");
            Console.WriteLine("Second (" + second.Topic.Id + " / " + second.Subject + " / " + second.Source + " / " + second.Direction.Label + ", fallback=" +
                (text2 == second.Direction.BackupQuestion.Replace("{0}", second.Subject)) + "): " + text2);
            string secondOffer = session.RecordOpeningShown(second, text2);
            Require(secondOffer != null, "Second novel opener passes the display gate");
            session.RecordOpeningOutcome(secondOffer, "later");
            clock = clock.AddMinutes(5);
            Require(!session.CanOfferOpening(), "Snoozing prevents an immediate third call");
        }
    }

    private static bool OpeningMatches(ChatOpeningPlan plan, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Contains("极限攀岩")) return false;
        var cues = plan.Topic.Id == "study" ? new[] { "研究", "实验", "流体", "多相流", "piv", "科研", "测速" } :
            new[] { "摄影", "照片", "星空", "观星", "古典乐", "音乐", "拍摄" };
        return cues.Any(cue => text.IndexOf(cue, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
