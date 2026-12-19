using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class ChatMemoryNote
{
    public string Id { get; set; }
    public string Text { get; set; }
    public List<string> ConversationIds { get; set; }
    public bool RetrieveWhenRelevant { get; set; }
    public bool Automatic { get; set; }
    public string SourceConversationId { get; set; }
    public string SourceTurnId { get; set; }
    public string SourceEvidence { get; set; }

    internal bool IsEnabled(string conversationId)
    {
        return ConversationIds != null && ConversationIds.Contains(conversationId, StringComparer.OrdinalIgnoreCase);
    }
}

internal sealed class ChatMemoryCandidate
{
    public string Id { get; set; }
    public string Text { get; set; }
    public string ConversationId { get; set; }
    public string TurnId { get; set; }
    public string Evidence { get; set; }
    public bool Resolved { get; set; }
}

internal sealed class ChatMemoryLibrary
{
    internal const int TextLimit = 400;
    internal const int ContextBudget = 1800;
    private readonly ChatStorage storage;
    internal IList<ChatMemoryNote> Notes { get; private set; }
    internal IList<ChatMemoryCandidate> Candidates { get; private set; }

    internal ChatMemoryLibrary(ChatStorage storage)
    {
        this.storage = storage;
        Notes = storage.LoadMemory().AsReadOnly();
        Candidates = storage.LoadMemoryCandidates().AsReadOnly();
    }

