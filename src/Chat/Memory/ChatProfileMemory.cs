using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class ChatProfileMemoryLine
{
    internal string Field, Text;
    internal ChatProfileMemoryFact Fact;
    internal string Key { get { return ChatBackupArchive.DerivedId("profile-memory\n" + Field + "\n" + Text); } }
}

// These comparisons are limited to explicit facts and complete clauses, so incidental word overlap
// cannot remove detailed evidence or assert a contradiction.
internal sealed class ChatProfileMemoryFact
{
    internal string Field, Subject, Value, Literal;
    internal bool Negative;

    internal static ChatProfileMemoryFact Parse(string text, string field = null)
    {
        string normalized = Normalize(text);
        string plain = normalized.Replace("“", "").Replace("”", "").Replace("「", "").Replace("」", "").Replace("\"", "");
        var result = new ChatProfileMemoryFact { Literal = normalized };
        if (plain.Length == 0 || new[] { "假设", "比如", "可能", "如果", "以前", "曾经", "今天", "暂时", "也许" }.Any(plain.Contains)) return result;
        var name = Regex.Match(plain, @"^(?:用户|我)?(?:的)?(?:昵称|称呼|名字)(?:是|为|:)\s*(.+)$");
        if (!name.Success) name = Regex.Match(plain, @"^(?:用户希望(?:被)?称呼?为|我希望你叫我|我希望你以后叫我|以后叫我|请称呼我)\s*(.+)$");
        if (name.Success) return Create(result, "PreferredName", "name", name.Groups[1].Value, false);
        var background = Regex.Match(plain, @"^(?:用户|我)?(?:的)?(研究方向|科研方向|长期目标|工作方向|学习阶段|工作状态)(?:是|为|:)\s*(.+)$");
        if (background.Success) return Create(result, "Background", background.Groups[1].Value == "科研方向" ? "研究方向" : background.Groups[1].Value, background.Groups[2].Value, false);
        var interest = Regex.Match(plain, @"^(?:用户|我)?(?:的)?(?:一直|平时|长期|特别|更)?(不喜欢|不喜爱|不爱|喜欢|喜爱|爱好|偏好)(?:是|为|:)?\s*(.+)$");
        if (interest.Success) return Create(result, "Interests", interest.Groups[2].Value, "", interest.Groups[1].Value.StartsWith("不"));
        var habit = Regex.Match(plain, @"^(?:用户|我)?(?:一直|平时|长期)?(不习惯|习惯)(?:是|为|:)?\s*(.+)$");
        if (habit.Success) return Create(result, field == "Communication" ? field : "Habits", habit.Groups[2].Value, "", habit.Groups[1].Value.StartsWith("不"));
        var communication = Regex.Match(plain, @"^(?:用户希望|我希望)(?:你)?(?:以后|每次|回答时|回复时)?\s*(.+)$");
        if (communication.Success && new[] { "回答", "回复", "解释", "结论", "推导", "交流", "语气", "简短", "详细" }.Any(plain.Contains))
            return Create(result, "Communication", communication.Groups[1].Value, "", false);
        var known = ChatMemoryLibrary.ScopedFact(text);
        if (known != null) return FromPersonal(known, normalized);
        if (field == null || plain.Length > 80 || plain.IndexOfAny(new[] { ',', '，', ';', '；', '。', '？', '?' }) >= 0) return result;
        if (field == "PreferredName") return Create(result, field, "name", plain, false);
        if (field == "Background") return Create(result, field, "", plain, false);
        if (field == "Interests" || field == "Habits" || field == "Communication") return Create(result, field, plain, "", false);
        return result;
    }

    internal static ChatProfileMemoryFact FromPersonal(ChatPersonalFact fact, string literal = null)
    {
        if (fact == null) return null;
        var result = new ChatProfileMemoryFact { Literal = literal ?? Normalize(fact.Evidence), Field = fact.Field, Negative = fact.Negative };
        if (fact.Field == "Background")
        {
            result.Subject = Normalize(fact.Subject).Replace("我的", "").TrimEnd('是');
            result.Value = Normalize(fact.Evidence).Replace(Normalize(fact.Subject), "");
        }
        else if (fact.Field == "PreferredName") { result.Subject = "name"; result.Value = Normalize(fact.Value); }
        else if (fact.Field == "MemoryOnly")
        {
            result.Subject = Normalize(fact.Subject);
            result.Value = Normalize(fact.Value).Replace("请记住,", "").Replace("记住,", "");
        }
        else { result.Subject = Normalize(fact.Subject); result.Value = ""; }
        return result;
    }

    private static ChatProfileMemoryFact Create(ChatProfileMemoryFact result, string field, string subject, string value, bool negative)
    {
        subject = Normalize(subject); value = Normalize(value);
        if (subject.Length > 120 || value.Length > 120 || subject.IndexOfAny(new[] { ',', ';', '。', '？', '?' }) >= 0 ||
            value.IndexOfAny(new[] { ',', ';', '。', '？', '?' }) >= 0) return result;
        result.Field = field; result.Subject = subject; result.Value = value; result.Negative = negative;
        return result;
    }

