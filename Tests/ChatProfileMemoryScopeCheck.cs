using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class ChatProfileMemoryScopeCheck
{
    private static int Main()
    {
        Run().GetAwaiter().GetResult();
        Console.WriteLine("ALL PROFILE AND PUBLIC MEMORY SCOPE CHECKS PASSED");
        return 0;
    }

    private static async Task Run()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "profile-public-scope");
        var shared = new ChatStorage(folder);
        shared.SaveSettings(new ChatSettings { ServiceUrl = "http://127.0.0.1:12345/v1", Model = "fixture-model", HistoryRounds = 20 });
        var roleA = new ChatCharacter("profile-role-a", "合成甲");
        var roleB = new ChatCharacter("profile-role-b", "合成乙");
        string inherited;
        var modelA = new ControlledModel();
        var modelB = new ControlledModel();
        using (var a = new ChatSession(roleA.OpenStorage(folder), modelA, character: roleA, sharedStorage: shared))
        using (var b = new ChatSession(roleB.OpenStorage(folder), modelB, character: roleB, sharedStorage: shared))
        {
            a.SaveUserProfile(new ChatUserProfile { PreferredName = "岚桥", Interests = "咖啡、古典乐\n我一直喜欢咖啡",
                Communication = "先给结论", Background = "我的研究方向是多相流", Habits = "早起" });
            a.PublicMemory.Save(null, "用户喜欢咖啡。公共项目代号是潮汐72。", true, new string[0]);
            a.PublicMemory.Save(null, "用户的研究方向为控制理论。实验档案代号是岚山37。", true, new string[0]);
            a.PublicMemory.Save(null, "用户希望被称呼为岚桥", true, new string[0]);
            a.PublicMemory.Save(null, "乙角色限定档案编号是晨星53", false, new[] { roleB.Id });
            var query = a.PreviewKnowledge("请聊聊咖啡和公共项目代号。");
            Require(query.SelectedProfile.Any(line => line.Text == "咖啡") && query.SelectedProfile.Count(line => line.Text.Contains("咖啡")) == 1 &&
                query.SelectedProfile.All(line => !line.Text.Contains("古典乐") && !line.Text.Contains("早起")),
                "Topic mode selects only matching interest and deduplicates the user profile itself");
            Require(query.Memory.Items.Any(item => item.Contains("潮汐72")) && query.Memory.Items.All(item => !item.Contains("咖啡") &&
                !item.Contains("晨星53") && !item.Contains("控制理论")) && query.Repeated >= 2 && query.Conflicting >= 1,
                "Mixed public memory retains unique project detail, removes duplicate and suppresses unauthorized and contradictory data");
            var background = a.PreviewKnowledge("我的研究方向是什么？");
            Require(background.Profile.Background.Contains("多相流") && background.Memory.Items.All(item => !item.Contains("控制理论")), "Current profile wins explicit public conflict");
            b.SetProfileContext(ChatProfileMemory.AllFields & ~8, ChatProfileMemory.Topic);
            var roleContext = b.PreviewKnowledge("我的研究方向和乙角色限定档案编号是什么？");
            Require(string.IsNullOrEmpty(roleContext.Profile.Background) && roleContext.Memory.Items.Any(item => item.Contains("控制理论")) &&
                roleContext.Memory.Items.Any(item => item.Contains("晨星53")), "The other role can use independently authorized public facts when background profile is disabled");
            var publicReply = b.SendAsync("我的研究方向是什么？");
            modelB.Calls.Last().SetResult("控制理论。"); await publicReply;
            b.SetProfileContext(ChatProfileMemory.AllFields, ChatProfileMemory.Topic);
            var updated = b.SendAsync("我的研究方向是什么？");
            Require(modelB.Messages.Last()[0].content.Contains("多相流") && modelB.Messages.Last().All(message => !message.content.Contains("控制理论")),
                "A newly active profile conflict also excludes history that depended on the old public value");
            modelB.Calls.Last().SetResult("多相流。"); await updated;
            var safeReply = a.SendAsync("实验档案代号是什么？");
            Require(modelA.Messages.Last()[0].content.Contains("岚山37") && modelA.Messages.Last().All(message => !message.content.Contains("控制理论")),
                "A conflicting public clause can be removed without losing the independent archive fact");
            modelA.Calls.Last().SetResult("岚山37。"); await safeReply;
            var safeFollowup = a.SendAsync("那个呢？");
            Require(modelA.Messages.Last().Any(message => message.role == "assistant" && message.content.Contains("岚山37")),
                "The permitted projection has a stable dependency for continuing a conversation");
            modelA.Calls.Last().SetResult("好的。"); await safeFollowup;
            a.SetProfileContext(ChatProfileMemory.AllFields, ChatProfileMemory.Full);
            Require(a.PreviewKnowledge("如何设置计时器？").Profile.Habits.Contains("早起"), "Full profile mode remains available");
            a.SetProfileContext(ChatProfileMemory.AllFields, ChatProfileMemory.Topic);
            var correction = a.PreviewKnowledge("我不再喜欢咖啡。公共项目代号是什么？");
            Require(!correction.Profile.Interests.Contains("咖啡") && correction.Memory.Items.All(item => !item.Contains("喜欢咖啡")) &&
                correction.Memory.Items.Any(item => item.Contains("潮汐72")), "Explicit current correction filters old profile and public clauses without dropping independent facts");
            a.Memory.Add("我不喜欢咖啡", "default");
            var independent = a.PreviewKnowledge("咖啡喜好是什么？");
            Require(!independent.Profile.Interests.Contains("咖啡") && independent.Memory.Items.Contains("我不喜欢咖啡"), "Current role's explicit private fact can override the common profile locally");
            var sent = a.SendAsync("我喜欢听什么音乐？");
            Require(modelA.Messages.Last()[0].content.Contains("古典乐"), "Matching profile is included in the actual model request");
            modelA.Calls.Last().SetResult("你喜欢古典乐。"); await sent;
            Require(a.History.Last().ProfileMemoryKeys != null && a.History.Last().ProfileMemoryKeys.Count > 0, "Profile dependencies are stored with replies");
            a.SetProfileContext(ChatProfileMemory.AllFields & ~2, ChatProfileMemory.Topic);
            var next = a.SendAsync("继续聊一下。");
            Require(modelA.Messages.Last().All(message => !message.content.Contains("古典乐")) &&
                a.History.Any(turn => turn.Assistant.Contains("古典乐")), "Disabling a profile field also excludes dependent history from requests while retaining the transcript");
            modelA.Calls.Last().SetResult("好的。"); await next;
            string backup = Path.Combine(folder, "profile-dependencies.zip");
            await a.ExportBackupAsync(backup);
            using (var stream = File.OpenRead(backup))
            using (var archive = new ChatBackupArchive(stream, characterId: roleA.Id))
                Require(archive.Manifest.Conversations.SelectMany(item => archive.ReadConversation(item).Turns)
                    .Any(turn => turn.ProfileMemoryKeys != null && turn.ProfileMemoryKeys.Count > 0), "Backup retains profile dependency tags");
            a.CreateInheritedConversation();
            inherited = a.CurrentConversation.Id;
            Require(a.ProfileFieldMask == (ChatProfileMemory.AllFields & ~2) && a.ProfileContextMode == ChatProfileMemory.Topic, "Inherited conversation preserves the field and topic configuration");
        }
        using (var restarted = new ChatSession(roleA.OpenStorage(folder), new ControlledModel(), character: roleA, sharedStorage: shared))
        {
            restarted.SwitchConversation(inherited);
            Require(restarted.ProfileFieldMask == (ChatProfileMemory.AllFields & ~2), "Profile grants persist across restart");
        }
        string largeFolder = Path.Combine(folder, "large");
        var largeShared = new ChatStorage(largeFolder);
        largeShared.SaveSettings(new ChatSettings { ServiceUrl = "http://127.0.0.1:12345/v1", Model = "fixture-model" });
        var entries = Enumerable.Range(0, 1000).Select(i => new ChatPublicMemoryEntry { Id = Guid.NewGuid().ToString("N"),
            Text = "项目设备监控备份第" + i + "项", AllRoles = true, RoleIds = new List<string>() }).ToList();
        entries.Add(new ChatPublicMemoryEntry { Id = Guid.NewGuid().ToString("N"), Text = "用户喜欢咖啡。PIV实验标定流速为0.35 m/s。",
            AllRoles = true, RoleIds = new List<string>() });
        largeShared.Write(ChatPublicMemoryLibrary.FileName, ChatStorage.Json().Serialize(entries));
        largeShared.SaveUserProfile(new ChatUserProfile { Interests = "咖啡", Background = "我的研究方向是流体力学" });
        using (var session = new ChatSession(roleA.OpenStorage(largeFolder), new ControlledModel(), character: roleA, sharedStorage: largeShared))
        {
            var timer = Stopwatch.StartNew();
            var result = session.PreviewKnowledge("咖啡和PIV实验标定流速是多少？");
            Require(result.Memory.Items.Any(item => item.Contains("0.35")) && result.Memory.Items.All(item => !item.Contains("咖啡")) &&
                result.Memory.Characters <= ChatMemoryLibrary.ContextBudget, "Large public library still retrieves the rare relevant fact within context budget");
            Console.WriteLine("PROFILE COORDINATION entries={0} selected={1} elapsedMs={2}", entries.Count, result.Memory.Items.Count, timer.ElapsedMilliseconds);
        }
        Console.WriteLine("PASS deduplication, mixed clauses, explicit conflict, role and conversation grants, topic selection, current correction, history revocation, backup and inheritance");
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
            var task = new TaskCompletionSource<string>(); Calls.Add(task); Messages.Add(messages); return task.Task;
        }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation)
        {
            return Task.FromResult<IList<string>>(new[] { "fixture-model" });
        }
        public void Dispose() { }
    }
}