    internal void Add(string text, string conversationId = null)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || text.Length > TextLimit)
            throw new ChatException("请填写一条记忆，最多 " + TextLimit + " 字。");
        var ids = new List<string>();
        if (conversationId != null) ids.Add(conversationId);
        var updated = new List<ChatMemoryNote>(Notes)
        {
            new ChatMemoryNote { Id = Guid.NewGuid().ToString("N"), Text = text, ConversationIds = ids }
        };
        if (conversationId != null) ValidateBudget(updated, conversationId);
        Save(updated);
    }

    internal void SetEnabled(string noteId, string conversationId, bool enabled)
    {
        var updated = new List<ChatMemoryNote>(Notes);
        int index = updated.FindIndex(item => item.Id == noteId);
        if (index < 0) throw new ChatException("找不到这条记忆。");
        var note = updated[index];
        if (note.IsEnabled(conversationId) == enabled) return;
        var ids = new List<string>(note.ConversationIds ?? new List<string>());
        if (enabled) ids.Add(conversationId);
        else ids.RemoveAll(id => string.Equals(id, conversationId, StringComparison.OrdinalIgnoreCase));
        updated[index] = new ChatMemoryNote { Id = note.Id, Text = note.Text, ConversationIds = ids, RetrieveWhenRelevant = note.RetrieveWhenRelevant,
            Automatic = note.Automatic, SourceConversationId = note.SourceConversationId, SourceTurnId = note.SourceTurnId, SourceEvidence = note.SourceEvidence };
        if (enabled) ValidateBudget(updated, conversationId);
        Save(updated);
    }

    internal void Remove(string noteId)
    {
        Save(Notes.Where(note => note.Id != noteId).ToList());
    }

    internal void Update(string noteId, string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || text.Length > TextLimit) throw new ChatException("请填写有效的记忆内容。");
        var updated = new List<ChatMemoryNote>(Notes);
        int index = updated.FindIndex(note => note.Id == noteId);
        if (index < 0) throw new ChatException("找不到这条记忆。");
        var previous = updated[index];
        updated[index] = new ChatMemoryNote { Id = previous.Id, Text = text, ConversationIds = previous.ConversationIds,
            RetrieveWhenRelevant = previous.RetrieveWhenRelevant, SourceConversationId = previous.SourceConversationId,
            SourceTurnId = previous.SourceTurnId, SourceEvidence = previous.SourceEvidence };
        foreach (string conversation in previous.ConversationIds ?? new List<string>()) ValidateBudget(updated, conversation);
        Save(updated);
    }

    internal int ImportConfirmed(IEnumerable<ChatMemoryNote> incoming)
    {
        var updated = new List<ChatMemoryNote>(Notes);
        foreach (var note in incoming)
        {
            if (updated.Any(existing => existing.Text == note.Text)) continue;
            string id = note.Id;
            if (updated.Any(existing => existing.Id == id)) id = ChatBackupArchive.DerivedId("memory\n" + note.Id + "\n" + note.Text);
            if (updated.Any(existing => existing.Id == id)) continue;
            updated.Add(new ChatMemoryNote { Id = id, Text = note.Text, RetrieveWhenRelevant = note.RetrieveWhenRelevant, ConversationIds = new List<string>() });
        }
        int count = updated.Count - Notes.Count;
        if (count != 0) Save(updated);
        return count;
    }

    internal IList<string> ForConversation(string conversationId) { return ForConversation(Notes, conversationId); }

    internal IList<string> ForRequest(string conversationId, string query, bool allowBroadRecall = true)
    {
        var allowed = Notes.Where(note => note.IsEnabled(conversationId)).ToList();
        var selected = allowed.Where(note => !note.RetrieveWhenRelevant).Select(note => note.Text).ToList();
        bool broadRecall = allowBroadRecall && IsPersonalRecall(query);
        var relevant = allowed.Where(note => note.RetrieveWhenRelevant)
            .Select(note => new { Note = note, Score = Relevance(note.Text, query) })
            .Where(item => item.Score > 0 || broadRecall).OrderByDescending(item => item.Score);
        foreach (var item in relevant)
        {
            selected.Add(item.Note.Text);
            if (ChatStorage.Json().Serialize(selected).Length > ContextBudget) selected.RemoveAt(selected.Count - 1);
        }
        return selected;
    }

    private static bool IsPersonalRecall(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return false;
        if (query.Contains("我"))
        {
            bool recall = new[] { "记得", "记不记得", "记没记", "回忆", "想起", "了解", "知道", "印象", "说过", "提过", "告诉过" }.Any(query.Contains);
            bool personal = new[] { "喜好", "偏好", "兴趣", "爱好", "习惯", "个人", "关于我", "对我的", "我的信息", "我的事情", "我以前", "我之前", "我曾经", "我说过", "我提过", "我告诉", "我跟你", "我喜欢", "我不喜欢", "我叫什么", "我是谁", "我们聊过", "记得我吗", "记不记得我" }.Any(query.Contains);
            return recall && personal;
        }
        string english = query.ToLowerInvariant();
        return new[] { "remember", "recall", "know", "learned" }.Any(english.Contains) &&
            new[] { "about me", "my preferences", "my interests", "my hobbies", "my habits", "i told you" }.Any(english.Contains);
    }

    private static int Relevance(string text, string query)
    {
        query = query ?? "";
        var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index + 1 < query.Length; index++)
            if (char.IsLetterOrDigit(query[index]) && char.IsLetterOrDigit(query[index + 1])) keywords.Add(query.Substring(index, 2));
        return keywords.Count(keyword => text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    internal void AddAnalysisCandidates(string conversationId, ChatMemoryAnalysisBatch batch, ChatMemoryAnalysisReply result)
    {
        var updated = new List<ChatMemoryCandidate>(Candidates);
        foreach (var item in result.Candidates)
        {
            string text = item.Text.Trim();
            var turn = batch.Turns[batch.Keys.IndexOf(item.Key)];
            if (!string.IsNullOrWhiteSpace(item.Evidence) && ((turn.User ?? "").IndexOf(item.Evidence, StringComparison.Ordinal) < 0 || item.Evidence.Length > TextLimit)) continue;
            string evidence = string.IsNullOrWhiteSpace(item.Evidence) ? null : item.Evidence.Trim();
            if (updated.Any(candidate => candidate.ConversationId == conversationId && (candidate.Text == text ||
                evidence != null && candidate.TurnId == (turn.Id ?? item.Key) && ChatPersonalFact.SameEvidence(candidate.Evidence, evidence))) || Notes.Any(note => note.Text == text && note.IsEnabled(conversationId))) continue;
            updated.Add(new ChatMemoryCandidate { Id = Guid.NewGuid().ToString("N"), Text = text, ConversationId = conversationId,
                TurnId = turn.Id ?? item.Key, Evidence = evidence });
        }
        if (updated.Count != Candidates.Count) SaveCandidates(updated);
    }

    // Initial local extractor. Only explicit first-person preferences or requests to remember become candidates.
    internal void CollectCandidates(string conversationId, IEnumerable<ChatTurn> turns, bool autoSave = false)
    {
        var updated = new List<ChatMemoryCandidate>(Candidates);
        var direct = new List<ChatMemoryCandidate>();
        bool evidenceChanged = false;
        foreach (var turn in turns)
        {
            if (turn == null || !turn.IncludedInModelHistory || turn.IsOpening || string.IsNullOrWhiteSpace(turn.User)) continue;
            foreach (string sentence in ChatPersonalFact.Sentences(turn.User))
            {
                string text = ChatPersonalFact.Clean(sentence);
                if (text.Length == 0 || text.Length > TextLimit || !ChatPersonalFact.PotentialMemory(text)) continue;
                var fact = ChatPersonalFact.Parse(sentence);
                var candidate = updated.FirstOrDefault(item => item.ConversationId == conversationId && (item.Text == text ||
                    ChatPersonalFact.Equivalent(fact, ChatPersonalFact.Parse(item.Evidence ?? item.Text))));
                if (candidate == null && !Notes.Any(note => note.IsEnabled(conversationId) && (note.Text == text || ChatPersonalFact.Equivalent(fact, ChatPersonalFact.ParseStored(note.Text)))))
                {
                    candidate = new ChatMemoryCandidate { Id = Guid.NewGuid().ToString("N"), Text = text, ConversationId = conversationId,
                        TurnId = turn.Id, Evidence = sentence };
                    updated.Add(candidate);
                }
                if (candidate != null && !candidate.Resolved && candidate.TurnId == turn.Id && fact != null)
                {
                    if (string.IsNullOrWhiteSpace(candidate.Evidence))
                    {
                        var replacement = new ChatMemoryCandidate { Id = candidate.Id, Text = candidate.Text, ConversationId = candidate.ConversationId,
                            TurnId = candidate.TurnId, Evidence = sentence };
                        updated[updated.IndexOf(candidate)] = replacement; candidate = replacement; evidenceChanged = true;
                    }
                    direct.Add(candidate);
                }
            }
        }
        if (updated.Count != Candidates.Count || evidenceChanged) SaveCandidates(updated);
        if (autoSave) SaveAutomatic(direct);
    }

    internal bool HasConflict(ChatMemoryCandidate candidate)
    {
        return Conflicts(candidate, Notes) || ConflictingPending(candidate);
    }

    private bool ConflictingPending(ChatMemoryCandidate candidate)
    {
        var fact = ChatPersonalFact.Parse(candidate.Evidence ?? candidate.Text);
        return fact != null && Candidates.Any(item => !item.Resolved && item.Id != candidate.Id && item.ConversationId == candidate.ConversationId &&
            ChatPersonalFact.Conflicts(fact, ChatPersonalFact.Parse(item.Evidence ?? item.Text)));
    }

    private static bool Conflicts(ChatMemoryCandidate candidate, IEnumerable<ChatMemoryNote> notes)
    {
        var fact = ChatPersonalFact.Parse(candidate.Evidence ?? candidate.Text);
        return fact != null && notes.Any(note => note.IsEnabled(candidate.ConversationId) && ChatPersonalFact.Conflicts(fact,
            ChatPersonalFact.ParseStored(note.Text)));
    }

    private void SaveAutomatic(IEnumerable<ChatMemoryCandidate> direct)
    {
        var notes = new List<ChatMemoryNote>(Notes);
        var resolved = new HashSet<string>();
        foreach (var candidate in direct)
        {
            if (resolved.Contains(candidate.Id) || Conflicts(candidate, notes) || ConflictingPending(candidate)) continue;
            var fact = ChatPersonalFact.Parse(candidate.Evidence ?? candidate.Text);
            var existing = notes.FirstOrDefault(note => note.Id == candidate.Id || note.Text == candidate.Text || ChatPersonalFact.Equivalent(fact, ChatPersonalFact.ParseStored(note.Text)));
            if (existing == null)
                notes.Add(new ChatMemoryNote { Id = candidate.Id, Text = candidate.Text, ConversationIds = new List<string> { candidate.ConversationId },
                    RetrieveWhenRelevant = true, Automatic = true, SourceConversationId = candidate.ConversationId,
                    SourceTurnId = candidate.TurnId, SourceEvidence = candidate.Evidence });
            else if (!existing.IsEnabled(candidate.ConversationId))
            {
                // A direct statement in this conversation may authorize the existing note here, not by inheritance.
                var replacement = new ChatMemoryNote { Id = existing.Id, Text = existing.Text, RetrieveWhenRelevant = existing.RetrieveWhenRelevant,
                    ConversationIds = (existing.ConversationIds ?? new List<string>()).Concat(new[] { candidate.ConversationId }).ToList(), Automatic = existing.Automatic,
                    SourceConversationId = existing.SourceConversationId, SourceTurnId = existing.SourceTurnId, SourceEvidence = existing.SourceEvidence };
                int index = notes.IndexOf(existing); notes[index] = replacement;
                try { ValidateBudget(notes, candidate.ConversationId); }
                catch (ChatException) { notes[index] = existing; continue; }
            }
            resolved.Add(candidate.Id);
        }
        if (resolved.Count == 0) return;
        if (!notes.SequenceEqual(Notes)) Save(notes);
        SaveCandidates(Candidates.Select(item => resolved.Contains(item.Id) ? Resolved(item) : item).ToList());
    }

    internal void ResolveCandidate(string id, string text, bool confirm)
    {
        var candidate = Candidates.SingleOrDefault(item => item.Id == id);
        if (candidate == null || candidate.Resolved) return;
        if (confirm)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > TextLimit) throw new ChatException("请填写有效的记忆内容。");
            if (!Notes.Any(note => note.Id == id || note.Text == text && note.IsEnabled(candidate.ConversationId)))
            {
                var fact = ChatPersonalFact.ParseStored(text);
                var conflicting = Notes.Where(note => note.IsEnabled(candidate.ConversationId) && ChatPersonalFact.Conflicts(fact, ChatPersonalFact.ParseStored(note.Text))).ToList();
                if (conflicting.Any(note => !note.Automatic)) throw new ChatException("与本会话的一条已确认记忆冲突，请先修改或取消勾选旧记忆。");
                var updated = Notes.Select(note => conflicting.Contains(note) ? new ChatMemoryNote { Id = note.Id, Text = note.Text, Automatic = note.Automatic,
                    ConversationIds = note.ConversationIds.Where(value => value != candidate.ConversationId).ToList(), RetrieveWhenRelevant = note.RetrieveWhenRelevant,
                    SourceConversationId = note.SourceConversationId, SourceTurnId = note.SourceTurnId, SourceEvidence = note.SourceEvidence } : note).ToList();
                updated.Add(new ChatMemoryNote { Id = id, Text = text,
                    ConversationIds = new List<string> { candidate.ConversationId }, RetrieveWhenRelevant = true,
                    SourceConversationId = candidate.ConversationId, SourceTurnId = candidate.TurnId, SourceEvidence = candidate.Evidence });
                Save(updated);
            }
        }
        var candidates = Candidates.Select(item => item.Id == id ? Resolved(item) : item).ToList();
        SaveCandidates(candidates);
    }

    internal int ConfirmNonConflicting(string conversationId, IDictionary<string, string> edited)
    {
        var notes = new List<ChatMemoryNote>(Notes);
        var resolved = new HashSet<string>();
        foreach (var candidate in Candidates.Where(item => !item.Resolved && item.ConversationId == conversationId))
        {
            string text;
            if (!edited.TryGetValue(candidate.Id, out text)) continue;
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > TextLimit || Conflicts(candidate, notes) || ConflictingPending(candidate) ||
                notes.Any(note => note.IsEnabled(conversationId) && ChatPersonalFact.Conflicts(ChatPersonalFact.ParseStored(text), ChatPersonalFact.ParseStored(note.Text)))) continue;
            if (!notes.Any(note => note.Id == candidate.Id || note.Text == text && note.IsEnabled(conversationId)))
                notes.Add(new ChatMemoryNote { Id = candidate.Id, Text = text, RetrieveWhenRelevant = true, ConversationIds = new List<string> { conversationId },
                    SourceConversationId = conversationId, SourceTurnId = candidate.TurnId, SourceEvidence = candidate.Evidence });
            resolved.Add(candidate.Id);
        }
        if (notes.Count != Notes.Count) Save(notes);
        if (resolved.Count > 0) SaveCandidates(Candidates.Select(item => resolved.Contains(item.Id) ? Resolved(item) : item).ToList());
        return resolved.Count;
    }

    private static ChatMemoryCandidate Resolved(ChatMemoryCandidate item)
    {
        return new ChatMemoryCandidate { Id = item.Id, Text = item.Text, ConversationId = item.ConversationId, TurnId = item.TurnId, Evidence = item.Evidence, Resolved = true };
    }

    private void SaveCandidates(List<ChatMemoryCandidate> candidates)
    {
        storage.SaveMemoryCandidates(candidates);
        Candidates = candidates.AsReadOnly();
    }

    private static List<string> ForConversation(IEnumerable<ChatMemoryNote> notes, string conversationId)
    {
        return notes.Where(note => note.IsEnabled(conversationId)).Select(note => note.Text).ToList();
    }

    private static void ValidateBudget(List<ChatMemoryNote> notes, string conversationId)
    {
        if (ChatStorage.Json().Serialize(ForConversation(notes.Where(note => !note.RetrieveWhenRelevant), conversationId)).Length > ContextBudget)
            throw new ChatException("当前对话的记忆内容超过上限，请减少勾选或添加较短的条目。");
    }

    private void Save(List<ChatMemoryNote> notes)
    {
        storage.SaveMemory(notes);
        Notes = notes.AsReadOnly();
    }
}
