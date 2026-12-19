using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

// An explicit change, as opposed to an inferred contradiction between two statements.
internal sealed class ChatFactRevision
{
    internal ChatPersonalFact Current, Previous;
    internal string Evidence;

    internal static ChatFactRevision Parse(string evidence)
    {
        string text = ChatPersonalFact.Clean(evidence);
        if (!(text.StartsWith("我", StringComparison.Ordinal) || text.StartsWith("以后", StringComparison.Ordinal) ||
            text.StartsWith("请改", StringComparison.Ordinal) || text.StartsWith("请记住", StringComparison.Ordinal) || text.StartsWith("项目代号", StringComparison.Ordinal))) return null;
        if (text.Length == 0 || text.Length > 200 || (evidence ?? "").IndexOfAny(new[] { '?', '？', '“', '”', '「', '」', '"' }) >= 0 ||
            new[] { "如果", "假设", "可能", "也许", "好像", "暂时", "今天", "明天", "今晚", "刚刚", "这次", "开玩笑", "例如", "比如", "密码", "口令", "密钥", "验证码", "身份证", "银行卡", "住址", "手机号", "病史" }.Any(text.Contains)) return null;

        var match = Regex.Match(text, @"^我(?:现在|已经)?不再(喜欢|习惯)([^，,；;]+?)(?:了)?$");
        if (match.Success) return Create("我不" + match.Groups[1].Value + match.Groups[2].Value,
            "我" + match.Groups[1].Value + match.Groups[2].Value, evidence);

        match = Regex.Match(text, @"^我(?:现在|已经)(不?)(喜欢|习惯)([^，,；;]+?)(?:了)?$");
        if (match.Success) return Create("我" + match.Groups[1].Value + match.Groups[2].Value + match.Groups[3].Value,
            "我" + (match.Groups[1].Value == "不" ? "" : "不") + match.Groups[2].Value + match.Groups[3].Value, evidence);

        match = Regex.Match(text, @"^我(?:以前|之前|原来|曾经)(不?)(喜欢|习惯)([^，,；;]+)[，,；;](?:我)?现在(?:已经)?(不?)(喜欢|习惯)([^，,；;]*?)(?:了)?$");
        if (match.Success)
        {
            string previous = match.Groups[3].Value.Trim(); string current = match.Groups[6].Value.Trim();
            if (current.Length == 0) current = previous;
            if (previous == current && match.Groups[2].Value == match.Groups[5].Value && match.Groups[1].Value != match.Groups[4].Value)
                return Create("我" + match.Groups[4].Value + match.Groups[5].Value + current,
                    "我" + match.Groups[1].Value + match.Groups[2].Value + previous, evidence);
        }

        match = Regex.Match(text, @"^我(?:以前|之前|原来)(喜欢|习惯)([^，,；;]+)[，,；;](?:我)?现在(?:已经)?(?:改成|改为|换成)(?:喜欢|习惯)?([^，,；;]+?)(?:了)?$");
        if (match.Success) return Create("我" + match.Groups[1].Value + match.Groups[3].Value,
            "我" + match.Groups[1].Value + match.Groups[2].Value, evidence);

        match = Regex.Match(text, @"^(?:以后改叫我|以后叫我|请改叫我|请改称呼我|我现在希望你叫我|我希望你以后叫我|我希望你改叫我)([^，,；;]+)$");
        if (match.Success) return Create("我希望你叫我" + match.Groups[1].Value, null, evidence);

        match = Regex.Match(text, @"^我(?:现在的|的)(研究方向|长期目标|工作方向|学习阶段|工作状态)(?:从([^，,；;]+?)(?:改成|改为|换成)|(?:现在是|已经改为|改成|改为|换成|已经变成|是))([^，,；;]+?)(?:了)?$");
        if (match.Success && (text.Contains("现在") || text.Contains("改") || text.Contains("换成") || text.Contains("变成")))
            return Create("我的" + match.Groups[1].Value + "是" + match.Groups[3].Value,
                match.Groups[2].Success ? "我的" + match.Groups[1].Value + "是" + match.Groups[2].Value : null, evidence);

        if (Regex.IsMatch(text, @"^我(?:已经)?毕业了$")) return Create("我的学习阶段是已毕业", null, evidence);
        if (Regex.IsMatch(text, @"^我(?:已经)?入职了$")) return Create("我的工作状态是已入职", null, evidence);
        if (Regex.IsMatch(text, @"^我(?:已经)?离职了$")) return Create("我的工作状态是已离职", null, evidence);

        match = Regex.Match(text, @"^(?:请记住[，,：:]?)?(我的项目代号|项目代号)从([^，,；;]+?)(?:改为|改成|换成)([^，,；;]+?)(?:了)?$");
        if (match.Success) return Create("请记住，" + match.Groups[1].Value + "是" + match.Groups[3].Value,
            "请记住，" + match.Groups[1].Value + "是" + match.Groups[2].Value, evidence);
        return null;
    }

