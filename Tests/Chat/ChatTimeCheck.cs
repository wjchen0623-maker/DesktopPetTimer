using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class ChatTimeCheck
{
    static readonly TimeZoneInfo China = TimeZoneInfo.CreateCustomTimeZone("Test UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    static readonly DateTimeOffset Today = Time("2026-11-22T09:00:00+08:00");

    static int Main()
    {
        try { CheckContext(); CheckLimits(); CheckStorageAndSession().GetAwaiter().GetResult(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    static ChatSettings Config() { return new ChatSettings { ServiceUrl = "http://localhost/v1", Model = "test" }; }
    static DateTimeOffset Time(string value) { return DateTimeOffset.Parse(value, CultureInfo.InvariantCulture); }
    static ChatTurn Turn(string sent, string replied)
    {
        return new ChatTurn { User = "今天有点累，今晚早点休息", Assistant = "搭档，明天再聊也可以。", UserTimeUtc = sent, TimeUtc = replied };
    }
    static IList<ChatMessage> Context(ChatTurn turn, DateTimeOffset now, TimeZoneInfo zone)
    {
        return ChatContext.Build(Config(), new[] { turn }, "继续刚才的话题", now, zone);
    }
    static void CheckContext()
    {
        var yesterday = Turn("2026-11-21T15:00:00Z", "2026-11-21T15:02:00Z");
        var messages = Context(yesterday, Today, China);
        string prompt = messages[0].content;
        Require(prompt.Contains("2026-11-22 星期日 09:00:00 UTC+08:00") && prompt.Contains("上一轮回复在昨天") &&
            prompt.Contains("约0天9小时58分钟"), "Next-day continuation includes current local date, timezone and elapsed gap");
        Require(prompt.Contains("用户发送=2026-11-21") && prompt.Contains("角色回复=2026-11-21") &&
            prompt.Contains("相对于那条消息的日期理解"), "Old today/tomorrow refer to the historical message date");
        Require(messages.Count == 4 && messages[1].content == yesterday.User && messages[2].content == yesterday.Assistant &&
            messages[3].content == "继续刚才的话题", "Time metadata changes neither message roles nor message text");

        foreach (string[] dates in new[] {
            new[] { "2026-11-21T15:59:00Z", "2026-11-21T16:01:00Z" },
            new[] { "2026-12-31T23:59:00+08:00", "2027-01-01T00:01:00+08:00" },
            new[] { "2028-02-29T23:59:00+08:00", "2028-03-01T00:01:00+08:00" } })
        {
            prompt = Context(Turn(dates[0], dates[0]), Time(dates[1]), China)[0].content;
            Require(prompt.Contains("上一轮回复在昨天") && prompt.Contains("约0天0小时2分钟"), "Midnight/year/leap-day boundaries are calendar changes, not 24-hour waits");
        }
        prompt = Context(Turn(null, "2026-11-21T23:59:00Z"), Time("2026-11-22T00:01:00Z"), China)[0].content;
        Require(prompt.Contains("仍是同一自然日"), "A UTC date change alone does not mean the user's local day changed");
        prompt = Context(yesterday, Today.AddDays(3), China)[0].content;
        Require(prompt.Contains("已跨4个自然日"), "Several days of silence retain the actual gap");
        var pacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
        prompt = Context(Turn(null, "2026-11-01T08:59:00Z"), Time("2026-11-01T09:01:00Z"), pacific)[0].content;
        Require(prompt.Contains("UTC-07:00") && prompt.Contains("UTC-08:00") && prompt.Contains("约0天0小时2分钟") &&
            prompt.Contains("仍是同一自然日"), "DST changes use each timestamp's offset and real elapsed time");
        prompt = Context(Turn(null, "not-a-date"), Today, China)[0].content;
        Require(prompt.Contains("上一轮回复时间未知") && !prompt.Contains("上一轮回复在昨天"), "Missing or invalid old timestamps are never invented");
        prompt = Context(Turn(null, Today.AddHours(1).ToString("o")), Today, China)[0].content;
        Require(prompt.Contains("时钟调整") && !prompt.Contains("距上一轮回复约-"), "Clock rollback does not create negative elapsed-time claims");
        Console.WriteLine("PASS next-day/multi-day chat, local midnight, year/leap-day boundaries, DST and unknown/adjusted clocks");
    }
    static void CheckLimits()
    {
        var history = Enumerable.Range(0, 20).Select(i => new ChatTurn { User = "question " + i + new string('x', 500),
            Assistant = "reply " + i + new string('y', 500), UserTimeUtc = Today.AddMinutes(-50 + i).ToString("o"),
            TimeUtc = Today.AddMinutes(-49 + i).ToString("o") }).ToList();
        var config = Config(); config.HistoryRounds = 20;
        var messages = ChatContext.Build(config, history, "now", Today, China);
        Require(messages.Sum(m => m.content.Length) <= ChatContext.CharacterBudget && messages.Count < 42,
            "Time annotations fit inside the existing character budget");
        Require(messages[messages.Count - 2].content == history[19].Assistant && messages.Count % 2 == 0,
            "Budget truncation retains newest complete turns");
        int count = (messages.Count - 2) / 2;
        for (int i = 0; i < count; i++)
            Require(messages[0].content.Contains("后续历史第" + (i + 1).ToString("D2") + "轮：") &&
                messages[i * 2 + 1].content == history[20 - count + i].User, "Timeline indices match selected message order");
        config.HistoryRounds = 0;
        messages = ChatContext.Build(config, history, "now", Today, China);
        Require(messages.Count == 2 && messages[0].content.Contains("2026-11-22") && !messages[0].content.Contains("后续历史第") &&
            !messages[0].content.Contains("距上一轮回复"), "Zero history still receives current time without disclosing old chat timestamps");
        Console.WriteLine("PASS timestamp budget, complete-turn ordering and zero-history behavior");
    }
    static async Task CheckStorageAndSession()
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "time-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var storage = new ChatStorage(root);
        storage.SaveSettings(Config());
        File.WriteAllText(Path.Combine(root, "history.json"), ChatStorage.Json().Serialize(new[] {
            new { User = "旧版记录", Assistant = "仍然保留", TimeUtc = "2026-11-20T13:00:00.0000000Z" } }));
        var old = storage.LoadHistory();
        Require(old.Count == 1 && old[0].UserTimeUtc == null, "Old history loads without migration or invented send times");
        string prompt = Context(old[0], Today, China)[0].content;
        Require(prompt.Contains("用户发送=未记录/未知") && prompt.Contains("角色回复=2026-11-20"), "Old completion timestamps remain useful");
        DateTimeOffset clock = Time("2026-11-21T13:00:00Z");
        var firstModel = new ControlledModel();
        using (var session = new ChatSession(storage, firstModel, delegate { return clock; }))
        {
            Task request = session.SendAsync("今天先聊到这里");
            DateTimeOffset sent = clock; clock = clock.AddSeconds(3);
            firstModel.Calls[0].SetResult("搭档，那下次再聊。 "); await request;
            var saved = storage.LoadHistory().Last();
            Require(Time(saved.UserTimeUtc) == sent && Time(saved.TimeUtc) == clock, "Send and reply times are persisted separately in UTC");
        }
        clock = Time("2026-11-22T13:00:00Z");
        var secondModel = new ControlledModel();
        using (var session = new ChatSession(storage, secondModel, delegate { return clock; }))
        {
            Task request = session.SendAsync("我们继续吧");
            Require(secondModel.Messages[0][0].content.Contains("上一轮回复在昨天") && secondModel.Messages[0].Any(m => m.content == "今天先聊到这里"),
                "Restarted next-day session preserves the conversation and refreshes time");
            secondModel.Calls[0].SetResult("搭档，新的一天，我们继续。 "); await request;
            // A request can cross midnight while the model is generating its reply.
            clock = new DateTimeOffset(2026, 11, 22, 23, 59, 59, TimeSpan.Zero);
            DateTimeOffset sent = clock; request = session.SendAsync("快到午夜了"); clock = clock.AddSeconds(2);
            secondModel.Calls[1].SetResult("已经是新的一天啦。 "); await request;
            var saved = storage.LoadHistory().Last();
            Require(Time(saved.UserTimeUtc) == sent && Time(saved.TimeUtc) == clock, "Midnight response completion does not overwrite the user's send date");
        }
        Require(storage.LoadHistory()[0].User == "旧版记录", "Existing records remain intact after new saves");
        Console.WriteLine("PASS legacy histories, separate send/reply timestamps, midnight completion and next-day restart");
    }
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    sealed class ControlledModel : IChatModelClient
    {
        internal readonly List<TaskCompletionSource<string>> Calls = new List<TaskCompletionSource<string>>();
        internal readonly List<IList<ChatMessage>> Messages = new List<IList<ChatMessage>>();
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        { var pending = new TaskCompletionSource<string>(); Calls.Add(pending); Messages.Add(messages); return pending.Task; }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation) { return Task.FromResult<IList<string>>(new string[0]); }
        public void Dispose() { }
    }
}
