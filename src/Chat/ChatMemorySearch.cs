using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

internal sealed class ChatMemoryRetrieval
{
    internal IList<string> Items;
    internal IList<ChatMemoryNote> SelectedNotes;
    internal int EligibleCount, MatchedCount, FixedCount, RetrievedCount, Characters, Utf8Bytes, EstimatedTokens;
}

// A local, immutable inverted index. Relevance is scored against the authorized document set.
internal sealed class ChatMemorySearch
{
    internal const int Light = 0, Balanced = 1, Rich = 2;
    private readonly List<Document> documents = new List<Document>();
    private readonly Dictionary<string, List<Posting>> postings = new Dictionary<string, List<Posting>>(StringComparer.Ordinal);

    private sealed class Document
    {
        internal ChatMemoryNote Note;
        internal int Order, Length, Importance;
        internal string Category, Normalized;
    }

    private sealed class Posting
    {
        internal Document Document;
        internal int Count;
    }

    private sealed class Match
    {
        internal Document Document;
        internal double Score, PrimaryCoverage;
        internal int DirectHits;
    }

    private sealed class QueryTerm
    {
        internal string Value;
        internal double Weight;
        internal bool Primary, Direct;
    }

    private static readonly string[] Fillers = new[] { "你还记不记得", "你记不记得", "还记不记得", "你还记得", "你记得", "记不记得", "还记得", "关于我", "对我的", "我以前", "我之前", "我曾经", "很早之前", "我告诉过你", "我跟你说过", "我说过", "我提过", "用户", "我一直喜欢", "我平时喜欢", "我长期喜欢", "我不喜欢", "我喜欢", "不喜欢", "喜欢", "最喜爱", "最喜欢", "偏好", "喜好", "爱好", "兴趣", "习惯", "知道", "了解", "回忆", "记得", "告诉我", "告诉你", "说过", "那些", "有哪些", "是什么", "是多少", "为什么", "能不能", "请问", "请说", "请你", "什么", "怎么", "如何", "哪个", "哪些", "那件", "那个", "这个", "这些", "那种", "一下", "一下子", "刚才", "上次", "以前", "之前", "现在", "过去", "最近", "今天", "我的", "你的", "我们的", "我", "你", "呢", "呀", "吗", "的", "了" };
    private static readonly HashSet<string> EnglishStop = new HashSet<string>(new[] { "the", "and", "for", "with", "from", "you", "your", "what", "which", "about", "this", "that", "these", "those", "remember", "recall", "know", "like", "likes", "favorite", "preferences", "interests", "hobbies", "habits", "my", "me", "of", "in", "is", "are", "was", "were", "do", "did", "can", "it", "to", "a", "an" }, StringComparer.Ordinal);

    // Small local topic vocabulary, used as weak matches alongside literal terms.
    private static readonly string[][] Topics = new[] {
        new[] { "电影", "影片", "影院", "电影院", "片子", "影视", "电影票", "movie", "cinema", "film" },
        new[] { "天文", "星空", "星座", "天体", "宇宙", "星系", "观星", "astronomy", "stargazing" },
        new[] { "科研", "研究", "实验", "课题", "论文", "学术", "research", "experiment" },
        new[] { "流体", "多相流", "气液", "湍流", "流场", "流体力学", "cfd", "fluid" },
        new[] { "旅行", "旅游", "出游", "出行", "旅途", "travel", "trip" },
        new[] { "饮食", "吃饭", "口味", "美食", "食物", "菜品", "饮料", "咖啡", "红茶", "food", "diet" },
        new[] { "音乐", "歌曲", "乐曲", "乐队", "古典乐", "演奏", "music", "song" },
        new[] { "作息", "早起", "晚睡", "睡眠", "起床", "熬夜", "生活规律", "sleep", "routine" },
        new[] { "学习", "备考", "复习", "考试", "功课", "课程", "study", "exam" },
        new[] { "称呼", "昵称", "名字", "叫我", "nickname", "name" },
        new[] { "交流", "回答", "解释", "推导", "结论", "表达", "回复", "沟通", "communication", "explanation" },
        new[] { "运动", "锻炼", "健身", "跑步", "游泳", "sports", "exercise" },
        new[] { "读书", "阅读", "书籍", "小说", "书单", "reading", "book" },
        new[] { "编程", "代码", "程序", "开发", "软件", "coding", "programming" }
    };