    private static ChatFactRevision Create(string current, string previous, string evidence)
    {
        var fact = ChatPersonalFact.Parse(current);
        var old = previous == null ? null : ChatPersonalFact.Parse(previous);
        if (fact == null || (previous != null && (old == null || ChatPersonalFact.Equivalent(fact, old)))) return null;
        return new ChatFactRevision { Current = fact, Previous = old, Evidence = evidence.Trim() };
    }

    internal static IList<ChatFactRevision> FromMessage(string text)
    {
        return ChatPersonalFact.Sentences(text).Select(Parse).Where(item => item != null).ToList();
    }

    internal static ChatFactRevision DirectConflict(string evidence)
    {
        var fact = ChatPersonalFact.Parse(evidence);
        return fact == null ? null : new ChatFactRevision { Current = fact, Evidence = evidence };
    }

    internal static IList<ChatFactRevision> StatedFacts(string text)
    {
        return ChatPersonalFact.Sentences(text).Select(sentence => Parse(sentence) ?? DirectConflict(sentence)).Where(item => item != null).ToList();
    }

    internal bool Replaces(ChatPersonalFact other)
    {
        return other != null && !ChatPersonalFact.Equivalent(Current, other) &&
            (ChatPersonalFact.Conflicts(Current, other) || ChatPersonalFact.Equivalent(Previous, other));
    }

    internal static string Observed(ChatTurn turn)
    {
        return string.IsNullOrWhiteSpace(turn.UserTimeUtc) ? turn.TimeUtc : turn.UserTimeUtc;
    }

    internal static string DisplayTime(string observed)
    {
        DateTimeOffset time;
        return DateTimeOffset.TryParse(observed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time)
            ? time.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "未记录时间";
    }

    internal static Dictionary<string, int> HistoryOrder(IEnumerable<ChatTurn> turns)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        int i = 0;
        foreach (var turn in turns) { if (turn != null && !string.IsNullOrEmpty(turn.Id) && !order.ContainsKey(turn.Id)) order.Add(turn.Id, i); i++; }
        return order;
    }

    internal static bool Newer(string currentTime, string oldTime, bool live, string currentId, string oldId, bool sameScope, IDictionary<string, int> order)
    {
        DateTimeOffset current, old;
        bool hasCurrent = DateTimeOffset.TryParse(currentTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out current);
        bool hasOld = DateTimeOffset.TryParse(oldTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out old);
        if (hasCurrent && hasOld && current != old) return current > old;
        int currentIndex, oldIndex;
        if (sameScope && currentId != null && oldId != null && order != null && order.TryGetValue(currentId, out currentIndex) && order.TryGetValue(oldId, out oldIndex))
            return currentIndex > oldIndex;
        return live && (!hasOld || hasCurrent && current >= old) && (currentId == null || currentId != oldId);
    }
}

internal sealed class ChatRevisionTarget
{
    public string Id { get; set; }
    public string Text { get; set; }
    public string ObservedUtc { get; set; }

    internal bool Matches(string id, string text, string observed) { return Id == id && Text == text && ObservedUtc == observed; }
}