    internal static bool Equivalent(ChatProfileMemoryFact first, ChatProfileMemoryFact second)
    {
        if (first == null || second == null) return false;
        if (first.Literal.Length > 0 && first.Literal == second.Literal) return true;
        if (first.Field == null || first.Field != second.Field || first.Negative != second.Negative) return false;
        if (first.Field == "Background" && (first.Subject == "" || second.Subject == "")) return first.Value == second.Value && first.Value != "";
        return first.Subject == second.Subject && first.Value == second.Value;
    }

    internal static bool Conflicts(ChatProfileMemoryFact first, ChatProfileMemoryFact second)
    {
        if (first == null || second == null || first.Field == null || first.Field != second.Field || string.IsNullOrEmpty(first.Subject) || first.Subject != second.Subject) return false;
        return first.Negative != second.Negative || (first.Field == "PreferredName" || first.Field == "Background" || first.Field == "MemoryOnly") && first.Value != second.Value;
    }

    internal static bool Replaced(ChatProfileMemoryFact fact, IEnumerable<ChatFactRevision> changes)
    {
        return changes.Any(change => Conflicts(fact, FromPersonal(change.Current)) || Equivalent(fact, FromPersonal(change.Previous)));
    }

    private static string Normalize(string text)
    {
        text = ChatPersonalFact.Clean(text);
        try { text = text.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { }
        return Regex.Replace(text.ToLowerInvariant(), @"\s+", " ").Trim();
    }
}

internal sealed class ChatKnowledgeSelection
{
    internal ChatUserProfile Profile;
    internal IList<ChatProfileMemoryLine> AuthorizedProfile, SelectedProfile;
    internal IList<ChatMemoryNote> PublicNotes;
    internal IList<string> AllowedPublicKeys;
    internal ChatMemoryRetrieval Memory;
    internal IList<ChatTurn> AuthorizedHistory;
    internal readonly List<string> Decisions = new List<string>();
    internal int Repeated, Conflicting;
}

internal static class ChatProfileMemory
{
    internal const int Topic = 0, Full = 1, AllFields = 31;
    internal static readonly string[] Fields = { "PreferredName", "Interests", "Communication", "Background", "Habits" };
    internal static readonly string[] Labels = { "称呼", "兴趣喜好", "交流偏好", "背景目标", "生活习惯" };

    internal static IList<ChatProfileMemoryLine> Lines(ChatUserProfile profile, int mask)
    {
        var result = new List<ChatProfileMemoryLine>();
        if (profile == null) return result;
        string[] values = { profile.PreferredName, profile.Interests, profile.Communication, profile.Background, profile.Habits };
        for (int i = 0; i < Fields.Length; i++)
        {
            if ((mask & (1 << i)) == 0) continue;
            var pieces = i == 0 ? new[] { values[i] ?? "" } : Split(values[i]);
            if (i == 1) pieces = pieces.SelectMany(part => ExpandInterests(part, true)).ToArray();
            foreach (string text in pieces.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                var fact = ChatProfileMemoryFact.Parse(text, Fields[i]);
                result.Add(new ChatProfileMemoryLine { Field = Fields[i], Text = text.Trim(), Fact = fact });
            }
        }
        return result;
    }

    private static string[] Split(string value)
    {
        return Regex.Split(value ?? "", @"[\r\n。；;]+").Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part.Trim()).ToArray();
    }

    private static IEnumerable<string> ExpandInterests(string clause, bool allowBare)
    {
        if (!clause.Contains("、")) return new[] { clause };
        var match = Regex.Match(clause, @"^((?:用户|我)?(?:的)?(?:一直|平时|长期|特别|更)?(?:不喜欢|不喜爱|不爱|喜欢|喜爱|爱好|偏好)(?:是|为|[:：])?)([^，,；;。！？?]+)$");
        string list = match.Success ? match.Groups[2].Value : clause;
        if (!match.Success && !allowBare) return new[] { clause };
        var items = list.Split('、');
        if (items.Any(item => string.IsNullOrWhiteSpace(item) || item.Trim().Length > 60 || item.IndexOfAny(new[] { ',', '，', '。', '？', '?' }) >= 0))
            return new[] { clause };
        return items.Select(item => (match.Success ? match.Groups[1].Value : "") + item.Trim()).ToArray();
    }

