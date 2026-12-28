using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class ChatKnowledgePackage
{
    public int Version { get; set; }
    public string CharacterId { get; set; }
    public ChatUserProfile Profile { get; set; }
    public string Persona { get; set; }
    public List<ChatMemoryNote> Memories { get; set; }
}

internal static class ChatKnowledgeTransfer
{
    internal static void Export(string path, string characterId, ChatUserProfile profile, string persona, IEnumerable<ChatMemoryNote> memories)
    {
        path = Path.GetFullPath(path);
        var package = new ChatKnowledgePackage { Version = 1, CharacterId = characterId, Profile = profile, Persona = persona,
            Memories = memories.Where(note => !note.IsRetiredEverywhere).Select(note => new ChatMemoryNote { Id = note.Id, Text = note.Text, RetrieveWhenRelevant = note.RetrieveWhenRelevant,
                ConversationIds = new List<string>() }).ToList() };
        string json = ChatStorage.Json().Serialize(package);
        if (package.Memories.Count > 5000 || System.Text.Encoding.UTF8.GetByteCount(json) > 4 * 1024 * 1024)
            throw new ChatException("资料包超过条目或容量上限。");
        new ChatStorage(Path.GetDirectoryName(path)).Write(Path.GetFileName(path), json);
    }

    internal static ChatKnowledgePackage Read(string path, string characterId)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new ChatException("资料包超过 4 MB 上限。");
        ChatKnowledgePackage package;
        try { package = ChatStorage.Json().Deserialize<ChatKnowledgePackage>(File.ReadAllText(path)); }
        catch (ArgumentException) { throw new ChatException("无法读取聊天资料包。"); }
        catch (InvalidOperationException) { throw new ChatException("无法读取聊天资料包。"); }
        if (package == null || package.Version != 1 || package.CharacterId != characterId || package.Profile == null || package.Memories == null ||
            package.Memories.Count > 5000 || (package.Persona ?? "").Length > ChatSettings.PersonaLimit ||
            package.Memories.Any(note => note == null || !ChatBackupArchive.IsId(note.Id) || string.IsNullOrWhiteSpace(note.Text) || note.Text.Length > ChatMemoryLibrary.TextLimit))
            throw new ChatException("资料包格式有误或属于其他角色。");
        package.Profile = package.Profile.Normalize();
        return package;
    }
}
