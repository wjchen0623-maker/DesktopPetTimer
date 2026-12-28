using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class ChatKnowledgeSyncOptions
{
    public string Directory { get; set; }
    public bool Automatic { get; set; }
    public bool Memories { get; set; }
    public bool Profile { get; set; }
    public bool Persona { get; set; }
    internal bool HasScope { get { return Memories || Profile || Persona; } }
}

internal sealed class ChatKnowledgeSyncState
{
    public ChatKnowledgeSyncOptions Options { get; set; }
    public List<string> Seen { get; set; }
    public long LastAttemptUtcTicks { get; set; }
    public long LastSuccessUtcTicks { get; set; }
    public ChatKnowledgeSyncState()
    {
        Options = new ChatKnowledgeSyncOptions();
        Seen = new List<string>();
    }
}

internal static class ChatKnowledgeSync
{
    private const string StateFile = "knowledge-sync.json";
    internal static ChatKnowledgeSyncState Load(ChatStorage storage)
    {
        var state = storage.Read<ChatKnowledgeSyncState>(StateFile, true) ?? new ChatKnowledgeSyncState();
        if (state.Options == null || state.Seen == null || state.Seen.Count > 50000 || state.Seen.Any(id => !ChatBackupArchive.IsId(id)))
            throw new ChatException("资料同步设置无法读取。请检查本机资料同步文件。");
        return state;
    }

    internal static void Save(ChatStorage storage, ChatKnowledgeSyncState state)
    {
        if (state.Seen.Count > 50000) throw new ChatException("资料同步索引已达到上限，请停止自动交换并检查资料库。");
        storage.Write(StateFile, ChatStorage.Json().Serialize(state));
    }

    internal static string DeviceId(ChatStorage shared)
    {
        const string file = "knowledge-device.json";
        string id = shared.Read<string>(file, true);
        if (!ChatBackupArchive.IsId(id))
        {
            if (id != null) throw new ChatException("本机资料交换标识无效。");
            id = Guid.NewGuid().ToString("N");
            shared.Write(file, ChatStorage.Json().Serialize(id));
        }
        return ChatBackupArchive.DerivedId("knowledge-device\n" + Environment.MachineName + "\n" + id);
    }

    internal static string Folder(ChatKnowledgeSyncOptions options, string characterId)
    {
        if (options == null || !options.HasScope || string.IsNullOrWhiteSpace(options.Directory) || !Directory.Exists(options.Directory))
            throw new ChatException("请选择现有的共享文件夹及至少一种资料。");
        return Path.Combine(Path.GetFullPath(options.Directory), "knowledge-sync", "role-" + characterId);
    }

    internal static List<ChatKnowledgePackage> ReadPeers(string folder, string characterId, string deviceId)
    {
        if (!Directory.Exists(folder)) return new List<ChatKnowledgePackage>();
        var paths = Directory.EnumerateFiles(folder, "*.json").Where(path => ChatBackupArchive.IsId(Path.GetFileNameWithoutExtension(path)))
            .OrderBy(path => path, StringComparer.Ordinal).Take(65).ToList();
        if (paths.Count > 64) throw new ChatException("资料同步文件夹设备数超过 64 个。");
        return paths.Where(path => Path.GetFileNameWithoutExtension(path) != deviceId && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
            .Select(path => ChatKnowledgeTransfer.Read(path, characterId)).ToList();
    }

    internal static ChatKnowledgePackage Scoped(string characterId, ChatKnowledgeSyncOptions options, ChatUserProfile profile,
        string persona, IEnumerable<ChatMemoryNote> notes)
    {
        return new ChatKnowledgePackage { Version = 1, CharacterId = characterId,
            Profile = options.Profile ? profile.Normalize() : new ChatUserProfile(), Persona = options.Persona ? persona : "",
            Memories = options.Memories ? notes.Where(note => !note.IsRetiredEverywhere).Select(note => new ChatMemoryNote { Id = note.Id, Text = note.Text,
                RetrieveWhenRelevant = note.RetrieveWhenRelevant, ConversationIds = new List<string>() }).ToList() : new List<ChatMemoryNote>() };
    }

    // Track individual values, so adding a remote entry cannot recreate a value previously removed locally.
    internal static ChatKnowledgePackage Unseen(ChatKnowledgePackage scoped, HashSet<string> seen)
    {
        return new ChatKnowledgePackage { Version = 1, CharacterId = scoped.CharacterId,
            Profile = new ChatUserProfile {
                PreferredName = NewValue(seen, "name", scoped.Profile.PreferredName),
                Interests = NewValue(seen, "interests", scoped.Profile.Interests),
                Communication = NewValue(seen, "communication", scoped.Profile.Communication),
                Background = NewValue(seen, "background", scoped.Profile.Background), Habits = NewValue(seen, "habits", scoped.Profile.Habits) },
            Persona = NewValue(seen, "persona", scoped.Persona),
            Memories = scoped.Memories.Where(note => NewValue(seen, "memory", note.Text) != "").ToList() };
    }

    private static string NewValue(HashSet<string> seen, string category, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return seen.Add(ChatBackupArchive.DerivedId(category + "\n" + value)) ? value : "";
    }
}
