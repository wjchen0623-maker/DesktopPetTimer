using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class ChatTopic
{
    internal const string CustomId = "custom";
    internal const int CustomLimit = 120;
    internal static readonly IList<ChatTopic> All = Array.AsReadOnly(new[]
    {
        new ChatTopic("study", "知识、技能与科研", "邀请用户分享最近在学的技能或研究里的一个具体问题。"),
        new ChatTopic("life", "生活与工作", "从日常近况开场，给用户分享或吐槽的空间。"),
        new ChatTopic("interests", "兴趣与娱乐", "邀请用户分享最近喜欢的作品、活动或其他兴趣。"),
        new ChatTopic("ideas", "文学、哲学与心理", "提出一个容易回答的开放式问题，邀请用户聊聊自己的看法。"),
        new ChatTopic("gossip", "八卦（生活话题）", "只邀请用户分享最近听到的趣事，不要编造新闻、传闻或第三方的私事。"),
        new ChatTopic(CustomId, "自定义话题", "围绕用户填写的主题自然开场。")
    });

    internal readonly string Id, Label, Guide;
    public string DisplayName { get { return Label; } }
    private ChatTopic(string id, string label, string guide) { Id = id; Label = label; Guide = guide; }

    internal static ChatTopic Next(ChatProactiveSettings settings, string previous)
    {
        var selected = All.Where(topic => settings.Includes(topic.Id)).ToList();
        if (selected.Count == 0) return null;
        return selected[(selected.FindIndex(topic => topic.Id == previous) + 1) % selected.Count];
    }

    internal static bool IsOpeningRequest(string text)
    {
        text = text.TrimEnd('。', '！', '？', '!', '?', '.', ' ');
        return text == "开个话题" || text == "开个话题吧" || text == "换个话题" ||
            text == "按我的偏好开个话题" || text == "按我的偏好开个话题吧";
    }
}

internal sealed class ChatProactiveSettings
{
    public bool Enabled { get; set; }
    public int IntervalMinutes { get; set; }
    public int DailyLimit { get; set; }
    public int QuietStartHour { get; set; }
    public int QuietEndHour { get; set; }
    public string[] Topics { get; set; }
    public string CustomTopic { get; set; }

    public ChatProactiveSettings()
    {
        IntervalMinutes = 45;
        DailyLimit = 2;
        QuietStartHour = 22;
        QuietEndHour = 8;
        Topics = new[] { "life", "interests" };
        CustomTopic = "";
    }

    internal ChatProactiveSettings Snapshot()
    {
        var copy = (ChatProactiveSettings)MemberwiseClone();
        copy.Topics = Topics == null ? new string[0] : (string[])Topics.Clone();
        return copy;
    }

    internal bool Includes(string id)
    {
        return Topics != null && Topics.Contains(id) && (id != ChatTopic.CustomId || !string.IsNullOrWhiteSpace(CustomTopic));
    }

    internal bool IsQuiet(int hour)
    {
        if (QuietStartHour == QuietEndHour) return false;
        return QuietStartHour < QuietEndHour ? hour >= QuietStartHour && hour < QuietEndHour :
            hour >= QuietStartHour || hour < QuietEndHour;
    }

    internal void Validate(bool hasReminderTopic = false)
    {
        if (IntervalMinutes < 5 || IntervalMinutes > 720) throw new ChatException("主动搭话间隔应为 5–720 分钟。");
        if (DailyLimit < 1 || DailyLimit > 12) throw new ChatException("每天主动搭话请求上限应为 1–12 次。");
        if (QuietStartHour < 0 || QuietStartHour > 23 || QuietEndHour < 0 || QuietEndHour > 23)
            throw new ChatException("免打扰的开始和结束小时应为 0–23。");
        if ((CustomTopic ?? "").Length > ChatTopic.CustomLimit) throw new ChatException("自定义话题最多 120 字。");
        if (Enabled && Topics != null && Topics.Contains(ChatTopic.CustomId) && string.IsNullOrWhiteSpace(CustomTopic))
            throw new ChatException("请填写自定义话题，或取消勾选该话题。");
        if (Enabled && !hasReminderTopic && !ChatTopic.All.Any(topic => Includes(topic.Id))) throw new ChatException("请至少选择一个主动搭话话题或日程邀请。");
    }
}

internal sealed class ChatProactiveUsage
{
    public string LocalDay { get; set; }
    public int Attempts { get; set; }
    public long LastAttemptUtcTicks { get; set; }
}
