using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// Only direct, durable first-person statements qualify for unattended saving.
internal sealed class ChatPersonalFact
{
    internal string Field, Value, Subject, Evidence;
    internal bool Negative;

    internal static IEnumerable<string> Sentences(string text)
    {
        return Regex.Matches(text ?? "", @"[^。！？\r\n!?]+[。！？!?]?").Cast<Match>()
            .Select(match => match.Value.Trim()).Where(sentence => sentence.Length > 0);
    }

    internal static string Clean(string text) { return (text ?? "").Trim().TrimEnd('。', '！', '？', '!', '?', '；', ';').Trim(); }

    internal static bool PotentialMemory(string text)
    {
        string clean = Clean(text);
        return new[] { "记住", "请记住", "我喜欢", "我不喜欢", "我一直喜欢", "我一直不喜欢", "我平时喜欢", "我长期喜欢", "我长期从事", "我习惯", "我不习惯", "我的偏好是", "我希望你以后", "我希望你每次", "我希望你回答时", "我希望你叫我", "以后叫我", "请称呼我", "我的研究方向是", "我的长期目标是", "我的工作方向是", "我的学习阶段是", "我的工作状态是", "我不再喜欢", "我不再习惯", "我以前喜欢", "我以前习惯", "我更喜欢" }.Any(clean.StartsWith) || ChatFactRevision.Parse(text) != null;
    }

    internal static ChatPersonalFact Parse(string evidence)
    {
        string text = Clean(evidence);
        if (text.Length == 0 || text.Length > 160 || (evidence ?? "").IndexOfAny(new[] { '?', '？', '“', '”', '「', '」', '"' }) >= 0 ||
            new[] { "如果", "假设", "可能", "也许", "好像", "暂时", "今天", "明天", "今晚", "这周", "下周", "刚才", "刚刚", "这次", "目前", "现在", "以前", "曾经", "不再", "改成", "改为", "开玩笑", "举例", "比如", "你猜", "密码", "口令", "密钥", "验证码", "身份证", "银行卡", "住址", "手机号", "病史", "诊断", "收入" }.Any(text.Contains)) return null;
        string original = text;
        bool explicitMemory = text.StartsWith("请记住", StringComparison.Ordinal) || text.StartsWith("记住", StringComparison.Ordinal);
        if (text.StartsWith("请记住", StringComparison.Ordinal)) text = text.Substring(3).TrimStart('，', ',', '：', ':', ' ');
        else if (text.StartsWith("记住", StringComparison.Ordinal)) text = text.Substring(2).TrimStart('，', ',', '：', ':', ' ');
        foreach (string prefix in new[] { "我希望你以后叫我", "我希望你叫我", "以后叫我", "请称呼我" })
            if (text.StartsWith(prefix, StringComparison.Ordinal)) return Create("PreferredName", text.Substring(prefix.Length), "name", original, false, true);
        foreach (string prefix in new[] { "我一直不喜欢", "我不喜欢", "我一直喜欢", "我平时喜欢", "我长期喜欢", "我更喜欢", "我的偏好是", "我喜欢" })
            if (text.StartsWith(prefix, StringComparison.Ordinal)) return Create("Interests", text.Substring(prefix.Length), null, original, prefix.Contains("不喜欢"));
        foreach (string prefix in new[] { "我的研究方向是", "我的长期目标是", "我的工作方向是", "我的学习阶段是", "我的工作状态是", "我长期从事" })
            if (text.StartsWith(prefix, StringComparison.Ordinal)) return Create("Background", text.Substring(prefix.Length), (prefix == "我长期从事" ? "我的工作方向是" : prefix), original, false);
        foreach (string prefix in new[] { "我希望你以后", "我希望你每次", "我希望你回答时", "我不习惯", "我习惯" })
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                string value = text.Substring(prefix.Length);
                if (prefix == "我希望你回答时" || new[] { "回答", "回复", "解释", "交流", "说话", "详细", "简短", "结论", "例子", "推导", "语气", "提问", "思考", "学习", "阅读", "先看", "先听" }.Any(value.Contains))
                    return Create("Communication", value, null, original, prefix == "我不习惯");
                return prefix == "我习惯" || prefix == "我不习惯" ? Create("Habits", value, null, original, prefix == "我不习惯") : null;
            }
        int identifier = text.IndexOf("代号是", StringComparison.Ordinal);
        if (identifier < 0) identifier = text.IndexOf("编号是", StringComparison.Ordinal);
        return explicitMemory ? Create("MemoryOnly", text, identifier >= 0 ? text.Substring(0, identifier + 3) : null, original, false) : null;
    }

    private static ChatPersonalFact Create(string field, string value, string subject, string evidence, bool negative, bool name = false)
    {
        value = value.Trim(' ', '，', ',', '：', ':');
        if (value.Length == 0 || value.Length > (name ? 30 : 120) || value.IndexOfAny(new[] { '；', ';', '，', ',' }) >= 0 ||
            new[] { "这样", "这个", "那个", "这里", "这件", "那件" }.Any(value.StartsWith)) return null;
        if (name && value.IndexOfAny(new[] { '，', ',', '、', '。' }) >= 0) return null;
        return new ChatPersonalFact { Field = field, Value = name ? value : evidence, Subject = subject ?? value.TrimEnd('。'), Evidence = evidence, Negative = negative };
    }

    internal static bool Conflicts(ChatPersonalFact first, ChatPersonalFact second)
    {
        return first != null && second != null && first.Field == second.Field && first.Subject == second.Subject &&
            (first.Negative != second.Negative || (first.Field == "PreferredName" || first.Field == "Background" || first.Field == "MemoryOnly") && first.Value != second.Value);
    }

    internal static bool Equivalent(ChatPersonalFact first, ChatPersonalFact second)
    {
        return first != null && second != null && first.Field == second.Field && first.Subject == second.Subject &&
            first.Negative == second.Negative && !Conflicts(first, second);
    }

    internal static bool SameEvidence(string first, string second)
    {
        first = Clean(first); second = Clean(second);
        return first.Length > 0 && second.Length > 0 && (first == second || Math.Min(first.Length, second.Length) >= 4 &&
            (first.Contains(second) || second.Contains(first)));
    }

    internal static ChatPersonalFact ParseStored(string text)
    {
        text = (text ?? "").Trim();
        if (text.StartsWith("用户", StringComparison.Ordinal)) text = "我" + text.Substring(2);
        else if (text.StartsWith("喜欢", StringComparison.Ordinal) || text.StartsWith("不喜欢", StringComparison.Ordinal)) text = "我" + text;
        return Parse(text);
    }
}
