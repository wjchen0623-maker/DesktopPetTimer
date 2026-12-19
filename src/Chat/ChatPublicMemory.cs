using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed class ChatPublicMemoryEntry
{
    public string Id { get; set; }
    public string Text { get; set; }
    public bool AllRoles { get; set; }
    public List<string> RoleIds { get; set; }
    public string SourceCharacterId { get; set; }
    public string SourceConversationId { get; set; }
    public string SourceMemoryId { get; set; }
    public string UpdatedUtc { get; set; }

    internal bool Allows(string role) { return AllRoles || RoleIds != null && RoleIds.Contains(role, StringComparer.Ordinal); }
    internal string AccessKey { get { return ChatBackupArchive.DerivedId("public-memory\n" + Id + "\n" + Text); } }
}

// A distinct, deliberately published library shared by all role sessions on this installation.
internal sealed class ChatPublicMemoryLibrary
{
    internal const string FileName = "public-memory.json";
    private readonly ChatStorage storage;
    private string snapshot;
    private IList<ChatPublicMemoryEntry> entries = new List<ChatPublicMemoryEntry>().AsReadOnly();
    private readonly Dictionary<string, IList<ChatMemoryNote>> projections = new Dictionary<string, IList<ChatMemoryNote>>();
    internal string Notice { get; private set; }

    internal ChatPublicMemoryLibrary(ChatStorage storage) { this.storage = storage; }

    private List<ChatPublicMemoryEntry> Read()
    {
        var list = storage.Read<List<ChatPublicMemoryEntry>>(FileName, true) ?? new List<ChatPublicMemoryEntry>();
        if (list.Count > 5000 || list.Any(item => item == null || !ChatBackupArchive.IsId(item.Id) || string.IsNullOrWhiteSpace(item.Text) ||
            item.Text.Length > ChatMemoryLibrary.TextLimit || item.RoleIds == null || item.RoleIds.Any(id => !ValidRole(id))) ||
            list.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != list.Count)
            throw new ChatException("公共记忆文件格式有误，已暂停调用，请检查本机数据。");
        return list;
    }

    private static bool ValidRole(string id) { return id != null && Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]{0,63}\z"); }

    internal IList<ChatPublicMemoryEntry> Reload()
    {
        try
        {
            var loaded = Read();
            string current = ChatStorage.Json().Serialize(loaded);
            if (current != snapshot)
            {
                snapshot = current; entries = loaded.AsReadOnly(); projections.Clear();
            }
            Notice = null;
        }
        catch (ChatException error)
        {
            Notice = error.Message; entries = new List<ChatPublicMemoryEntry>().AsReadOnly(); snapshot = null; projections.Clear();
        }
        return entries;
    }

    internal IList<ChatMemoryNote> ForRole(string role, bool enabled)
    {
        if (!enabled) return EmptyNotes;
        Reload();
        IList<ChatMemoryNote> result;
        if (!projections.TryGetValue(role, out result))
        {
            result = entries.Where(item => item.Allows(role)).Select(item => new ChatMemoryNote {
                Id = "public:" + item.Id, Text = item.Text, RetrieveWhenRelevant = true,
                SourceObservedUtc = item.UpdatedUtc, PublicMemoryKey = item.AccessKey,
                ConversationIds = new List<string>()
            }).ToList().AsReadOnly();
            projections[role] = result;
        }
        return result;
    }

    private static readonly IList<ChatMemoryNote> EmptyNotes = new List<ChatMemoryNote>().AsReadOnly();

    internal string Save(string id, string text, bool allRoles, IEnumerable<string> roles,
        string sourceRole = null, string sourceConversation = null, string sourceMemory = null)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || text.Length > ChatMemoryLibrary.TextLimit) throw new ChatException("公共记忆需要填写，最多400字。");
        var ids = (roles ?? Enumerable.Empty<string>()).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Any(role => !ValidRole(role))) throw new ChatException("公共记忆的角色授权无效。");
        using (storage.OpenPublicMemoryLock())
        {
            var list = Read();
            var old = id == null ? null : list.FirstOrDefault(item => item.Id == id);
            if (id != null && old == null) throw new ChatException("该公共记忆已被其他窗口删除，请刷新后再编辑。");
            if (old == null && list.Count >= 5000) throw new ChatException("公共记忆条目已达到5000条上限。");
            if (id == null && list.Any(item => string.Equals(item.Text, text, StringComparison.Ordinal)))
                throw new ChatException("公共记忆中已有相同内容，请编辑现有条目的角色权限。");
            if (list.Any(item => item.Id != id && string.Equals(item.Text, text, StringComparison.Ordinal)))
                throw new ChatException("公共记忆中已有相同内容。");
            var fact = ChatMemoryLibrary.ScopedFact(text);
            if (fact != null && (allRoles || ids.Count > 0) && list.Any(item => item.Id != id &&
                (item.AllRoles || item.RoleIds.Count > 0) && (allRoles || item.AllRoles || ids.Any(item.RoleIds.Contains)) &&
                ChatPersonalFact.Conflicts(fact, ChatMemoryLibrary.ScopedFact(item.Text))))
                throw new ChatException("公共记忆在重叠的角色权限中存在冲突，请先修改或暂停旧条目。");
            var entry = new ChatPublicMemoryEntry { Id = id ?? Guid.NewGuid().ToString("N"), Text = text,
                AllRoles = allRoles, RoleIds = ids, UpdatedUtc = DateTimeOffset.UtcNow.ToString("o"),
                SourceCharacterId = old == null ? sourceRole : old.SourceCharacterId,
                SourceConversationId = old == null ? sourceConversation : old.SourceConversationId,
                SourceMemoryId = old == null ? sourceMemory : old.SourceMemoryId };
            if (old == null) list.Add(entry); else list[list.IndexOf(old)] = entry;
            storage.Write(FileName, ChatStorage.Json().Serialize(list));
            return entry.Id;
        }
    }

    internal void Remove(string id)
    {
        using (storage.OpenPublicMemoryLock())
        {
            var list = Read();
            if (list.RemoveAll(item => item.Id == id) > 0) storage.Write(FileName, ChatStorage.Json().Serialize(list));
        }
    }
}