    internal ChatMemorySearch(IList<ChatMemoryNote> notes)
    {
        foreach (var note in notes)
        {
            var normalized = Normalize(note.Text);
            var assessment = ChatMemoryQuality.Assess(note);
            var doc = new Document { Note = note, Order = documents.Count, Normalized = normalized, Category = assessment.Category, Importance = assessment.Importance };
            var terms = Terms(normalized);
            AddTopics(normalized, terms);
            doc.Length = Math.Max(1, terms.Values.Sum());
            documents.Add(doc);
            foreach (var term in terms)
            {
                List<Posting> list;
                if (!postings.TryGetValue(term.Key, out list)) postings[term.Key] = list = new List<Posting>();
                list.Add(new Posting { Document = doc, Count = term.Value });
            }
        }
    }

    internal ChatMemoryRetrieval Retrieve(IList<ChatMemoryNote> eligible, string conversationId, string query,
        bool broadRecall, IEnumerable<string> recent, int level)
    {
        var allowed = new HashSet<ChatMemoryNote>(eligible);
        var authorized = documents.Where(doc => allowed.Contains(doc.Note)).ToList();
        var selected = new List<string>();
        var selectedNotes = new List<ChatMemoryNote>();
        var selectedFacts = new List<ChatPersonalFact>();
        var selectedTexts = new HashSet<string>(StringComparer.Ordinal);
        var result = new ChatMemoryRetrieval { EligibleCount = authorized.Count };
        foreach (var doc in authorized.Where(doc => !doc.Note.RetrieveWhenRelevant))
            if (Append(doc, selected, selectedNotes, selectedTexts, selectedFacts, false, level)) result.FixedCount++;

        var candidates = new HashSet<Document>(authorized.Where(doc => doc.Note.RetrieveWhenRelevant));
        if (candidates.Count > 0)
        {
            string primary = Normalize(query);
            var queryTerms = new Dictionary<string, QueryTerm>(StringComparer.Ordinal);
            AddQueryTerms(primary, queryTerms, true);
            bool hasSubject = queryTerms.Values.Any(term => term.Direct);
            if (!broadRecall && IsFollowup(primary) && recent != null)
                foreach (string text in recent.Take(2)) AddQueryTerms(Normalize(text), queryTerms, false);
            var matches = Rank(candidates, queryTerms, conversationId);
            IEnumerable<Document> ranked;
            if (broadRecall && (!hasSubject || matches.Count == 0))
            {
                string category = QueryCategory(primary);
                var recalled = candidates.Where(doc => category == null || doc.Category == category).OrderByDescending(doc => doc.Importance)
                    .ThenByDescending(doc => Observed(doc.Note, conversationId)).ThenByDescending(doc => doc.Order).ToList();
                // For an unrestricted personal recall, diversify the first few slots across types.
                ranked = category == null ? recalled.GroupBy(doc => doc.Category).Select(group => group.First()).Concat(recalled).Distinct() : recalled;
                result.MatchedCount = recalled.Count;
            }
            else
            {
                double threshold = matches.Count == 0 ? 0 : Math.Max(.12, matches[0].Score * .24);
                var relevant = matches.Where(match => match.Score >= threshold).ToList();
                ranked = relevant.Select(match => match.Document);
                result.MatchedCount = relevant.Count;
            }
            foreach (var doc in ranked.Take(128))
            {
                if (result.RetrievedCount >= Limit(level)) break;
                if (Append(doc, selected, selectedNotes, selectedTexts, selectedFacts, true, level)) result.RetrievedCount++;
            }
        }
        string serialized = ChatStorage.Json().Serialize(selected);
        result.Items = selected.AsReadOnly();
        result.SelectedNotes = selectedNotes.AsReadOnly();
        int scopeOverhead = ScopeOverhead(selectedNotes);
        result.Characters = selected.Count == 0 ? 0 : serialized.Length + scopeOverhead;
        result.Utf8Bytes = selected.Count == 0 ? 0 : Encoding.UTF8.GetByteCount(serialized) + scopeOverhead;
        result.EstimatedTokens = selected.Count == 0 ? 0 : EstimateTokens(serialized) + scopeOverhead;
        return result;
    }