    internal static ChatKnowledgeSelection Prepare(ChatUserProfile profile, int mask, int mode, string query, IEnumerable<string> recent,
        IList<ChatMemoryNote> publicNotes, IList<ChatFactRevision> changes)
    {
        var result = new ChatKnowledgeSelection();
        var lines = Lines(profile, mask);
        var valid = new List<ChatProfileMemoryLine>();
        foreach (var line in lines)
        {
            if (ChatProfileMemoryFact.Replaced(line.Fact, changes) || lines.Any(other => other != line && ChatProfileMemoryFact.Conflicts(line.Fact, other.Fact)))
            {
                result.Conflicting++; result.Decisions.Add("暂缓画像 · " + line.Text); continue;
            }
            if (valid.Any(other => ChatProfileMemoryFact.Equivalent(line.Fact, other.Fact)))
            {
                result.Repeated++; continue;
            }
            valid.Add(line);
        }
        result.AuthorizedProfile = valid;
        string subject = query ?? "";
        if (ChatMemorySearch.IsFollowup(subject) && recent != null) subject += "\n" + string.Join("\n", recent.Take(2));
        bool open = ChatMemorySearch.IsGeneralProfileRecall(subject) || ChatFactRevision.StatedFacts(query).Count > 0;
        result.SelectedProfile = valid.Where(line => mode == Full || open || line.Field == "PreferredName" || line.Field == "Communication" ||
            ChatMemorySearch.RelatesToProfile(line.Text, line.Field, subject)).ToList();
        result.Profile = BuildProfile(result.SelectedProfile);
        if (valid.Count == 0 && changes.Count == 0)
        {
            result.PublicNotes = publicNotes;
            result.AllowedPublicKeys = publicNotes.Select(note => note.PublicMemoryKey).ToList();
            return result;
        }
        var filtered = new List<ChatMemoryNote>();
        var access = new List<string>();
        foreach (var note in publicNotes)
        {
            var clauses = Split(note.Text).SelectMany(clause => ExpandInterests(clause, false)).ToArray();
            var kept = new List<string>();
            var safe = new List<string>();
            foreach (string clause in clauses)
            {
                var fact = ChatProfileMemoryFact.Parse(clause);
                bool conflict = ChatProfileMemoryFact.Replaced(fact, changes) || valid.Any(line => ChatProfileMemoryFact.Conflicts(fact, line.Fact));
                bool repeat = result.SelectedProfile.Any(line => ChatProfileMemoryFact.Equivalent(fact, line.Fact));
                if (conflict) { result.Conflicting++; result.Decisions.Add("公共记忆冲突暂缓 · " + clause); }
                else
                {
                    safe.Add(clause);
                    if (repeat) { result.Repeated++; result.Decisions.Add("公共记忆与画像重复 · " + clause); }
                    else kept.Add(clause);
                }
            }
            if (safe.Count == 0) continue;
            string publicKey = safe.Count == clauses.Length ? note.PublicMemoryKey :
                ChatBackupArchive.DerivedId("public-safe\n" + note.PublicMemoryKey + "\n" + string.Join("。", safe));
            access.Add(publicKey);
            if (kept.Count == 0) continue;
            if (kept.Count == clauses.Length) filtered.Add(note);
            else
            {
                var copy = note.Copy(); copy.Text = string.Join("。", kept); copy.PublicMemoryKey = publicKey; filtered.Add(copy);
            }
        }
        result.AllowedPublicKeys = access;
        result.PublicNotes = filtered.Count == publicNotes.Count && filtered.SequenceEqual(publicNotes) ? publicNotes : filtered.AsReadOnly();
        return result;
    }

    internal static void ApplyRolePriority(ChatKnowledgeSelection selection, IList<ChatMemoryNote> selected)
    {
        var facts = selected.Where(note => note.PublicMemoryKey == null).SelectMany(note => Split(note.Text)).Select(text => ChatProfileMemoryFact.Parse(text)).ToList();
        var remaining = selection.SelectedProfile.Where(line =>
        {
            if (facts.Any(other => ChatProfileMemoryFact.Conflicts(line.Fact, other))) { selection.Conflicting++; selection.Decisions.Add("会话独立记忆优先 · " + line.Text); return false; }
            if (facts.Any(other => ChatProfileMemoryFact.Equivalent(line.Fact, other))) { selection.Repeated++; return false; }
            return true;
        }).ToList();
        selection.SelectedProfile = remaining;
        selection.Profile = BuildProfile(remaining);
    }

    internal static string PublicRelation(string text, IList<ChatProfileMemoryLine> profile)
    {
        var facts = Split(text).SelectMany(part => ExpandInterests(part, false)).Select(part => ChatProfileMemoryFact.Parse(part)).ToList();
        if (facts.Any(fact => profile.Any(line => ChatProfileMemoryFact.Conflicts(fact, line.Fact)))) return "与画像存在明确冲突";
        if (facts.Any(fact => profile.Any(line => ChatProfileMemoryFact.Equivalent(fact, line.Fact)))) return "与画像有重复内容";
        return null;
    }

    internal static ChatUserProfile BuildProfile(IEnumerable<ChatProfileMemoryLine> lines)
    {
        var lookup = lines.ToLookup(line => line.Field, line => line.Text);
        return new ChatUserProfile { PreferredName = string.Join("\n", lookup["PreferredName"]), Interests = string.Join("\n", lookup["Interests"]),
            Communication = string.Join("\n", lookup["Communication"]), Background = string.Join("\n", lookup["Background"]), Habits = string.Join("\n", lookup["Habits"]) }.Normalize();
    }
}
