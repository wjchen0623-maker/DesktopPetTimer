using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

internal sealed class ChatMemoryAssessment
{
    internal string Category, Reason;
    internal int Importance;
    internal bool ShortLived;
}

internal sealed class ChatMemoryArchive
{
    public string ArchivedUtc { get; set; }
    public string Reason { get; set; }
    public string DuplicateOf { get; set; }
}

internal sealed class ChatMemoryOrganizationItem
{
    internal ChatMemoryNote Note;
    internal string Reason, DuplicateOf;
}

internal sealed class ChatMemoryOrganization
{
    internal int ActiveCount, ArchivedCount, HistoricalCount, ImportantCount, NormalCount, LowCount;
    internal Dictionary<string, int> Categories = new Dictionary<string, int>();
    internal List<ChatMemoryOrganizationItem> Items = new List<ChatMemoryOrganizationItem>();
}

internal static class ChatMemoryQuality
{
    internal const int Low = 1, Normal = 2, Important = 3;
    internal static readonly TimeSpan OrganizationInterval = TimeSpan.FromDays(7);
    private static readonly TimeSpan ShortLivedAge = TimeSpan.FromDays(30);

    internal static ChatMemoryAssessment Assess(ChatMemoryNote note)
    {
        var result = Assess(note.Text, note.SourceEvidence);
        if (!note.Automatic || !note.RetrieveWhenRelevant)
        {
            result.Importance = Important;
            result.Reason = "手填、已确认或固定资料";
        }
        if (note.ImportanceOverride >= Low && note.ImportanceOverride <= Important)
        {
            result.Importance = note.ImportanceOverride.Value;
            result.Reason = "用户指定重要程度";
        }
        return result;
    }

    internal static ChatMemoryAssessment Assess(string text, string evidence = null)
    {
        string clean = ChatPersonalFact.Clean(text);
        var fact = ChatPersonalFact.ParseStored(clean) ?? ChatPersonalFact.Parse(evidence);
        var source = ChatPersonalFact.Clean(evidence ?? text);
        bool explicitMemory = new[] { "请记住", "记住" }.Any(source.StartsWith);
        string content = clean;
        foreach (string prefix in new[] { "请记住", "记住", "用户说", "用户表示", "用户" })
            if (content.StartsWith(prefix, StringComparison.Ordinal)) { content = content.Substring(prefix.Length).TrimStart('，', ',', '：', ':', ' '); break; }
        bool routine = new[] { "嗯", "嗯嗯", "好的", "好", "收到", "谢谢", "哈哈", "哈哈哈", "你好", "早上好", "晚安", "再见", "没事", "可以", "行", "知道了", "我喜欢这个", "我喜欢那个", "我不喜欢这个" }.Contains(content);
        // Explicit short-term expressions are conservatively distinguished from recurring routines.
        bool transient = new[] { "今天", "明天", "昨天", "今晚", "昨晚", "今早", "刚刚", "刚才", "这周", "下周", "本周", "临时", "暂时", "这次" }.Any(content.Contains) &&
            !new[] { "每天", "每周", "长期", "一直", "通常", "平时", "习惯", "每次", "以后" }.Any(content.Contains);
        if (routine || transient) return new ChatMemoryAssessment { Category = routine ? "Routine" : "Temporary", Importance = Low,
            Reason = routine ? "一般寒暄或缺少具体内容" : "明确的短期状态或安排", ShortLived = true };
        string category = fact == null ? InferCategory(clean) : fact.Field;
        bool important = explicitMemory || category == "PreferredName" || category == "Background" || category == "Communication";
        return new ChatMemoryAssessment { Category = category, Importance = important ? Important : Normal,
            Reason = explicitMemory ? "用户明确要求记住" : important ? "稳定身份、目标或交流需求" : fact != null ? "明确的长期自述" : "尚需结合来源核实" };
    }

    internal static bool WorthAutomaticSave(string text, string evidence)
    {
        return Assess(text, evidence).Importance >= Normal;
    }

    internal static bool ShouldSuggestSemantic(string text, string evidence)
    {
        if (Assess(text, evidence).Category == "Routine") return false;
        if (string.IsNullOrWhiteSpace(evidence)) return !Assess(text).ShortLived;
        string source = ChatPersonalFact.Clean(evidence);
        // An explicit request for a temporary fact remains available for manual review.
        return new[] { "请记住", "记住" }.Any(source.StartsWith) || !Assess(text).ShortLived && !Assess(source).ShortLived;
    }

