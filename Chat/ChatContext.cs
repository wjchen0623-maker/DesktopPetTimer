using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// Build request-only metadata; keep saved/displayed message text unchanged.
internal static class ChatContext
{
    internal const int CharacterBudget = 16000;
    private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

    internal static IList<ChatMessage> Build(ChatSettings settings, IList<ChatTurn> history, string input,
        DateTimeOffset sentAt, TimeZoneInfo zone)
    {
        string prompt = settings.Persona + "\n你正在桌面宠物中与用户聊天。请直接输出回复正文，不要附加内部分析或动作标记。" +
            "\n【客户端时间信息】\n本次用户消息发送时的电脑时间：" + LocalTime(sentAt, zone) +
            "；时区：" + zone.Id + "。" +
            "\n以本次电脑时间判断现在；历史消息中的‘今天、明天、今晚’应相对于那条消息的日期理解。" +
            "跨天后不要把旧话题里的当天安排或状态当成今天仍在发生。时间不同不代表话题必须中断。" +
            "不要因用户隔了一段时间才回复，就猜测其睡眠、活动或一直在等待。" +
            "仅在相关时自然提起时间，不要每次机械报时，也不要输出这些时间标记。";
        string previous = settings.HistoryRounds > 0 && history.Count > 0 ?
            PreviousTime(history[history.Count - 1], sentAt, zone) : "";
        int available = CharacterBudget - prompt.Length - input.Length - previous.Length - 1;
        var selected = new List<ChatTurn>();
        for (int index = history.Count - 1; index >= 0 && selected.Count < settings.HistoryRounds; index--)
        {
            ChatTurn turn = history[index];
            int length = turn.User.Length + turn.Assistant.Length + TurnTime(1, turn, zone).Length + 1;
            if (length > available) break;
            selected.Insert(0, turn);
            available -= length;
        }
        var system = new StringBuilder(prompt);
        if (selected.Count > 0) system.Append('\n').Append(previous);
        for (int index = 0; index < selected.Count; index++)
            system.Append('\n').Append(TurnTime(index + 1, selected[index], zone));
        var messages = new List<ChatMessage> { new ChatMessage("system", system.ToString()) };
        foreach (ChatTurn turn in selected)
        {
            messages.Add(new ChatMessage("user", turn.User));
            messages.Add(new ChatMessage("assistant", turn.Assistant));
        }
        messages.Add(new ChatMessage("user", input));
        return messages;
    }

    private static string TurnTime(int index, ChatTurn turn, TimeZoneInfo zone)
    {
        return "后续历史第" + index.ToString("D2", CultureInfo.InvariantCulture) + "轮：用户发送=" +
            StoredTime(turn.UserTimeUtc, zone) + "；角色回复=" + StoredTime(turn.TimeUtc, zone) + "。";
    }

    private static string PreviousTime(ChatTurn turn, DateTimeOffset now, TimeZoneInfo zone)
    {
        DateTimeOffset last;
        if (!TryTime(turn.TimeUtc, out last))
            return "上一轮回复时间未知，不能确定距上次对话多久或是否跨天；不要猜测。";
        TimeSpan elapsed = now - last;
        if (elapsed < TimeSpan.Zero)
            return "上一轮回复记录晚于电脑当前时间，可能发生过时钟调整；不要据此猜测对话间隔。";
        int days = (TimeZoneInfo.ConvertTime(now, zone).Date - TimeZoneInfo.ConvertTime(last, zone).Date).Days;
        string gap = elapsed.TotalMinutes < 1 ? "不足1分钟" : string.Format(CultureInfo.InvariantCulture,
            "约{0}天{1}小时{2}分钟", elapsed.Days, elapsed.Hours, elapsed.Minutes);
        string dateChange = days == 0 ? "仍是同一自然日" : days == 1 ? "已是下一天，上一轮回复在昨天" :
            "已跨" + days.ToString(CultureInfo.InvariantCulture) + "个自然日";
        return "距上一轮回复" + gap + "；按当前时区，" + dateChange + "（跨自然日不等于已过24小时）。";
    }

    private static string StoredTime(string value, TimeZoneInfo zone)
    {
        DateTimeOffset time;
        return TryTime(value, out time) ? LocalTime(time, zone) : "未记录/未知";
    }

    private static bool TryTime(string value, out DateTimeOffset time)
    {
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);
    }

    private static string LocalTime(DateTimeOffset time, TimeZoneInfo zone)
    {
        return TimeZoneInfo.ConvertTime(time, zone).ToString("yyyy-MM-dd dddd HH:mm:ss 'UTC'zzz", Chinese);
    }
}
