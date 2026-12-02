using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class ChatMemoryNote
{
    public string Id { get; set; }
    public string Text { get; set; }
    public List<string> ConversationIds { get; set; }

    internal bool IsEnabled(string conversationId)
    {
        return ConversationIds != null && ConversationIds.Contains(conversationId, StringComparer.OrdinalIgnoreCase);
    }
}

internal sealed class ChatMemoryLibrary
{
    internal const int TextLimit = 400;
    internal const int ContextBudget = 1800;
    private readonly ChatStorage storage;
    internal IList<ChatMemoryNote> Notes { get; private set; }

    internal ChatMemoryLibrary(ChatStorage storage)
    {
        this.storage = storage;
        Notes = storage.LoadMemory().AsReadOnly();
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
        updated[index] = new ChatMemoryNote { Id = note.Id, Text = note.Text, ConversationIds = ids };
        if (enabled) ValidateBudget(updated, conversationId);
        Save(updated);
    }

    internal void Remove(string noteId)
    {
        Save(Notes.Where(note => note.Id != noteId).ToList());
    }

    internal IList<string> ForConversation(string conversationId) { return ForConversation(Notes, conversationId); }

    private static List<string> ForConversation(IEnumerable<ChatMemoryNote> notes, string conversationId)
    {
        return notes.Where(note => note.IsEnabled(conversationId)).Select(note => note.Text).ToList();
    }

    private static void ValidateBudget(List<ChatMemoryNote> notes, string conversationId)
    {
        if (ChatStorage.Json().Serialize(ForConversation(notes, conversationId)).Length > ContextBudget)
            throw new ChatException("当前对话的记忆内容超过上限，请减少勾选或添加较短的条目。");
    }

    private void Save(List<ChatMemoryNote> notes)
    {
        storage.SaveMemory(notes);
        Notes = notes.AsReadOnly();
    }
}
