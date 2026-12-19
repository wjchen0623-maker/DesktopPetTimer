using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

// Only via Test.ps1 -ProbeSource. Two real requests, never part of offline regression.
internal static class ReminderLiveCheck
{
    private static int Main()
    {
        try { Run().GetAwaiter().GetResult(); return 0; }
        catch (Exception error)
        {
            // Neither provider diagnostics nor the settings or message bodies belong in the log.
            Console.Error.WriteLine("FAIL reminder greeting: " + error.GetType().Name);
            return 1;
        }
    }

    private static async Task Run()
    {
        string production = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DesktopPetTimer", "Chat");
        var connection = new ChatStorage(production).LoadSettings();
        connection.ValidateConnection(true);
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "synthetic-" + Guid.NewGuid().ToString("N"));
        var shared = new ChatStorage(root);
        var settings = new ChatSettings {
            ReminderTopics = true, ReminderHistoryTopics = true, ReminderModelGreetings = true,
            Proactive = new ChatProactiveSettings { Enabled = true, QuietStartHour = 0, QuietEndHour = 0,
                PersonalizedOpenings = true, UseRecentConversationForOpenings = true }
        };
        // The real connection lives in memory only. Use an independent synthetic clock for the quota.
        shared.SaveSettings(settings);
        var now = new DateTimeOffset(2030, 4, 10, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2030, 4, 10, 12, 0, 0)));
        foreach (bool history in new[] { false, true })
        {
            var role = new ChatCharacter("test-" + Guid.NewGuid().ToString("N"), history ? "测试角色乙" : "测试角色甲",
                "请用一句简短的中文问候，保留日程标题。");
            var start = now.DateTime.AddDays(history ? -1 : 0).AddMinutes(15);
            var hint = new ReminderChatHint {
                EventId = Guid.NewGuid().ToString("N"), Title = history ? "纸桥实验" : "风筝展览",
                LocalStart = start, LocalEnd = start.AddHours(1), Historical = history
            };
            var client = new AuditClient(role, hint);
            using (var session = new ChatSession(role.OpenStorage(root), client, () => now.ToUniversalTime(), role, shared))
            {
                session.Settings.Model = connection.Model;
                session.Settings.ServiceUrl = connection.ServiceUrl;
                session.Settings.ApiKey = connection.ApiKey;
                session.Draft = "隔离草稿";
                session.Memory.Add("独立记忆仅供测试", session.CurrentConversation.Id);
                if (!history) session.PublicMemory.Save(null, "公共记忆仅供测试", true, new string[0]);
                Require(await session.GenerateOpeningAsync(null, CancellationToken.None, hint) == null, "event denied");
                hint.AllowModel = true;
                session.CurrentOptions.BlockReminderOpenings = true;
                Require(await session.GenerateOpeningAsync(null, CancellationToken.None, hint) == null, "conversation denied");
                session.CurrentOptions.BlockReminderOpenings = false;
                session.Settings.ReminderModelGreetings = false;
                Require(await session.GenerateOpeningAsync(null, CancellationToken.None, hint) == null, "model denied");
                session.Settings.ReminderModelGreetings = true;
                Require(client.Calls == 0, "no requests before consent");
                var timer = Stopwatch.StartNew();
                string reply = await session.GenerateOpeningAsync(null, CancellationToken.None, hint);
                Require(client.Calls == 1 && !string.IsNullOrWhiteSpace(reply) && reply.Contains(hint.Title),
                    "one live greeting for the expected event");
                Console.WriteLine("PASS {0} live greeting, {1} chars, {2} ms", history ? "history" : "upcoming",
                    reply.Length, timer.ElapsedMilliseconds);
                Require(await session.GenerateOpeningAsync(null, CancellationToken.None, hint) == null && client.Calls == 1,
                    "no duplicate request during cooldown");
                Require(session.Draft == "隔离草稿", "draft preserved");
            }
            now = now.AddHours(1);
        }
    }

    private sealed class AuditClient : IChatModelClient
    {
        private readonly ChatModelClient client = new ChatModelClient();
        private readonly ChatCharacter role;
        private readonly ReminderChatHint hint;
        internal int Calls;
        internal AuditClient(ChatCharacter role, ReminderChatHint hint) { this.role = role; this.hint = hint; }

        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken token)
        {
            string facts = ChatStorage.Json().Serialize(new { title = hint.Title, start = hint.LocalStart.ToString("yyyy-MM-dd HH:mm"),
                end = hint.LocalEnd.ToString("yyyy-MM-dd HH:mm") });
            Require(++Calls == 1 && hint.AllowModel && settings.ReminderModelGreetings && messages.Count == 2 &&
                messages[0].role == "system" && messages[0].content.StartsWith(role.IdentityPrompt + role.BundledPersona, StringComparison.Ordinal)
                && !messages[0].content.Contains("隔离草稿") && !messages[0].content.Contains("记忆仅供测试")
                && !messages[0].content.Contains(hint.Historical ? "风筝展览" : "纸桥实验")
                && messages[1].role == "user" && messages[1].content == facts, "minimal role and event context");
            return client.ReplyAsync(settings, messages, token);
        }

        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation)
        { throw new InvalidOperationException(); }
        public void Dispose() { client.Dispose(); }
    }

    private static void Require(bool ok, string check)
    {
        if (!ok) { Console.Error.WriteLine("FAIL " + check); throw new InvalidOperationException(); }
        Console.WriteLine("PASS " + check);
    }
}
