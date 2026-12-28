using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed class ChatOpeningPlan
{
    internal ChatTopic Topic;
    internal string Subject, SubjectKey, Source, Query;
    internal int Angle, Score;
    internal ChatOpeningDirection Direction;
    internal string AngleGuide { get { return Direction == null ? ChatOpeningPlanner.Angles[Angle] : Direction.Label + "。 " + Direction.Guide + " " + ChatOpeningContent.DomainFocus(this); } }
}

internal static class ChatOpeningPlanner
{
    internal static readonly string[] Angles = {
        "请邀请用户分享一个具体的新发现或体验。",
        "请提出一个轻松、开放的看法问题。",
        "请邀请用户分享一个经验、推荐或小技巧。",
        "请从一个与以往不同的小问题切入，给用户自由选择是否继续。"
    };

    private static readonly Dictionary<string, string[]> Keywords = new Dictionary<string, string[]>
    {
        { "study", new[] { "科研", "科学", "科技", "研究", "实验", "论文", "课题", "学习", "技能", "编程", "算法", "技术", "流体力学", "多相流", "流体", "cfd", "piv", "数学", "物理", "工程" } },
        { "life", new[] { "生活", "工作", "作息", "习惯", "早起", "晚睡", "运动", "跑步", "饮食", "美食", "咖啡", "红茶", "散步", "做饭", "日常" } },
        { "interests", new[] { "兴趣", "爱好", "游戏", "电影", "影片", "音乐", "古典乐", "旅行", "动漫", "娱乐", "收藏", "摄影", "绘画", "天文", "星空", "观星", "博物馆", "矿物", "标本", "木工" } },
        { "ideas", new[] { "文学", "哲学", "心理", "读书", "阅读", "小说", "诗歌", "思考", "观点", "表达" } },
        { "gossip", new[] { "八卦", "趣事", "见闻", "有趣", "奇闻", "分享" } }
    };

    internal static string SearchQuery(ChatTopic topic, ChatProactiveSettings settings, string subject = null)
    {
        string[] words;
        return topic.Label + " " + topic.Guide + " " + (Keywords.TryGetValue(topic.Id, out words) ? string.Join(" ", words) : settings.CustomTopic) +
            (string.IsNullOrWhiteSpace(subject) ? "" : " " + subject);
    }

    private static int Affinity(ChatTopic topic, string text, string field)
    {
        string[] words;
        int hits = Keywords.TryGetValue(topic.Id, out words) ? words.Count(word => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) : 0;
        if (hits > 0) return Math.Min(3, hits);
        return (topic.Id == "interests" && field == "Interests") || (topic.Id == "study" && field == "Background") ||
            (topic.Id == "life" && field == "Habits") ? 1 : 0;
    }