    private List<Match> Rank(HashSet<Document> allowed, Dictionary<string, QueryTerm> query, string conversationId)
    {
        var matches = new Dictionary<Document, Match>();
        double averageLength = Math.Max(1, allowed.Average(doc => doc.Length));
        var applicable = query.Values.Where(term => postings.ContainsKey(term.Value))
            .Select(term => new { Term = term, Eligible = postings[term.Value].Where(item => allowed.Contains(item.Document)).ToList() })
            .Where(item => item.Eligible.Count > 0).OrderBy(item => item.Eligible.Count).ThenByDescending(item => item.Term.Weight).Take(160).ToList();
        foreach (var item in applicable)
        {
            var term = item.Term; var eligible = item.Eligible;
            double idf = Math.Log(1 + (allowed.Count - eligible.Count + .5) / (eligible.Count + .5));
            foreach (var posting in eligible)
            {
                Match match;
                if (!matches.TryGetValue(posting.Document, out match)) matches[posting.Document] = match = new Match { Document = posting.Document };
                double frequency = posting.Count * 2.2 / (posting.Count + 1.2 * (.25 + .75 * posting.Document.Length / averageLength));
                match.Score += idf * term.Weight * frequency;
                if (term.Primary && term.Direct) { match.PrimaryCoverage += term.Weight; match.DirectHits++; }
            }
        }
        double primaryWeight = query.Values.Where(term => term.Primary && term.Direct).Sum(term => term.Weight);
        if (primaryWeight > 0)
            foreach (var match in matches.Values) match.Score *= 1 + .5 * Math.Min(1, match.PrimaryCoverage / primaryWeight);
        foreach (var match in matches.Values)
            match.Score *= 1 + .06 * (match.Document.Importance - ChatMemoryQuality.Normal);
        return matches.Values.OrderByDescending(match => match.Score).ThenByDescending(match => match.DirectHits)
            .ThenByDescending(match => Observed(match.Document.Note, conversationId)).ThenBy(match => match.Document.Order).ToList();
    }

    private static int ScopeOverhead(IList<ChatMemoryNote> notes)
    {
        return notes.Any(note => note.PublicMemoryKey == null) && notes.Any(note => note.PublicMemoryKey != null) ? 1 : 0;
    }

    private static bool Append(Document doc, List<string> selected, List<ChatMemoryNote> selectedNotes, HashSet<string> texts, List<ChatPersonalFact> facts, bool retrieved, int level)
    {
        string key = ChatPersonalFact.Clean(doc.Normalized);
        var fact = ChatPersonalFact.ParseStored(doc.Note.Text);
        if (texts.Contains(key) || fact != null && facts.Any(other => ChatPersonalFact.Equivalent(fact, other))) return false;
        selected.Add(doc.Note.Text);
        selectedNotes.Add(doc.Note);
        string serialized = ChatStorage.Json().Serialize(selected);
        int scopeOverhead = ScopeOverhead(selectedNotes);
        if (serialized.Length + scopeOverhead > ChatMemoryLibrary.ContextBudget || retrieved && (EstimateTokens(serialized) + scopeOverhead > TokenLimit(level) || Encoding.UTF8.GetByteCount(serialized) + scopeOverhead > ByteLimit(level)))
        { selected.RemoveAt(selected.Count - 1); selectedNotes.RemoveAt(selectedNotes.Count - 1); return false; }
        texts.Add(key);
        if (fact != null) facts.Add(fact);
        return true;
    }

    internal static int Limit(int level) { return level == Light ? 4 : level == Rich ? 12 : 8; }
    internal static int TokenLimit(int level) { return level == Light ? 420 : level == Rich ? 1300 : 850; }
    internal static int ByteLimit(int level) { return level == Light ? 1600 : level == Rich ? 4500 : 3000; }

    // A transparent approximation for the UI; exact provider counts depend on its tokenizer.
    internal static int EstimateTokens(string text)
    {
        int count = 0, run = 0;
        foreach (char c in text ?? "")
        {
            if (c < 128 && char.IsLetterOrDigit(c)) { run++; continue; }
            count += (run + 2) / 3; run = 0;
            if (!char.IsWhiteSpace(c)) count++;
        }
        return count + (run + 2) / 3;
    }

    private static void AddQueryTerms(string normalized, Dictionary<string, QueryTerm> query, bool primary)
    {
        var direct = Terms(normalized);
        foreach (string term in direct.Keys)
            AddQueryTerm(query, term, (term[0] == 'w' ? 1.35 : term.Length == 5 ? 1.45 : 1) * (primary ? 1 : .4), primary, true);
        var aliases = new Dictionary<string, int>(StringComparer.Ordinal); AddTopics(normalized, aliases);
        foreach (string alias in aliases.Keys) AddQueryTerm(query, alias, primary ? .40 : .14, primary, false);
    }

    private static void AddQueryTerm(Dictionary<string, QueryTerm> query, string term, double weight, bool primary, bool direct)
    {
        QueryTerm previous;
        if (!query.TryGetValue(term, out previous) || previous.Weight < weight)
            query[term] = new QueryTerm { Value = term, Weight = weight, Primary = primary, Direct = direct };
    }

