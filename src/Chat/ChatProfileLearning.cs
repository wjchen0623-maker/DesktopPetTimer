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
    public string ObservedUtc { get; set; }
    public List<ChatRevisionTarget> RevisionTargets { get; set; }
    public string ManualBefore { get; set; }
    public string SupersededBy { get; set; }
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
        Entries = Read();
    }

    private IList<ChatLearnedProfileEntry> Read()
    {
        return (storage.Read<List<ChatLearnedProfileEntry>>(FileName) ?? new List<ChatLearnedProfileEntry>())
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.Id) && ValidField(item.Field) &&
                !string.IsNullOrWhiteSpace(item.Text) && item.Text.Length <= ChatUserProfile.FieldLimit).ToList().AsReadOnly();
    }

    internal void Reload()
    {
        var latest = Read();
        if (ChatStorage.Json().Serialize(latest) != ChatStorage.Json().Serialize(Entries)) Entries = latest;
    }

    internal static bool ValidField(string field)
    {
        return field == "PreferredName" || field == "Interests" || field == "Communication" || field == "Background" || field == "Habits";
    }

    internal static string Label(string field)
    {
        switch (field)
        {
            case "PreferredName": return "称呼";
            case "Interests": return "兴趣偏好";
            case "Communication": return "交流与思考习惯";
            case "Background": return "学习、工作与长期目标";
            case "Habits": return "生活与使用习惯";
            default: return "画像";
        }
    }

    internal ChatUserProfile Effective(ChatUserProfile manual, string characterId = null, string conversationId = null, string currentMessage = null)
    {
        return Effective(manual, Entries, characterId, conversationId, currentMessage, null);
    }

    private static ChatUserProfile Effective(ChatUserProfile manual, IEnumerable<ChatLearnedProfileEntry> entries, string characterId,
        string conversationId, string currentMessage, string omitId)
    {
        var list = entries.ToList();
        var profile = manual.Normalize();
        var pending = list.Where(item => !item.Resolved && item.CharacterId == characterId && item.ConversationId == conversationId && EntryRevision(item) != null).ToList();
        var changes = ChatFactRevision.StatedFacts(currentMessage);
        foreach (var entry in list.Where(item => item.Active).Concat(pending))
        {
            var change = EntryRevision(entry);
            if (change != null && entry.ManualBefore != null && Value(manual, entry.Field) == entry.ManualBefore)
                Set(profile, entry.Field, MaskManual(Value(profile, entry.Field), change, entry.Field));
        }
        foreach (var change in changes.Where(item => ValidField(item.Current.Field)))
            Set(profile, change.Current.Field, MaskManual(Value(profile, change.Current.Field), change, change.Current.Field));
        foreach (var entry in list.Where(item => item.Active && item.Id != omitId))
        {
            if (pending.Any(item => Verified(item, entry)) || changes.Any(change => Replaces(change, entry))) continue;
            TryMerge(profile, entry, false);
        }
        return profile;
    }

    internal void CollectLocal(string characterId, string conversationId, IEnumerable<ChatTurn> turns, int mode, ChatUserProfile manual, bool live = false)
    {
        if (mode == Off) return;
        var records = turns.ToList();
        var order = ChatFactRevision.HistoryOrder(records);
        var entries = new List<ChatLearnedProfileEntry>(Entries);
        var direct = records.Where(item => item != null && item.IncludedInModelHistory && !item.IsOpening && !string.IsNullOrWhiteSpace(item.User))
            .SelectMany(turn => ChatPersonalFact.Sentences(turn.User).Select(sentence => new { Turn = turn, Sentence = sentence, Revision = ChatFactRevision.Parse(sentence) }))
            .Select(item => new { item.Turn, item.Sentence, item.Revision, Fact = item.Revision == null ? ChatPersonalFact.Parse(item.Sentence) : item.Revision.Current })
            .Where(item => item.Fact != null && ValidField(item.Fact.Field)).ToList();
        foreach (var item in direct)
        {
            if (item.Revision != null)
            {
                AddRevision(entries, characterId, conversationId, item.Turn, item.Revision, mode == Automatic, manual, order, live,
                    direct.Any(other => other.Turn.Id != item.Turn.Id && (ChatPersonalFact.Conflicts(other.Fact, item.Fact) || other.Revision != null && other.Revision.Replaces(item.Fact)) &&
                        ChatFactRevision.Newer(ChatFactRevision.Observed(other.Turn), ChatFactRevision.Observed(item.Turn), false, other.Turn.Id, item.Turn.Id, true, order)));
            }
            else
            {
                var directConflict = ChatFactRevision.DirectConflict(item.Sentence);
                if (entries.Any(entry => entry.Active && Replaces(directConflict, entry)) || MaskManual(Value(manual, item.Fact.Field), directConflict, item.Fact.Field) != Value(manual, item.Fact.Field))
                    AddRevision(entries, characterId, conversationId, item.Turn, directConflict, false, manual, order, live, false);
                else Add(entries, characterId, conversationId, item.Turn.Id, item.Fact.Field, item.Fact.Value, item.Sentence,
                    mode == Automatic && !direct.Any(other => ChatPersonalFact.Conflicts(item.Fact, other.Fact) || other.Revision != null && other.Revision.Replaces(item.Fact)), manual, ChatFactRevision.Observed(item.Turn), live, order);
            }
        }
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
            var proposedFact = ChatPersonalFact.ParseStored(proposal.Field == "PreferredName" ? "我希望你叫我" + proposal.Text : proposal.Text);
            if (ChatFactRevision.FromMessage(batch.Turns[index].User).Any(change => change.Replaces(proposedFact))) continue;
            Add(entries, characterId, conversationId, batch.Turns[index].Id ?? proposal.Key, proposal.Field,
                proposal.Text.Trim(), proposal.Evidence, false, manual, ChatFactRevision.Observed(batch.Turns[index]));
        }
        if (entries.Count != Entries.Count) Save(entries);
    }

    private static void Add(List<ChatLearnedProfileEntry> entries, string characterId, string conversationId, string turnId,
        string field, string text, string evidence, bool automatic, ChatUserProfile manual, string observedUtc, bool live = false, IDictionary<string, int> order = null)
    {
        var fact = ChatPersonalFact.Parse(evidence);
        var existing = entries.FirstOrDefault(item => item.Field == field && (item.Text == text || ChatPersonalFact.Equivalent(fact, ChatPersonalFact.Parse(item.Evidence)) ||
            item.CharacterId == characterId && item.ConversationId == conversationId && item.TurnId == turnId && ChatPersonalFact.SameEvidence(item.Evidence, evidence)));
        if (existing != null)
        {
            if (automatic && existing.Active && !string.IsNullOrWhiteSpace(observedUtc) && ChatFactRevision.Newer(observedUtc, existing.ObservedUtc, live, turnId, existing.TurnId,
                characterId == existing.CharacterId && conversationId == existing.ConversationId, order))
            {
                var reaffirmed = Copy(existing); reaffirmed.ObservedUtc = observedUtc;
                entries[entries.IndexOf(existing)] = reaffirmed;
            }
            if (automatic && !existing.Resolved && existing.Text == text && ChatPersonalFact.SameEvidence(existing.Evidence, evidence) && !ReplacedByActive(existing, entries))
            {
                var proposed = Effective(manual, entries, null, null, null, null);
                if (TryMerge(proposed, existing, true))
                {
                    var promoted = Copy(existing); promoted.Active = promoted.Resolved = promoted.Automatic = true;
                    promoted.CharacterId = characterId; promoted.ConversationId = conversationId; promoted.TurnId = turnId; promoted.Evidence = evidence; promoted.ObservedUtc = observedUtc;
                    entries[entries.IndexOf(existing)] = promoted;
                }
            }
            return;
        }
        var entry = new ChatLearnedProfileEntry { Id = Guid.NewGuid().ToString("N"), Field = field, Text = text, Evidence = evidence,
            CharacterId = characterId, ConversationId = conversationId, TurnId = turnId, ObservedUtc = observedUtc };
        var profile = Effective(manual, entries, null, null, null, null);
        if (automatic && !ReplacedByActive(entry, entries) && TryMerge(profile, entry, true)) { entry.Active = entry.Resolved = entry.Automatic = true; }
        entries.Add(entry);
    }

    private static void AddRevision(List<ChatLearnedProfileEntry> entries, string characterId, string conversationId, ChatTurn turn,
        ChatFactRevision change, bool automatic, ChatUserProfile manual, IDictionary<string, int> order, bool live, bool laterChange)
    {
        if (entries.Any(item => item.CharacterId == characterId && item.ConversationId == conversationId && item.TurnId == turn.Id &&
            ChatPersonalFact.SameEvidence(item.Evidence, change.Evidence))) return;
        var entry = new ChatLearnedProfileEntry { Id = Guid.NewGuid().ToString("N"), Field = change.Current.Field, Text = change.Current.Value,
            Evidence = change.Evidence, CharacterId = characterId, ConversationId = conversationId, TurnId = turn.Id, ObservedUtc = ChatFactRevision.Observed(turn) };
        var affected = entries.Where(item => item.Active && Replaces(change, item)).ToList();
        entry.RevisionTargets = affected.Where(item => ChatFactRevision.Newer(entry.ObservedUtc, item.ObservedUtc, live, entry.TurnId, item.TurnId,
            entry.CharacterId == item.CharacterId && entry.ConversationId == item.ConversationId, order))
            .Select(item => new ChatRevisionTarget { Id = item.Id, Text = item.Text, ObservedUtc = item.ObservedUtc }).ToList();
        string manualValue = Value(manual, entry.Field);
        bool manualConflict = MaskManual(manualValue, change, entry.Field) != manualValue;
        if (manualConflict && live) entry.ManualBefore = manualValue;
        var competing = entries.Where(item => !item.Resolved && Replaces(change, item)).ToList();
        if (automatic && !laterChange && !manualConflict && !entries.Any(item => item.Active && ActiveRevisionReplaces(item, entry) &&
            !ChatFactRevision.Newer(entry.ObservedUtc, item.ObservedUtc, live, entry.TurnId, item.TurnId, entry.CharacterId == item.CharacterId && entry.ConversationId == item.ConversationId, order)) &&
            affected.All(item => item.Automatic && Verified(entry, item)) &&
            competing.All(item => ChatFactRevision.Newer(entry.ObservedUtc, item.ObservedUtc, live, entry.TurnId, item.TurnId,
                entry.CharacterId == item.CharacterId && entry.ConversationId == item.ConversationId, order)))
        {
            var effective = Effective(manual, entries.Where(item => !affected.Contains(item)), null, null, null, null);
            if (TryMerge(effective, entry, false))
            {
                entry.Active = entry.Resolved = entry.Automatic = true;
                foreach (var item in affected.Concat(competing)) entries[entries.IndexOf(item)] = Retire(item, entry.Id);
            }
        }
        entries.Add(entry);
    }

    private static bool Replaces(ChatFactRevision change, ChatLearnedProfileEntry entry)
    {
        if (change == null) return false;
        var fact = entry.Field == "PreferredName" ? ChatPersonalFact.Parse("我希望你叫我" + entry.Text) : ChatPersonalFact.ParseStored(entry.Text);
        if (fact == null)
        {
            var source = ChatPersonalFact.Parse(entry.Evidence);
            if (source != null && entry.Text.Contains(source.Subject)) fact = source;
        }
        return change.Replaces(fact);
    }

    private static bool ActiveRevisionReplaces(ChatLearnedProfileEntry active, ChatLearnedProfileEntry candidate)
    {
        var change = EntryRevision(active);
        return change != null && change.Current.Value == active.Text && Replaces(change, candidate);
    }

    private static bool ReplacedByActive(ChatLearnedProfileEntry candidate, IEnumerable<ChatLearnedProfileEntry> entries)
    {
        return entries.Any(entry => entry.Active && entry.Id != candidate.Id && ActiveRevisionReplaces(entry, candidate));
    }

    private static bool Verified(ChatLearnedProfileEntry revision, ChatLearnedProfileEntry old)
    {
        return revision.RevisionTargets != null && revision.RevisionTargets.Any(target => target.Matches(old.Id, old.Text, old.ObservedUtc));
    }

    internal static ChatFactRevision EntryRevision(ChatLearnedProfileEntry entry)
    {
        return ChatFactRevision.Parse(entry.Evidence) ?? (entry.ManualBefore != null || entry.RevisionTargets != null && entry.RevisionTargets.Count > 0 ? ChatFactRevision.DirectConflict(entry.Evidence) : null);
    }

    internal bool ConflictsWithMessage(ChatUserProfile manual, string message)
    {
        return ChatFactRevision.StatedFacts(message).Where(change => ValidField(change.Current.Field)).Any(change =>
            Entries.Any(entry => entry.Active && Replaces(change, entry)) || MaskManual(Value(manual, change.Current.Field), change, change.Current.Field) != Value(manual, change.Current.Field));
    }

    internal bool HasPendingRevision(string characterId, string conversationId, string turnId)
    {
        return Entries.Any(entry => !entry.Resolved && entry.CharacterId == characterId && entry.ConversationId == conversationId && entry.TurnId == turnId && EntryRevision(entry) != null);
    }

    private static ChatLearnedProfileEntry Retire(ChatLearnedProfileEntry entry, string newer)
    {
        var copy = Copy(entry); copy.Active = false; copy.Resolved = true; copy.SupersededBy = entry.Active ? newer : null;
        return copy;
    }

    private static string MaskManual(string value, ChatFactRevision change, string field)
    {
        if (string.IsNullOrWhiteSpace(value) || change.Current.Field != field) return value;
        if (field == "PreferredName") return value.Trim() == change.Current.Value ? value : "";
        return string.Join("\n", value.Split('\n').Where(line =>
        {
            string text = line.Trim();
            if (change.Replaces(ChatPersonalFact.ParseStored(text))) return false;
            if (change.Previous != null && ((field == "Interests" || field == "Habits" || field == "Communication") && text == change.Previous.Subject ||
                field == "Background" && change.Previous.Evidence == change.Previous.Subject + text)) return false;
            return true;
        }));
    }

    internal bool IsSuspended(ChatLearnedProfileEntry entry, string characterId, string conversationId)
    {
        return entry.Active && Entries.Any(item => !item.Resolved && item.CharacterId == characterId && item.ConversationId == conversationId && Verified(item, entry));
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
        if (confirm && entry.Active && text != entry.Text) replacement.ObservedUtc = DateTimeOffset.UtcNow.ToString("o");
        replacement.Active = confirm;
        replacement.Resolved = true;
        if (confirm)
        {
            var change = EntryRevision(entry);
            if (ReplacedByActive(entry, Entries) && (change == null || Entries.Any(item => item.Active && item.Id != entry.Id && ActiveRevisionReplaces(item, entry) &&
                !ChatFactRevision.Newer(entry.ObservedUtc, item.ObservedUtc, false, entry.TurnId, item.TurnId, false, null))))
                throw new ChatException("这项画像已有生效的较新更正，请检查当前版本，必要时恢复旧版。");
            if (change != null && text == change.Current.Value)
            {
                var affected = Entries.Where(item => item.Active && item.Id != entry.Id && Replaces(change, item)).ToList();
                if (affected.Any(item => !Verified(entry, item) && !ChatFactRevision.Newer(entry.ObservedUtc, item.ObservedUtc, false, entry.TurnId, item.TurnId, false, null) && !string.IsNullOrEmpty(item.ObservedUtc)))
                    throw new ChatException("这条更正可能早于当前画像，请核对最新资料后再修改或恢复旧版。");
                string manualValue = Value(manual, entry.Field);
                replacement.ManualBefore = MaskManual(manualValue, change, entry.Field) != manualValue ? manualValue : null;
                replacement.Automatic = false;
                var changed = Entries.Select(item => item.Id == id ? replacement : affected.Contains(item) ? Retire(item, id) : item).ToList();
                var effectiveChange = Effective(manual, changed, null, null, null, id);
                if (!TryMerge(effectiveChange, replacement, false)) throw new ChatException("更正与现有画像冲突或达到长度上限，请先核对手填资料。");
                for (int i = 0; i < changed.Count; i++)
                    if (!changed[i].Resolved && Replaces(change, changed[i]) && ChatFactRevision.Newer(entry.ObservedUtc, changed[i].ObservedUtc, false, entry.TurnId, changed[i].TurnId, false, null)) changed[i] = Retire(changed[i], id);
                Save(changed);
                return;
            }
            var effective = Effective(manual, Entries, null, null, null, id);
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
            if (entries[i].Resolved || EntryRevision(entries[i]) != null || ReplacedByActive(entries[i], entries) || !edited.TryGetValue(entries[i].Id, out text)) continue;
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > ChatUserProfile.FieldLimit) continue;
            var entry = Copy(entries[i]); entry.Text = text;
            if (!TryMerge(effective, entry, false)) continue;
            entry.Active = entry.Resolved = true; entries[i] = entry; count++;
        }
        if (count > 0) Save(entries);
        return count;
    }

    internal void RestoreVersion(string id, ChatUserProfile manual)
    {
        var entry = Entries.FirstOrDefault(item => item.Id == id && !item.Active && item.SupersededBy != null);
        if (entry == null) throw new ChatException("找不到可恢复的画像旧版本。");
        var entries = new List<ChatLearnedProfileEntry>(Entries);
        var chain = new HashSet<string>();
        string nextId = entry.SupersededBy;
        while (nextId != null && chain.Add(nextId))
        {
            var next = entries.FirstOrDefault(item => item.Id == nextId);
            if (next == null) break;
            if (next.Active) { entries[entries.IndexOf(next)] = Retire(next, id); break; }
            nextId = next.SupersededBy;
        }
        var restored = Copy(entry); restored.Active = restored.Resolved = true; restored.SupersededBy = null; restored.ObservedUtc = DateTimeOffset.UtcNow.ToString("o");
        entries[entries.IndexOf(entry)] = restored;
        var effective = Effective(manual, entries, null, null, null, id);
        if (!TryMerge(effective, restored, false)) throw new ChatException("旧版与现有手填画像冲突，请先核对现有资料。");
        Save(entries);
    }

    private static bool TryMerge(ChatUserProfile profile, ChatLearnedProfileEntry entry, bool automatic)
    {
        string current = Value(profile, entry.Field);
        if (current.Split('\n').Any(line => line.Trim() == entry.Text)) return true;
        if (entry.Field == "PreferredName" && current.Length > 0) return false;
        var fact = ChatPersonalFact.ParseStored(entry.Text);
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
            case "Habits": return profile.Habits ?? "";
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
            case "Habits": profile.Habits = value; break;
        }
    }

    private static ChatLearnedProfileEntry Copy(ChatLearnedProfileEntry item)
    {
        return new ChatLearnedProfileEntry { Id = item.Id, Field = item.Field, Text = item.Text, Evidence = item.Evidence,
            CharacterId = item.CharacterId, ConversationId = item.ConversationId, TurnId = item.TurnId,
            ObservedUtc = item.ObservedUtc, RevisionTargets = item.RevisionTargets, ManualBefore = item.ManualBefore, SupersededBy = item.SupersededBy,
            Resolved = item.Resolved, Active = item.Active, Automatic = item.Automatic };
    }

    private void Save(List<ChatLearnedProfileEntry> entries)
    {
        storage.Write(FileName, ChatStorage.Json().Serialize(entries));
        Entries = entries.AsReadOnly();
    }
}
