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

    internal static ChatTopic Personalized(ChatProactiveSettings settings, string previous, string interests, IDictionary<string, int> feedback)
    {
        var selected = All.Where(topic => settings.Includes(topic.Id)).ToList();
        if (selected.Count < 2) return selected.FirstOrDefault();
        var next = Next(settings, previous);
        return selected.Where(topic => topic.Id != previous).OrderByDescending(topic =>
        {
            int accepted;
            feedback.TryGetValue(topic.Id, out accepted);
            return KeywordScore(topic.Id, interests) * 3 + Math.Min(5, Math.Max(-5, accepted)) * 2;
        }).ThenByDescending(topic => topic == next).FirstOrDefault() ?? next;
    }

    private static int KeywordScore(string id, string interests)
    {
        var keywords = new Dictionary<string, string[]>
        {
            { "study", new[] { "科研", "学习", "技术", "科技", "编程", "科学", "实验" } },
            { "life", new[] { "学习生活", "工作", "生活", "日常", "美食", "运动" } },
            { "interests", new[] { "游戏", "电影", "音乐", "旅行", "娱乐", "动漫" } },
            { "ideas", new[] { "文学", "哲学", "心理", "读书", "思考" } },
            { "gossip", new[] { "八卦", "趣事", "见闻" } }
        };
        string[] words;
        return keywords.TryGetValue(id, out words) ? words.Count(word => (interests ?? "").Contains(word)) : 0;
    }

    internal static ChatTopic RequestedTopic(string text)
    {
        text = text.TrimEnd('。', '！', '？', '!', '?', '.', ' ');
        string id;
        switch (text)
        {
            case "聊科技": case "聊聊科技": case "开个科技话题": id = "study"; break;
            case "聊八卦": case "聊聊八卦": id = "gossip"; break;
            case "聊生活": case "聊聊生活": id = "life"; break;
            case "聊兴趣": case "聊聊娱乐": id = "interests"; break;
            case "聊哲学": case "聊聊文学": id = "ideas"; break;
            default: return null;
        }
        return All.Single(topic => topic.Id == id);
    }

    internal static bool IsOpeningRequest(string text)
    {
        text = text.TrimEnd('。', '！', '？', '!', '?', '.', ' ');
        return text == "开个话题" || text == "开个话题吧" || text == "换个话题" || text == "换个话题吧" ||
            text == "找个话题" || text == "聊点什么" || text == "给我开个话题" || RequestedTopic(text) != null ||
            text == "按我的偏好开个话题" || text == "按我的偏好开个话题吧";
    }
}

internal sealed class ChatProactiveSettings
{
    public bool Enabled { get; set; }
    public bool PersonalizedOpenings { get; set; }
    public bool AdaptiveTiming { get; set; }
    public bool GentlePacing { get; set; }
    public int OpeningDepth { get; set; }
    public bool UseRecentConversationForOpenings { get; set; }
    public int IntervalMinutes { get; set; }
    public int DailyLimit { get; set; }
    public int QuietStartHour { get; set; }
    public int QuietEndHour { get; set; }
    public string[] Topics { get; set; }
    public string CustomTopic { get; set; }

    public ChatProactiveSettings()
    {
        IntervalMinutes = 45;
        GentlePacing = true;
        OpeningDepth = ChatOpeningContent.Balanced;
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
        if (OpeningDepth < ChatOpeningContent.Light || OpeningDepth > ChatOpeningContent.Deep) throw new ChatException("请选择主动搭话的内容深度。");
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