    internal static string CategoryLabel(string category)
    {
        switch (category)
        {
            case "PreferredName": return "称呼";
            case "Interests": return "兴趣喜好";
            case "Communication": return "交流偏好";
            case "Habits": return "生活习惯";
            case "Background": return "背景与目标";
            case "MemoryOnly": return "专项事实";
            case "Temporary": return "短期信息";
            case "Routine": return "日常寒暄";
            default: return "其他资料";
        }
    }

    internal static string ImportanceLabel(int value) { return value == Important ? "重要" : value == Low ? "低价值" : "普通"; }

    private static string InferCategory(string text)
    {
        if (new[] { "称呼", "昵称", "名字" }.Any(text.Contains)) return "PreferredName";
        if (new[] { "喜欢", "喜好", "爱好", "兴趣", "收藏", "偏好" }.Any(text.Contains)) return "Interests";
        if (new[] { "交流", "回答", "回复", "表达方式", "推导" }.Any(text.Contains)) return "Communication";
        if (new[] { "习惯", "作息", "睡眠", "生活规律", "每周", "每到周末", "每月", "每天", "定期", "经常" }.Any(text.Contains)) return "Habits";
        if (new[] { "研究方向", "长期目标", "工作背景", "学习阶段", "工作状态" }.Any(text.Contains)) return "Background";
        if (new[] { "代号", "编号", "项目", "实验", "标定", "设备" }.Any(text.Contains)) return "MemoryOnly";
        return "General";
    }

    internal static ChatMemoryOrganization Plan(IList<ChatMemoryNote> notes, string conversation, DateTimeOffset now, Func<ChatMemoryNote, bool> suspended)
    {
        var result = new ChatMemoryOrganization();
        var active = notes.Where(note => note.IsEnabled(conversation)).ToList();
        result.ActiveCount = active.Count;
        result.ArchivedCount = notes.Count(note => note.ArchiveIn(conversation) != null);
        result.HistoricalCount = notes.Count(note => note.ReplacedBy != null && note.ReplacedBy.ContainsKey(conversation));
        var assessments = active.ToDictionary(note => note, Assess);
        foreach (var assessment in assessments.Values)
        {
            int count; result.Categories.TryGetValue(assessment.Category, out count); result.Categories[assessment.Category] = count + 1;
            if (assessment.Importance == Important) result.ImportantCount++;
            else if (assessment.Importance == Low) result.LowCount++;
            else result.NormalCount++;
        }
        var available = active.Where(note => !suspended(note)).ToList();
        var duplicates = new HashSet<ChatMemoryNote>();
        foreach (var group in available.GroupBy(DuplicateKey))
        {
            var keeper = group.OrderBy(note => CanOrganize(note, conversation, assessments[note]) ? 1 : 0)
                .ThenByDescending(note => assessments[note].Importance).ThenByDescending(note => Observed(note, conversation)).First();
            foreach (var note in group.Where(note => note != keeper && CanOrganize(note, conversation, assessments[note])))
            {
                duplicates.Add(note);
                result.Items.Add(new ChatMemoryOrganizationItem { Note = note, Reason = "同会话已有等义记忆", DuplicateOf = keeper.Id });
            }
        }
        foreach (var note in available.Where(note => !duplicates.Contains(note) && CanOrganize(note, conversation, assessments[note]) &&
            assessments[note].Importance == Low && assessments[note].ShortLived))
        {
            var observed = Observed(note, conversation);
            if (observed.HasValue && now - observed.Value >= ShortLivedAge)
                result.Items.Add(new ChatMemoryOrganizationItem { Note = note, Reason = "低价值短期内容已超过30天" });
        }
        return result;
    }

    private static bool CanOrganize(ChatMemoryNote note, string conversation, ChatMemoryAssessment assessment)
    {
        return note.Automatic && note.RetrieveWhenRelevant && assessment.Importance < Important &&
            (note.OrganizationProtectedScopes == null || !note.OrganizationProtectedScopes.Contains(conversation, StringComparer.OrdinalIgnoreCase));
    }

    private static string DuplicateKey(ChatMemoryNote note)
    {
        var fact = ChatPersonalFact.ParseStored(note.Text);
        if (fact != null)
            return ChatStorage.Json().Serialize(new[] { fact.Field, fact.Subject, fact.Negative.ToString(),
                fact.Field == "PreferredName" || fact.Field == "Background" || fact.Field == "MemoryOnly" ? fact.Value : "" });
        string text = ChatPersonalFact.Clean(note.Text);
        try { text = text.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { }
        return "text:" + text.ToLowerInvariant();
    }

    internal static DateTimeOffset? Observed(ChatMemoryNote note, string conversation)
    {
        DateTimeOffset value;
        return DateTimeOffset.TryParse(note.ObservedIn(conversation), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out value) ? (DateTimeOffset?)value : null;
    }
}
