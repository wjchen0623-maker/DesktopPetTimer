using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class ChatProactivePlanningCheck
{
    private static int Main()
    {
        Run().GetAwaiter().GetResult();
        Console.WriteLine("ALL PROACTIVE PLANNING CHECKS PASSED");
        return 0;
    }

    private static async Task Run()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "proactive-planning");
        var shared = new ChatStorage(folder);
        var config = new ChatSettings { ServiceUrl = "http://127.0.0.1:12345/v1", Model = "fixture-model" };
        config.Proactive.Enabled = true; config.Proactive.PersonalizedOpenings = true;
        config.Proactive.IntervalMinutes = 5; config.Proactive.DailyLimit = 12;
        config.Proactive.QuietStartHour = config.Proactive.QuietEndHour = 0;
        config.Proactive.Topics = new[] { "study", "interests", "life", "gossip" };
        shared.SaveSettings(config);
        var now = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var roleA = new ChatCharacter("planning-a", "合成甲");
        var roleB = new ChatCharacter("planning-b", "合成乙");
        var storage = roleA.OpenStorage(folder);
        storage.SaveHistory(new List<ChatTurn> { new ChatTurn { User = "下次聊摄影。", Assistant = "没问题。", TimeUtc = now.AddHours(-1).ToString("o") } });
        var model = new ControlledModel();
        string firstText = "在流体力学研究里，你会先验证边界条件还是流速对结果的影响？";
        using (var a = new ChatSession(storage, model, () => now, roleA, shared))
        using (var b = new ChatSession(roleB.OpenStorage(folder), new ControlledModel(), () => now, roleB, shared))
        {
            a.SaveUserProfile(new ChatUserProfile { Background = "我的研究方向是流体力学" });
            a.PublicMemory.Save(null, "我喜欢古典乐", true, new string[0]);
            a.PublicMemory.Save(null, "我喜欢电影星际穿越", false, new[] { roleB.Id });
            a.Memory.Add("我喜欢收藏矿物标本", "default");
            string privateId = a.Memory.Notes.Last().Id;
            var study = Topic(config.Proactive, "study");
            var interest = Topic(config.Proactive, "interests");
            var researchPlan = a.PlanOpening(study, null);
            Require(researchPlan.Subject.Contains("流体力学") && researchPlan.Source.Contains("用户画像"), "Authorized background supplies a concrete research subject");
            var privatePlan = a.PlanOpening(interest, null);
            Require(privatePlan.Subject.Contains("矿物标本") && privatePlan.Source.Contains("角色记忆"), "Independent role memory contributes a concrete interest");
            a.Memory.SetEnabled(privateId, "default", false);
            Require(await a.GenerateOpeningAsync(privatePlan.Topic, CancellationToken.None, plan: privatePlan) == null && model.Calls.Count == 0,
                "A revoked seed is rechecked before spending model tokens");
            var publicPlan = a.PlanOpening(interest, null);
            Require(publicPlan.Subject.Contains("古典乐") && publicPlan.Source.Contains("公共记忆") && !publicPlan.Subject.Contains("星际"),
                "Public memory contributes only according to role grants");
            a.SetPublicMemoryEnabled(false);
            Require(a.PlanOpening(interest, null).Subject == null, "Unauthorized memory and recent chat are not used as topic seeds");
            var withRecent = interest.Snapshot(); withRecent.UseRecentConversationForOpenings = true;
            var recent = a.PlanOpening(withRecent, null);
            Require(recent.Subject == "摄影" && recent.Source.Contains("近期聊天"), "Recent conversation supplies an expressly enabled continuation cue");
            a.SetPublicMemoryEnabled(true); a.Memory.SetEnabled(privateId, "default", true);

            var first = a.GenerateOpeningAsync(researchPlan.Topic, CancellationToken.None, plan: researchPlan);
            Require(model.Calls.Count == 1 && model.Messages[0][1].content.Contains("流体力学") &&
                model.Messages[0].All(message => !message.content.Contains("星际穿越") && !message.content.Contains("下次聊摄影")),
                "Actual prompt uses the planned subject without unauthorized role or history");
            model.Calls[0].SetResult(firstText);
            Require(await first == firstText, "First model opener generated");
            string firstId = a.RecordOpeningShown(researchPlan, firstText);
            Require(firstId != null && !b.CanOfferOpening(), "Cross-role pacing starts when the invitation is shown");
            now = now.AddMinutes(1); a.RecordOpeningOutcome(firstId, "later");
            now = now.AddMinutes(9);
            Require(!b.CanOfferOpening(), "Later defers globally for two intervals from the response");
            now = now.AddMinutes(1);
            Require(b.CanOfferOpening(), "First pause eventually clears");
            var second = b.PlanOpening(config.Proactive, null);
            Require(second != null && second.Topic.Id != researchPlan.Topic.Id, "A different controller uses persistent category rotation");
            string secondId = b.RecordOpeningShown(second, "最近有没有值得推荐的有趣作品？");
            Require(secondId != null, "Second invitation displayed");
            b.RecordOpeningOutcome(secondId, "ignored");
            now = now.AddMinutes(19);
            Require(!a.CanOfferOpening(), "Two consecutive unattended offers back off to four intervals");
            now = now.AddMinutes(1);
            Require(a.CanOfferOpening(), "Backoff expires at the expected time");
            var repeatCategory = b.PlanOpening(Topic(config.Proactive, second.Topic.Id), null);
            Require(repeatCategory != null && repeatCategory.Angle != second.Angle &&
                (second.SubjectKey == null || repeatCategory.SubjectKey != second.SubjectKey),
                "When only one category is selected, the concrete subject and angle still rotate");
            var duplicate = a.GenerateOpeningAsync(privatePlan.Topic, CancellationToken.None, plan: privatePlan);
            Require(model.Calls.Count == 2, "One new scheduled request reaches the resolver");
            model.Calls[1].SetResult(firstText);
            Require(await duplicate == null && model.Calls.Count == 2, "A repeated model opener is suppressed without a retry call");
            string thirdId = a.RecordOpeningShown(privatePlan, "你最近有没有收集到有趣的矿物标本？");
            Require(thirdId != null, "Novel third invitation may be shown");
            a.RecordOpeningOutcome(thirdId, "rejected");
            Require(a.PlanOpening(interest, null) == null, "Explicit rejection pauses that category for 24 hours");
            var journal = new ChatOpeningJournal(shared);
            journal.ObserveInteraction(now);
            now = now.AddMinutes(5);
            Require(a.CanOfferOpening() && a.PlanOpening(study, null) != null, "A real interaction resets accumulated backoff, other topics remain available");
            a.SetOrdinaryOpeningsEnabled(false);
            Require(!a.CanOfferOpening() && a.PlanOpening(study, null) == null && !a.CurrentOptions.BlockReminderOpenings,
                "The conversation can disable ordinary openings independently of reminder invitations");
            a.SetOrdinaryOpeningsEnabled(true);
            var saved = File.ReadAllText(Path.Combine(folder, ChatOpeningJournal.FileName));
            Require(!saved.Contains("流体力学") && !saved.Contains("矿物标本") &&
                journal.Load().Offers.Count == 3 && journal.Load().Repeats(firstText, now), "Persistent engagement contains only fingerprints and feedback");
        }
        using (var restarted = new ChatSession(roleA.OpenStorage(folder), new ControlledModel(), () => now, roleA, shared))
        {
            Require(restarted.PlanOpening(Topic(config.Proactive, "interests"), null) == null && restarted.CanOfferOpening(),
                "Category rejection and pacing recovery survive restart");
            now = now.AddHours(25);
            Require(restarted.PlanOpening(Topic(config.Proactive, "interests"), null) != null, "Category cooldown is bounded");
        }
        string largeFolder = Path.Combine(folder, "large");
        var largeShared = new ChatStorage(largeFolder);
        largeShared.SaveSettings(config);
        var entries = Enumerable.Range(0, 1000).Select(i => new ChatPublicMemoryEntry { Id = Guid.NewGuid().ToString("N"),
            Text = "科研实验设备备份记录第" + i + "项", AllRoles = true, RoleIds = new List<string>() }).ToList();
        entries.Add(new ChatPublicMemoryEntry { Id = Guid.NewGuid().ToString("N"), Text = "我喜欢观测星空", AllRoles = true, RoleIds = new List<string>() });
        largeShared.Write(ChatPublicMemoryLibrary.FileName, ChatStorage.Json().Serialize(entries));
        using (var session = new ChatSession(roleA.OpenStorage(largeFolder), new ControlledModel(), () => now, roleA, largeShared))
        {
            var timer = Stopwatch.StartNew();
            var plan = session.PlanOpening(config.Proactive, null);
            Require(plan.Topic.Id == "interests" && plan.Subject.Contains("星空"), "A rare explicit interest outranks a thousand generic research records");
            Console.WriteLine("PROACTIVE PLANNING publicEntries={0} subject={1} elapsedMs={2}", entries.Count, plan.Subject, timer.ElapsedMilliseconds);
        }
        Console.WriteLine("PASS four authorized sources, revocation before call, persistent rotation, rejection, two-stage backoff, duplicate suppression, restart and per-conversation control");
    }

    private static ChatProactiveSettings Topic(ChatProactiveSettings settings, string id)
    {
        var clone = settings.Snapshot(); clone.Topics = new[] { id }; return clone;
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    private sealed class ControlledModel : IChatModelClient
    {
        internal readonly List<TaskCompletionSource<string>> Calls = new List<TaskCompletionSource<string>>();
        internal readonly List<IList<ChatMessage>> Messages = new List<IList<ChatMessage>>();
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        {
            var result = new TaskCompletionSource<string>(); Calls.Add(result); Messages.Add(messages); return result.Task;
        }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation)
        {
            return Task.FromResult<IList<string>>(new[] { "fixture-model" });
        }
        public void Dispose() { }
    }
}
