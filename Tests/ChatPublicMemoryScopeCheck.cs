using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

// Offline regression; uses a controlled model and synthetic role storage.
internal static class ChatPublicMemoryScopeCheck
{
    private static readonly string root = AppDomain.CurrentDomain.BaseDirectory;
    private static int Main()
    {
        TestPublicMemoryScopes().GetAwaiter().GetResult();
        Console.WriteLine("ALL PUBLIC MEMORY SCOPE CHECKS PASSED");
        return 0;
    }

    private static ChatSettings Config()
    {
        return new ChatSettings { ServiceUrl = "http://127.0.0.1:12345/v1", Model = "local-fixture-model", ApiKey = "fixture-key-not-a-real-secret" };
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class ControlledModel : IChatModelClient
    {
        internal readonly List<TaskCompletionSource<string>> Calls = new List<TaskCompletionSource<string>>();
        internal readonly List<IList<ChatMessage>> Messages = new List<IList<ChatMessage>>();
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        {
            var result = new TaskCompletionSource<string>();
            Calls.Add(result); Messages.Add(messages); return result.Task;
        }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation)
        {
            return Task.FromResult<IList<string>>(new[] { "fixture-model" });
        }
        public void Dispose() { }
    }

    static async Task TestPublicMemoryScopes()
    {
        string folder = Path.Combine(root, "public-memory-scope");
        var shared = new ChatStorage(folder);
        var settings = Config(); settings.HistoryRounds = 20;
        shared.SaveSettings(settings);
        var roleA = new ChatCharacter("memory-role-a", "合成角色甲");
        var roleB = new ChatCharacter("memory-role-b", "合成角色乙");
        var roleC = new ChatCharacter("memory-role-c", "合成新角色");
        const string common = "公共项目代号是潮汐72";
        const string restricted = "限定任务编号是晨星53";
        const string privateA = "甲的独立记忆是青舟17";
        const string privateB = "乙的独立记忆是雪岭31";
        var modelA = new ControlledModel(); var modelB = new ControlledModel();
        string globalId, inheritedId;
        using (var a = new ChatSession(roleA.OpenStorage(folder), modelA, character: roleA, sharedStorage: shared))
        using (var b = new ChatSession(roleB.OpenStorage(folder), modelB, character: roleB, sharedStorage: shared))
        {
            a.Memory.Add(privateA, "default"); b.Memory.Add(privateB, "default");
            a.SaveUserProfile(new ChatUserProfile { PreferredName = "公共称呼测试星桥" });
            a.Memory.Add(restricted, "default");
            globalId = a.PublicMemory.Save(null, common, true, new string[0]);
            string selectedId = a.PublishMemory(a.Memory.Notes.Last().Id, restricted, false, new[] { roleA.Id });
            Require(a.PublicMemory.Reload().Single(item => item.Id == selectedId).SourceCharacterId == roleA.Id, "Explicit publication records its source role");
            var first = b.SendAsync("公共项目代号是什么？限定任务编号是什么？");
            string prompt = modelB.Messages.Last()[0].content;
            Require(prompt.Contains(common) && prompt.Contains(privateB) && prompt.Contains("公共称呼测试星桥") && !prompt.Contains(privateA) && !prompt.Contains(restricted) &&
                prompt.Contains("用户授权的公共记忆"), "Public and private scopes share one ranked request and restricted role stays excluded");
            modelB.Calls.Last().SetResult("公共项目代号是潮汐72。"); await first;
            Require(b.History.Last().PublicMemoryKeys != null && b.History.Last().PublicMemoryKeys.Count == 1, "Public content dependency is stored with the response");
            var queryA = a.SendAsync("公共项目代号和限定任务编号是什么？");
            prompt = modelA.Messages.Last()[0].content;
            Require(prompt.Contains(common) && prompt.Contains(restricted) && prompt.Contains(privateA) && !prompt.Contains(privateB) &&
                prompt.Split(new[] { restricted }, StringSplitOptions.None).Length == 2, "Authorized role recalls public and local details without duplicate text");
            modelA.Calls.Last().SetResult("好。"); await queryA;
            var third = b.SendAsync("那它呢？");
            modelB.Calls.Last().SetResult("潮汐72。"); await third;
            Require(b.History.Last().PublicMemoryKeys != null, "A subsequent reply inherits the allowed history's dependency");
            a.PublicMemory.Save(globalId, common, false, new[] { roleA.Id });
            var revoked = b.SendAsync("请继续讨论之前的问题。");
            Require(modelB.Messages.Last().All(message => !message.content.Contains("潮汐72")) && b.History.Any(turn => turn.Assistant.Contains("潮汐72")),
                "Revocation in another live role removes public recall and dependent history from the next model request while preserving transcript");
            modelB.Calls.Last().SetResult("收到。"); await revoked;
            a.PublicMemory.Save(globalId, common, true, new string[0]);
            b.SetPublicMemoryEnabled(false);
            var disabled = b.SendAsync("公共项目代号是什么？");
            Require(modelB.Messages.Last().All(message => !message.content.Contains("潮汐72")), "Per-conversation switch excludes public memory and dependent turns");
            modelB.Calls.Last().SetResult("收到。"); await disabled;
            b.SetPublicMemoryEnabled(true);
            a.PublicMemory.Save(globalId, "公共项目代号是云帆81", true, new string[0]);
            var changed = b.SendAsync("公共项目代号是什么？");
            Require(modelB.Messages.Last()[0].content.Contains("云帆81") && modelB.Messages.Last().All(message => !message.content.Contains("潮汐72")),
                "Editing a public fact invalidates history that depended on the previous content");
            modelB.Calls.Last().SetResult("云帆81。"); await changed;
            a.PublicMemory.Save(globalId, common, true, new string[0]);
            b.Memory.Add("我不喜欢咖啡", "default");
            a.PublicMemory.Save(null, "我喜欢咖啡", true, new string[0]);
            var conflict = b.PreviewMemoryRetrieval("咖啡偏好");
            Require(conflict.Items.Contains("我不喜欢咖啡") && !conflict.Items.Contains("我喜欢咖啡"), "Current authorized role facts override conflicting public facts");
            bool blocked = false;
            try { a.PublicMemory.Save(null, "我不喜欢咖啡", false, new[] { roleA.Id }); }
            catch (ChatException) { blocked = true; }
            Require(blocked, "Conflicting public facts cannot be published to overlapping roles");
            string backup = Path.Combine(folder, "public-dependency-backup.zip");
            await b.ExportBackupAsync(backup);
            using (var stream = File.OpenRead(backup))
            using (var archive = new ChatBackupArchive(stream, characterId: roleB.Id))
                Require(archive.Manifest.Conversations.SelectMany(item => archive.ReadConversation(item).Turns)
                    .Any(turn => turn.PublicMemoryKeys != null && turn.PublicMemoryKeys.Count > 0), "Portable backup preserves public-access dependencies");
            a.SetPublicMemoryEnabled(false); a.SetUserProfileEnabled(false);
            a.Memory.Add("已归档独立记忆", "default");
            a.Memory.ArchiveMemory(a.Memory.Notes.Last().Id, "default", DateTimeOffset.UtcNow);
            a.Memory.Add("未授权独立记忆");
            a.CreateInheritedConversation();
            inheritedId = a.CurrentConversation.Id;
            Require(a.History.Count == 0 && !a.UsesPublicMemory && !a.UsesUserProfile && a.Memory.ForConversation(inheritedId).Contains(privateA) &&
                !a.Memory.ForConversation(inheritedId).Contains("已归档独立记忆") && !a.Memory.ForConversation(inheritedId).Contains("未授权独立记忆"),
                "New inherited conversation copies only active role permissions and public/profile choices, with separate history");
            a.CreateConversation();
            Require(a.Memory.ForConversation(a.CurrentConversation.Id).Count == 0 && a.UsesPublicMemory, "Independent new conversation has no inherited role grants");
        }
        using (var restarted = new ChatSession(roleA.OpenStorage(folder), new ControlledModel(), character: roleA, sharedStorage: shared))
        {
            restarted.SwitchConversation(inheritedId);
            Require(!restarted.UsesPublicMemory && !restarted.UsesUserProfile && restarted.Memory.ForConversation(inheritedId).Contains(privateA), "Inherited grants survive restart");
        }
        using (var added = new ChatSession(roleC.OpenStorage(folder), new ControlledModel(), character: roleC, sharedStorage: shared))
        {
            var result = added.PreviewMemoryRetrieval("公共项目代号和限定任务编号");
            Require(result.Items.Contains(common) && !result.Items.Contains(restricted) && added.Memory.Notes.Count == 0,
                "A dynamically added role sees intentionally all-role public memory only");
        }
        Require(File.Exists(Path.Combine(folder, ChatPublicMemoryLibrary.FileName)) &&
            File.Exists(Path.Combine(folder, "characters", "role-" + roleA.Id, "shared-memory.json")),
            "Public and role-private memory persist in distinct files");
        Console.WriteLine("PASS public memory publication, dynamic roles, per-conversation consent, conflict priority, history revocation and independent inheritance");
    }

}