    private static Dictionary<string, int> Terms(string normalized)
    {
        string text = normalized;
        foreach (var filler in Fillers) text = text.Replace(filler, " ");
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        int index = 0;
        while (index < text.Length)
        {
            if (!char.IsLetterOrDigit(text[index])) { index++; continue; }
            bool cjk = IsCjk(text[index]); int start = index++;
            while (index < text.Length && char.IsLetterOrDigit(text[index]) && IsCjk(text[index]) == cjk) index++;
            if (cjk)
            {
                for (int i = start; i + 1 < index; i++)
                {
                    Add(result, "c:" + text.Substring(i, 2));
                    if (i + 2 < index) Add(result, "c:" + text.Substring(i, 3));
                }
            }
            else
            {
                string word = text.Substring(start, index - start);
                if (word.Length >= 2 && !EnglishStop.Contains(word)) Add(result, "w:" + word);
            }
        }
        return result;
    }

    private static void Add(Dictionary<string, int> result, string term)
    {
        int count; result.TryGetValue(term, out count); result[term] = count + 1;
    }

    private static void AddTopics(string text, Dictionary<string, int> result)
    {
        for (int index = 0; index < Topics.Length; index++)
            if (Topics[index].Any(text.Contains)) result["@" + index] = 1;
    }

    private static bool IsCjk(char c) { return c >= '\u3400' && c <= '\u9fff' || c >= '\u3040' && c <= '\u30ff' || c >= '\uac00' && c <= '\ud7af'; }

    private static string Normalize(string text)
    {
        text = (text ?? "").Trim();
        try { return text.Normalize(NormalizationForm.FormKC).ToLowerInvariant(); }
        catch (ArgumentException) { return text.ToLowerInvariant(); }
    }

    internal static bool IsFollowup(string text)
    {
        return !string.IsNullOrWhiteSpace(text) && text.Length <= 64 && new[] { "刚才", "前面", "那个", "这个", "这件", "那件", "它", "继续", "然后呢", "接着", "再说说", "具体一点", "那该", "那怎么", "那是什么", "那它", "那你", "what about", "and then", "about that" }.Any(text.Contains);
    }

    internal static bool IsGeneralProfileRecall(string text)
    {
        text = Normalize(text);
        return new[] { "继续聊一下", "聊聊天", "随便聊聊", "你了解我吗", "你记得我吗", "你对我有什么了解", "关于我", "我的个人资料", "我的画像", "about me" }.Any(text.Contains);
    }

    internal static bool RelatesToProfile(string text, string field, string query)
    {
        string subject = Normalize(query), value = Normalize(text);
        if (subject.Length == 0) return false;
        var terms = Terms(subject);
        var document = Terms(value);
        if (terms.Keys.Any(document.ContainsKey)) return true;
        var queryTopics = new Dictionary<string, int>(); var valueTopics = new Dictionary<string, int>();
        AddTopics(subject, queryTopics); AddTopics(value, valueTopics);
        if (queryTopics.Keys.Any(valueTopics.ContainsKey)) return true;
        if (field == "Interests") return new[] { "我的兴趣", "我的偏好", "我的喜好", "我有什么爱好", "我喜欢什么", "我有哪些爱好", "我有哪些兴趣", "my interests", "my hobbies", "my preferences" }.Any(subject.Contains);
        if (field == "Background") return new[] { "研究方向", "科研方向", "长期目标", "工作背景", "学习阶段", "工作状态", "我的背景", "research direction" }.Any(subject.Contains);
        if (field == "Habits") return new[] { "我的习惯", "生活习惯", "生活规律", "我的作息", "my habits" }.Any(subject.Contains);
        return QueryCategory(subject) == field;
    }

    private static string QueryCategory(string text)
    {
        if (new[] { "称呼", "昵称", "名字", "叫我", "name", "nickname" }.Any(text.Contains)) return "PreferredName";
        if (new[] { "喜好", "偏好", "兴趣", "爱好", "喜欢", "收藏", "hobbies", "interests", "preferences" }.Any(text.Contains)) return "Interests";
        if (new[] { "交流", "思考习惯", "回答习惯", "表达习惯", "回复方式", "communication" }.Any(text.Contains)) return "Communication";
        if (new[] { "习惯", "作息", "生活规律", "habits", "routine" }.Any(text.Contains)) return "Habits";
        if (new[] { "研究方向", "长期目标", "工作背景", "学习阶段", "工作状态", "背景", "research direction", "background" }.Any(text.Contains)) return "Background";
        return null;
    }

    private static long Observed(ChatMemoryNote note, string conversationId)
    {
        DateTimeOffset value;
        return DateTimeOffset.TryParse(note.ObservedIn(conversationId), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out value) ? value.UtcTicks : 0;
    }
}
