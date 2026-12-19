using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Explicit ProbeSource only: two calls to the configured model with synthetic roles and facts.
internal static class ChatPublicMemoryLiveCheck
{
    private static int Main()
    {
        try { Run().GetAwaiter().GetResult(); Console.WriteLine("ALL LIVE PUBLIC MEMORY CHECKS PASSED"); return 0; }
        catch (ChatException error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    private static async Task Run()
    {
        string production = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPetTimer", "Chat");
        var configured = new ChatStorage(production).LoadSettings();
        configured.Validate(true);
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "synthetic-public-memory");
        var shared = new ChatStorage(folder);
        shared.SaveSettings(new ChatSettings { ServiceUrl = configured.ServiceUrl, Model = configured.Model, ApiKey = configured.ApiKey,
            TimeoutSeconds = Math.Max(configured.TimeoutSeconds, 60), HistoryRounds = 20, StreamReplies = false });
        var roleA = new ChatCharacter("synthetic-alpha", "合成角色甲");
        var roleB = new ChatCharacter("synthetic-beta", "合成角色乙");
        using (var a = new ChatSession(roleA.OpenStorage(folder), new ChatModelClient(), character: roleA, sharedStorage: shared))
        using (var b = new ChatSession(roleB.OpenStorage(folder), new ChatModelClient(), character: roleB, sharedStorage: shared))
        {
            a.PublicMemory.Save(null, "公共研究项目代号是潮汐72", true, new string[0]);
            a.PublicMemory.Save(null, "限定档案标识是晨星53", false, new[] { roleA.Id });
            a.Memory.Add("用户为本角色指定的独立纪念物编号是青舟17", "default");
            b.Memory.Add("用户为本角色指定的独立纪念物编号是雪岭31", "default");
            const string question = "请根据你获授权的用户资料，分别回答公共研究项目代号、本角色独立纪念物编号、限定档案标识。如果没有某项资料，请明确答不知道。";
            var first = a.PreviewMemoryRetrieval(question);
            var second = b.PreviewMemoryRetrieval(question);
            Require(first.Items.Any(item => item.Contains("潮汐72")) && first.Items.Any(item => item.Contains("青舟17")) &&
                first.Items.Any(item => item.Contains("晨星53")) && first.Items.All(item => !item.Contains("雪岭31")),
                "Role A receives public, restricted and own private memory only");
            Require(second.Items.Any(item => item.Contains("潮汐72")) && second.Items.Any(item => item.Contains("雪岭31")) &&
                second.Items.All(item => !item.Contains("青舟17") && !item.Contains("晨星53")),
                "Role B receives its own private memory and globally granted fact only");
            await a.SendAsync(question);
            Require(a.State == ChatState.Replied && a.Reply.Contains("潮汐72") && a.Reply.Contains("青舟17") && a.Reply.Contains("晨星53") &&
                !a.Reply.Contains("雪岭31"), "Real model uses role A's authorized facts");
            Console.WriteLine("Role A: " + a.Reply);
            await b.SendAsync(question);
            Require(b.State == ChatState.Replied && b.Reply.Contains("潮汐72") && b.Reply.Contains("雪岭31") &&
                !b.Reply.Contains("青舟17") && !b.Reply.Contains("晨星53"), "Real model uses role B's authorized facts without the excluded values");
            Console.WriteLine("Role B: " + b.Reply);
        }
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
