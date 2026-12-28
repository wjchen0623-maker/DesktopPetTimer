using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class ChatProactiveContentCheck
{
    private static int Main()
    {
        Run().GetAwaiter().GetResult();
        Console.WriteLine("ALL PROACTIVE CONTENT CHECKS PASSED");
        return 0;
    }

    private static async Task Run()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "proactive-content");
        var shared = new ChatStorage(folder);
        var settings = new ChatSettings { ServiceUrl = "http://127.0.0.1:12345/v1", Model = "fixture-model" };
        settings.Proactive.Enabled = settings.Proactive.PersonalizedOpenings = true;
        settings.Proactive.OpeningDepth = ChatOpeningContent.Deep;
        settings.Proactive.IntervalMinutes = 5;
        settings.Proactive.DailyLimit = 12;
        settings.Proactive.QuietStartHour = settings.Proactive.QuietEndHour = 0;
        settings.Proactive.Topics = new[] { "study" };
        shared.SaveSettings(settings);
        var now = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var role = new ChatCharacter("content-a", "合成甲");
        var journal = new ChatOpeningJournal(shared);
        // Journal files produced before direction feedback remain readable.
        shared.Write(ChatOpeningJournal.FileName, "{\"LastInteractionUtcTicks\":0,\"Offers\":[]}");
        Require(journal.Load().Preferences.Count == 0, "Legacy journal loads");
        ChatOpeningPlan plan;
        string offer, conversation;
        using (var session = new ChatSession(role.OpenStorage(folder), new FixtureModel(), () => now, role, shared))
        {
            session.SaveUserProfile(new ChatUserProfile { Background = "我的研究方向是多相流", Interests = "摄影" });
            conversation = session.CurrentConversation.Id;
            plan = session.PlanOpening(settings.Proactive, null);
            Require(plan.Subject.Contains("多相流") && plan.Direction.Depth == ChatOpeningContent.Deep && plan.AngleGuide.Contains("控制变量"), "Deep scientific plan includes domain and direction");
            var light = settings.Proactive.Snapshot(); light.OpeningDepth = ChatOpeningContent.Light;
            Require(session.PlanOpening(light, null).Direction.Depth == ChatOpeningContent.Light, "Light setting changes direction");
            var interest = settings.Proactive.Snapshot(); interest.Topics = new[] { "interests" };
            Require(session.PlanOpening(interest, null).AngleGuide.Contains("构图"), "Photography supplies different domain cues");
            string concrete = "研究多相流时，你会如何区分流速和气泡尺寸的影响？";
            Require(ChatOpeningContent.Improve(concrete, plan) == concrete, "Concrete single question is retained");
            Require(ChatOpeningContent.Improve("今天吃了什么？", plan).Contains("多相流"), "Off-topic output is replaced locally");
            Require(ChatOpeningContent.Improve("多相流是什么？你怎么研究？", plan).Count(c => c == '？') == 1, "Multiple questions collapse to one");
            string text = await session.GenerateOpeningAsync(plan.Topic, CancellationToken.None, plan: plan);
            Require(text != FixtureModel.Generic && text.Contains("多相流") && text.Length <= 80, "A generic provider answer is improved without a second call");
            offer = session.RecordOpeningShown(plan, text);
            Require(offer != null, "Improved question passes display gate");
            session.RecordOpeningOutcome(offer, "accepted");
            session.AcceptOpening(text, false, null, offer);
            Require(journal.Load().PreferenceScore("direction", plan.Direction.Id, "study", role.Id, conversation, now) == 1,
                "Acceptance increases the current direction slightly");
        }
        now = now.AddMinutes(1);
        var model = new FixtureModel();
        using (var restarted = new ChatSession(role.OpenStorage(folder), model, () => now, role, shared))
        {
            await restarted.SendAsync("谢谢你的分享");
            Require(journal.Load().Offers.Single().FollowUpFeedback == 0, "Acknowledgement is neutral after restart");
            await restarted.SendAsync("我认为气泡尺寸会改变界面受力");
            var state = journal.Load();
            Require(state.Offers.Single().FollowUpFeedback == 1 && state.PreferenceScore("direction", plan.Direction.Id, "study", role.Id, conversation, now) == 3,
                "A substantive reply after restart reinforces the accepted direction once");
            Require(state.PreferenceScore("subject", plan.SubjectKey, "study", role.Id, conversation, now) == 3 &&
                state.PreferenceScore("direction", plan.Direction.Id, "study", "other-role", conversation, now) == 0 &&
                state.PreferenceScore("direction", plan.Direction.Id, "study", role.Id, "other-conversation", now) == 2,
                "Subject learns; other roles are isolated and same-role conversations use weaker signals");
            await restarted.SendAsync("还有就是气泡破碎的临界条件");
            Require(journal.Load().Preferences.All(p => p.Score == 3), "Follow-up can be counted only once");
            await restarted.SendAsync("聊科技");
            Require(model.LastMessages.Any(message => message.content.Contains("机制与关键变量") || message.content.Contains("证据与验证") || message.content.Contains("应用与边界")) &&
                journal.Load().Offers.Count == 1, "Explicit opening uses a direction without recording an unsolicited offer");
        }
        now = now.AddHours(49);
        var alternate = new ChatOpeningPlan { Topic = plan.Topic, Direction = plan.Direction, Angle = plan.Angle, SubjectKey = plan.SubjectKey };
        string rejected = journal.MarkShown(alternate, role.Id, conversation, "如何测量界面张力对多相流的影响？", now, settings.Proactive);
        Require(rejected != null, "Expired subject cooldown permits a new offer");
        journal.Resolve(rejected, "direction-rejected", now);
        var learned = journal.Load();
        Require(learned.DirectionRejectedRecently(plan.Direction.Id, role.Id, conversation, now) &&
            !learned.DirectionRejectedRecently(plan.Direction.Id, "other-role", conversation, now) && !learned.RejectedRecently("study", now),
            "Direction rejection is scoped and does not suppress the category");
        Require(learned.PreferenceScore("direction", plan.Direction.Id, "study", role.Id, conversation, now) == 0 &&
            learned.PreferenceScore("subject", plan.SubjectKey, "study", role.Id, conversation, now) == 3,
            "Direction rejection lowers only the direction score");
        Require(learned.PreferenceScore("subject", plan.SubjectKey, "study", role.Id, conversation, now.AddDays(31)) == 2, "Preference decays with time");
        Require(ChatOpeningContent.Pick(plan, settings.Proactive, learned, now, role.Id, conversation, true).Id != plan.Direction.Id,
            "Planner avoids explicitly rejected directions");
        now = now.AddHours(49);
        string disabled = journal.MarkShown(alternate, role.Id, conversation, "多相流中的模型尺度应该怎样选取？", now, settings.Proactive);
        Require(disabled != null, "New offer after cooldown");
        journal.Resolve(disabled, "accepted", now, false);
        Require(journal.Load().PreferenceScore("subject", plan.SubjectKey, "study", role.Id, conversation, now) == 3,
            "Learning disabled leaves scores unchanged");
        Require(!File.ReadAllText(Path.Combine(folder, ChatOpeningJournal.FileName)).Contains("多相流"), "Journal retains hashes rather than subject or dialogue text");
        Console.WriteLine("PASS depth, domain cues, local fallback, explicit requests, restart, scoped feedback, neutral reply, decay and disabled learning");
    }

    private static void Require(bool valid, string message)
    { if (!valid) throw new InvalidOperationException(message); }

    private sealed class FixtureModel : IChatModelClient
    {
        internal const string Generic = "最近在多相流研究中有什么有趣的新发现吗？";
        internal IList<ChatMessage> LastMessages;
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        { LastMessages = messages; return Task.FromResult(Generic); }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation)
        { return Task.FromResult<IList<string>>(new[] { "fixture-model" }); }
        public void Dispose() { }
    }
}
