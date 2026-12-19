using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class ChatMemoryNote
{
    public string Id { get; set; }
    public string Text { get; set; }
    public List<string> ConversationIds { get; set; }
    public bool RetrieveWhenRelevant { get; set; }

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
        updated[index] = new ChatMemoryNote { Id = note.Id, Text = note.Text, ConversationIds = ids, RetrieveWhenRelevant = note.RetrieveWhenRelevant };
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
            RetrieveWhenRelevant = previous.RetrieveWhenRelevant };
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

    internal IList<string> ForRequest(string conversationId, string query)
    {
        var allowed = Notes.Where(note => note.IsEnabled(conversationId)).ToList();
        var selected = allowed.Where(note => !note.RetrieveWhenRelevant).Select(note => note.Text).ToList();
        var relevant = allowed.Where(note => note.RetrieveWhenRelevant)
            .Select(note => new { Note = note, Score = Relevance(note.Text, query) })
            .Where(item => item.Score > 0).OrderByDescending(item => item.Score);
        foreach (var item in relevant)
        {
            selected.Add(item.Note.Text);
            if (ChatStorage.Json().Serialize(selected).Length > ContextBudget) selected.RemoveAt(selected.Count - 1);
        }
        return selected;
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
            if (updated.Any(candidate => candidate.ConversationId == conversationId && candidate.Text == text) || Notes.Any(note => note.Text == text)) continue;
            updated.Add(new ChatMemoryCandidate { Id = Guid.NewGuid().ToString("N"), Text = text, ConversationId = conversationId,
                TurnId = batch.Turns[batch.Keys.IndexOf(item.Key)].Id ?? item.Key });
        }
        if (updated.Count != Candidates.Count) SaveCandidates(updated);
    }

    // Initial local extractor. Only explicit first-person preferences or requests to remember become candidates.
    internal void CollectCandidates(string conversationId, IEnumerable<ChatTurn> turns)
    {
        var updated = new List<ChatMemoryCandidate>(Candidates);
        foreach (var turn in turns)
        {
            if (turn == null || !turn.IncludedInModelHistory || turn.IsOpening || string.IsNullOrWhiteSpace(turn.User)) continue;
            foreach (string sentence in turn.User.Split(new[] { '。', '！', '？', '\n', '!', '?' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string text = sentence.Trim();
                if (text.Length == 0 || text.Length > TextLimit || !new[] { "记住", "请记住", "我喜欢", "我不喜欢", "我习惯", "我的偏好是", "我希望你叫我" }.Any(prefix => text.StartsWith(prefix, StringComparison.Ordinal))) continue;
                if (updated.Any(item => item.ConversationId == conversationId && item.Text == text) || Notes.Any(note => note.Text == text)) continue;
                updated.Add(new ChatMemoryCandidate { Id = Guid.NewGuid().ToString("N"), Text = text, ConversationId = conversationId, TurnId = turn.Id });
            }
        }
        if (updated.Count != Candidates.Count) SaveCandidates(updated);
    }

    internal void ResolveCandidate(string id, string text, bool confirm)
    {
        var candidate = Candidates.SingleOrDefault(item => item.Id == id);
        if (candidate == null || candidate.Resolved) return;
        if (confirm)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > TextLimit) throw new ChatException("请填写有效的记忆内容。");
            if (!Notes.Any(note => note.Id == id))
            {
                var updated = new List<ChatMemoryNote>(Notes) { new ChatMemoryNote { Id = id, Text = text,
                    ConversationIds = new List<string> { candidate.ConversationId }, RetrieveWhenRelevant = true } };
                Save(updated);
            }
        }
        var candidates = Candidates.Select(item => item.Id == id ? new ChatMemoryCandidate { Id = item.Id, Text = item.Text,
            ConversationId = item.ConversationId, TurnId = item.TurnId, Resolved = true } : item).ToList();
        SaveCandidates(candidates);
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
