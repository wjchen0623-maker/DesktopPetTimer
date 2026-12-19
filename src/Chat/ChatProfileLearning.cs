using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class ChatProfileProposal
{
    public string Field { get; set; }
    public string Key { get; set; }
    public string Evidence { get; set; }
    public string Text { get; set; }
}

internal sealed class ChatLearnedProfileEntry
{
    public string Id { get; set; }
    public string Field { get; set; }
    public string Text { get; set; }
    public string Evidence { get; set; }
    public string CharacterId { get; set; }
    public string ConversationId { get; set; }
    public string TurnId { get; set; }
    public bool Resolved { get; set; }
    public bool Active { get; set; }
    public bool Automatic { get; set; }
}

internal sealed class ChatProfileLearning
{
    internal const int Off = 0, Review = 1, Automatic = 2;
    private const string FileName = "user-profile-learning.json";
    private readonly ChatStorage storage;
    internal IList<ChatLearnedProfileEntry> Entries { get; private set; }

    internal ChatProfileLearning(ChatStorage storage)
    {
        this.storage = storage;
        Entries = (storage.Read<List<ChatLearnedProfileEntry>>(FileName) ?? new List<ChatLearnedProfileEntry>())
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.Id) && ValidField(item.Field) &&
                !string.IsNullOrWhiteSpace(item.Text) && item.Text.Length <= ChatUserProfile.FieldLimit).ToList().AsReadOnly();
    }

    internal static bool ValidField(string field)
    {
        return field == "PreferredName" || field == "Interests" || field == "Communication" || field == "Background";
    }

    internal static string Label(string field)
    {
        switch (field)
        {
            case "PreferredName": return "称呼";
            case "Interests": return "兴趣偏好";
            case "Communication": return "交流与思考习惯";
            case "Background": return "学习、工作与长期目标";
            default: return "画像";
        }
    }

    internal ChatUserProfile Effective(ChatUserProfile manual)
    {
        var profile = manual.Normalize();
        foreach (var entry in Entries.Where(item => item.Active)) TryMerge(profile, entry, false);
        return profile;
    }

    internal void CollectLocal(string characterId, string conversationId, IEnumerable<ChatTurn> turns, int mode, ChatUserProfile manual)
    {
        if (mode == Off) return;
        var entries = new List<ChatLearnedProfileEntry>(Entries);
        var direct = turns.Where(item => item != null && item.IncludedInModelHistory && !item.IsOpening && !string.IsNullOrWhiteSpace(item.User))
            .SelectMany(turn => ChatPersonalFact.Sentences(turn.User).Select(sentence => new { turn.Id, Sentence = sentence, Fact = ChatPersonalFact.Parse(sentence) }))
            .Where(item => item.Fact != null && ValidField(item.Fact.Field)).ToList();
        foreach (var item in direct)
            Add(entries, characterId, conversationId, item.Id, item.Fact.Field, item.Fact.Value, item.Sentence,
                mode == Automatic && !direct.Any(other => ChatPersonalFact.Conflicts(item.Fact, other.Fact)), manual);
        if (!entries.SequenceEqual(Entries)) Save(entries);
    }

    internal void CollectAnalysis(string characterId, string conversationId, ChatMemoryAnalysisBatch batch,
        IEnumerable<ChatProfileProposal> proposals, int mode, ChatUserProfile manual)
    {
        if (mode == Off || proposals == null) return;
        CollectLocal(characterId, conversationId, batch.Turns, mode, manual);
        var entries = new List<ChatLearnedProfileEntry>(Entries);
        foreach (var proposal in proposals)
        {
            int index = proposal == null ? -1 : batch.Keys.IndexOf(proposal.Key);
            if (index < 0 || !ValidField(proposal.Field) || string.IsNullOrWhiteSpace(proposal.Text) || proposal.Text.Trim().Length > ChatUserProfile.FieldLimit ||
                string.IsNullOrWhiteSpace(proposal.Evidence) || proposal.Evidence.Length > 400 || !(batch.Turns[index].User ?? "").Contains(proposal.Evidence)) continue;
            Add(entries, characterId, conversationId, batch.Turns[index].Id ?? proposal.Key, proposal.Field,
                proposal.Text.Trim(), proposal.Evidence, false, manual);
        }
        if (entries.Count != Entries.Count) Save(entries);
    }

    private static void Add(List<ChatLearnedProfileEntry> entries, string characterId, string conversationId, string turnId,
        string field, string text, string evidence, bool automatic, ChatUserProfile manual)
    {
        var fact = ChatPersonalFact.Parse(evidence);
        var existing = entries.FirstOrDefault(item => item.Field == field && (item.Text == text || ChatPersonalFact.Equivalent(fact, ChatPersonalFact.Parse(item.Evidence)) ||
            item.CharacterId == characterId && item.ConversationId == conversationId && item.TurnId == turnId && ChatPersonalFact.SameEvidence(item.Evidence, evidence)));
        if (existing != null)
        {
            if (automatic && !existing.Resolved && existing.Text == text && ChatPersonalFact.SameEvidence(existing.Evidence, evidence))
            {
                var proposed = manual.Normalize();
                foreach (var current in entries.Where(item => item.Active)) TryMerge(proposed, current, false);
                if (TryMerge(proposed, existing, true))
                {
                    var promoted = Copy(existing); promoted.Active = promoted.Resolved = promoted.Automatic = true;
                    promoted.CharacterId = characterId; promoted.ConversationId = conversationId; promoted.TurnId = turnId; promoted.Evidence = evidence;
                    entries[entries.IndexOf(existing)] = promoted;
                }
            }
            return;
        }
        var entry = new ChatLearnedProfileEntry { Id = Guid.NewGuid().ToString("N"), Field = field, Text = text, Evidence = evidence,
            CharacterId = characterId, ConversationId = conversationId, TurnId = turnId };
        var profile = manual.Normalize();
        foreach (var current in entries.Where(item => item.Active)) TryMerge(profile, current, false);
        if (automatic && TryMerge(profile, entry, true)) { entry.Active = entry.Resolved = entry.Automatic = true; }
        entries.Add(entry);
    }

    internal void Resolve(string id, string text, bool confirm, ChatUserProfile manual)
    {
        var entry = Entries.FirstOrDefault(item => item.Id == id);
        if (entry == null || entry.Resolved && !entry.Active) return;
        if (confirm)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > ChatUserProfile.FieldLimit) throw new ChatException("画像条目应为 1–300 字。");
        }
        var replacement = Copy(entry);
        replacement.Text = confirm ? text : entry.Text;
        replacement.Active = confirm;
        replacement.Resolved = true;
        if (confirm)
        {
            var effective = manual.Normalize();
            foreach (var other in Entries.Where(item => item.Active && item.Id != id)) TryMerge(effective, other, false);
            if (!TryMerge(effective, replacement, false)) throw new ChatException("画像内容与现有资料冲突或已达到长度上限，请先核对手填画像及已学习条目。");
            replacement.Automatic = false;
        }
        Save(Entries.Select(item => item.Id == id ? replacement : item).ToList());
    }

    internal int ConfirmNonConflicting(ChatUserProfile manual, IDictionary<string, string> edited)
    {
        var entries = new List<ChatLearnedProfileEntry>(Entries);
        var effective = Effective(manual);
        int count = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            string text;
            if (entries[i].Resolved || !edited.TryGetValue(entries[i].Id, out text)) continue;
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > ChatUserProfile.FieldLimit) continue;
            var entry = Copy(entries[i]); entry.Text = text;
            if (!TryMerge(effective, entry, false)) continue;
            entry.Active = entry.Resolved = true; entries[i] = entry; count++;
        }
        if (count > 0) Save(entries);
        return count;
    }

    private static bool TryMerge(ChatUserProfile profile, ChatLearnedProfileEntry entry, bool automatic)
    {
        string current = Value(profile, entry.Field);
        if (current.Split('\n').Any(line => line.Trim() == entry.Text)) return true;
        if (entry.Field == "PreferredName" && current.Length > 0) return false;
        var fact = ChatPersonalFact.Parse(entry.Text);
        if (fact != null && (ChatPersonalFact.Sentences(current).Any(line => ChatPersonalFact.Conflicts(fact, ChatPersonalFact.ParseStored(line))) ||
            fact.Field == "Interests" && fact.Negative && current.Contains(fact.Subject))) return false;
        // Multiple communication rules and background updates can conflict semantically. Let a user review additions when a field is populated.
        if (automatic && current.Length > 0 && (entry.Field == "Communication" || entry.Field == "Background")) return false;
        string next = current.Length == 0 ? entry.Text : current + "\n" + entry.Text;
        if (next.Length > ChatUserProfile.FieldLimit) return false;
        Set(profile, entry.Field, next);
        try { profile.Normalize(); return true; }
        catch (ChatException) { Set(profile, entry.Field, current); return false; }
    }

    private static string Value(ChatUserProfile profile, string field)
    {
        switch (field)
        {
            case "PreferredName": return profile.PreferredName ?? "";
            case "Interests": return profile.Interests ?? "";
            case "Communication": return profile.Communication ?? "";
            default: return profile.Background ?? "";
        }
    }

    private static void Set(ChatUserProfile profile, string field, string value)
    {
        switch (field)
        {
            case "PreferredName": profile.PreferredName = value; break;
            case "Interests": profile.Interests = value; break;
            case "Communication": profile.Communication = value; break;
            case "Background": profile.Background = value; break;
        }
    }

    private static ChatLearnedProfileEntry Copy(ChatLearnedProfileEntry item)
    {
        return new ChatLearnedProfileEntry { Id = item.Id, Field = item.Field, Text = item.Text, Evidence = item.Evidence,
            CharacterId = item.CharacterId, ConversationId = item.ConversationId, TurnId = item.TurnId,
            Resolved = item.Resolved, Active = item.Active, Automatic = item.Automatic };
    }

    private void Save(List<ChatLearnedProfileEntry> entries)
    {
        storage.Write(FileName, ChatStorage.Json().Serialize(entries));
        Entries = entries.AsReadOnly();
    }
}