    private static string ConcreteSubject(ChatTopic topic, string text, string field)
    {
        if (string.IsNullOrWhiteSpace(text) || Sensitive(text))
            return null;
        var fact = ChatProfileMemoryFact.Parse(text, field);
        if (fact.Negative) return null;
        string subject = fact.Field == "Interests" || fact.Field == "Habits" ? fact.Subject :
            fact.Field == "Background" ? fact.Value : null;
        if (!string.IsNullOrWhiteSpace(subject) && subject.Length <= 48 && Affinity(topic, text, fact.Field) > 0) return subject;
        string[] words;
        return Keywords.TryGetValue(topic.Id, out words) ?
            words.Where(word => word.Length > 1 && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderByDescending(word => word.Length).FirstOrDefault() : null;
    }

    private static bool Sensitive(string text)
    {
        return new[] { "密码", "密钥", "口令", "住址", "身份证", "银行卡", "手机号", "病史", "诊断", "收入", "隐私", "代号", "编号" }.Any(text.Contains);
    }

    private static void AddSignals(List<ChatOpeningPlan> candidates, ChatTopic topic, ChatProactiveSettings settings,
        IEnumerable<string> texts, string field, string source, int weight, ChatOpeningEngagement engagement, DateTimeOffset now)
    {
        foreach (string raw in texts)
        {
            foreach (string text in Regex.Split(raw ?? "", @"[\r\n。！？；;]+").Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                var assessment = ChatMemoryQuality.Assess(text);
                if (assessment.ShortLived && source != "近期聊天") continue;
                string subject = ConcreteSubject(topic, text, field);
                if (subject == null) continue;
                string key = ChatBackupArchive.DerivedId("opening-subject\n" + subject.Trim().ToLowerInvariant());
                if (engagement.SubjectRecent(key, now)) continue;
                var fact = ChatProfileMemoryFact.Parse(text, field);
                bool personal = fact.Field == "Interests" || fact.Field == "Habits" || fact.Field == "Background";
                int score = weight + Affinity(topic, text, field) + (personal ? 2 : -2);
                if (source == "近期聊天" && new[] { "下次聊", "改天聊", "下次讨论", "以后聊" }.Any(text.Contains)) score += 8;
                var existing = candidates.FirstOrDefault(item => item.SubjectKey == key);
                if (existing != null)
                {
                    existing.Score = Math.Max(existing.Score, score);
                    if (!existing.Source.Contains(source)) { existing.Source += "、" + source; existing.Score++; }
                    continue;
                }
                candidates.Add(new ChatOpeningPlan { Topic = topic, Subject = subject, SubjectKey = key, Source = source,
                    Query = topic.Label + " " + subject, Score = score });
            }
        }
    }

    internal static ChatOpeningPlan Choose(ChatProactiveSettings settings, string previous, ChatOpeningEngagement engagement,
        DateTimeOffset now, IDictionary<string, int> feedback, Func<ChatTopic, ChatKnowledgeSelection> knowledge,
        IList<string> recentUsers, bool automatic, string role = null, string conversation = null)
    {
        var selected = ChatTopic.All.Where(topic => settings.Includes(topic.Id) &&
            (!automatic || !engagement.RejectedRecently(topic.Id, now))).ToList();
        if (selected.Count == 0) return null;
        var latest = engagement.Recent(now).FirstOrDefault();
        string last = previous ?? (latest == null ? null : latest.TopicId);
        var next = ChatTopic.Next(settings, last);
        var eligible = selected.Count > 1 ? selected.Where(topic => topic.Id != last).ToList() : selected;
        var plans = new List<ChatOpeningPlan>();
        foreach (var topic in eligible)
        {
            var candidates = new List<ChatOpeningPlan>();
            if (settings.PersonalizedOpenings && knowledge != null)
            {
                var context = knowledge(topic);
                foreach (var line in context.SelectedProfile.Where(line => line.Field == "Interests" || line.Field == "Background" || line.Field == "Habits"))
                    AddSignals(candidates, topic, settings, new[] { line.Text }, line.Field, "用户画像", 6, engagement, now);
                AddSignals(candidates, topic, settings, context.Memory.SelectedNotes.Where(note => note.PublicMemoryKey == null).Select(note => note.Text),
                    null, "角色记忆", 5, engagement, now);
                AddSignals(candidates, topic, settings, context.Memory.SelectedNotes.Where(note => note.PublicMemoryKey != null).Select(note => note.Text),
                    null, "公共记忆", 4, engagement, now);
            }
            if (settings.UseRecentConversationForOpenings && recentUsers != null)
                AddSignals(candidates, topic, settings, recentUsers, null, "近期聊天", 3, engagement, now);
            if (settings.PersonalizedOpenings)
                foreach (var candidate in candidates)
                    candidate.Score += engagement.PreferenceScore("subject", candidate.SubjectKey, topic.Id, role, conversation, now) * 2;
            var plan = candidates.OrderByDescending(item => item.Score).ThenBy(item => item.Subject, StringComparer.Ordinal).FirstOrDefault() ??
                new ChatOpeningPlan { Topic = topic, Source = "已选话题", Query = SearchQuery(topic, settings), Score = 0 };
            int score;
            if (settings.PersonalizedOpenings && feedback.TryGetValue(topic.Id, out score)) plan.Score += Math.Max(-5, Math.Min(5, score)) * 2;
            var recent = engagement.Recent(now).Where(item => item.TopicId == topic.Id).Take(4).ToList();
            if (recent.Count > 0)
            {
                plan.Angle = (recent[0].Angle + 1) % Angles.Length;
                plan.Score -= Math.Min(3, recent.Count);
            }
            plan.Direction = ChatOpeningContent.Pick(plan, settings, engagement, now, role, conversation, automatic);
            if (plan.Direction != null) plans.Add(plan);
        }
        return plans.OrderByDescending(plan => plan.Score).ThenByDescending(plan => plan.Topic == next)
            .ThenBy(plan => Array.IndexOf(ChatTopic.All.ToArray(), plan.Topic)).FirstOrDefault();
    }

    internal static bool Relevant(ChatOpeningPlan plan, string text, string field = null, bool focused = false)
    {
        if (string.IsNullOrWhiteSpace(text) || Sensitive(text) || ChatMemoryQuality.Assess(text).ShortLived) return false;
        if (!string.IsNullOrWhiteSpace(plan.Subject))
        {
            if (text.IndexOf(plan.Subject, StringComparison.OrdinalIgnoreCase) >= 0 ||
                ChatMemorySearch.RelatesToProfile(text, field ?? "General", plan.Subject)) return true;
            if (focused) return false;
        }
        if (plan.Topic.Id == ChatTopic.CustomId) return ChatMemorySearch.RelatesToProfile(text, field ?? "General", plan.Query);
        return Affinity(plan.Topic, text, field) > 0;
    }
}
