using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

internal sealed class ChatBackupConversation
{
    public string Id { get; set; }
    public string Title { get; set; }
    public ChatDraft Draft { get; set; }
    public List<ChatTurn> Turns { get; set; }
    public ChatSyncState Sync { get; set; }
}

internal class ChatBackupEntry
{
    public string Id { get; set; }
    public string Sha256 { get; set; }
}

internal sealed class ChatBackupAttachment : ChatBackupEntry
{
    public string Name { get; set; }
    public string Meaning { get; set; }
}

internal sealed class ChatBackupManifest
{
    public string Format { get; set; }
    public int Version { get; set; }
    public string CharacterId { get; set; }
    public string CreatedUtc { get; set; }
    public List<ChatBackupEntry> Conversations { get; set; }
    public List<ChatBackupAttachment> Attachments { get; set; }
}

// The versioned stream format is independent of the desktop profile and of its transport.
internal sealed class ChatBackupArchive : IDisposable
{
    private const string Format = "sparxie.chat-backup";
    private const string SyncFormat = "sparxie.chat-sync";
    private const string RoleFormat = "desktoppet.chat-backup";
    private const string RoleSyncFormat = "desktoppet.chat-sync";
    private const int Version = 1;
    private const string ManifestPath = "manifest.json";
    private const int JsonBytes = 64 * 1024 * 1024;
    internal const int ImageBytes = 2 * 1024 * 1024;
    private static readonly UTF8Encoding utf8 = new UTF8Encoding(false, true);
    private readonly ZipArchive zip;
    private readonly Dictionary<string, ZipArchiveEntry> files;
    private readonly bool synchronization;
    internal ChatBackupManifest Manifest { get; private set; }

    internal ChatBackupArchive(Stream input, bool synchronization = false, string characterId = ChatCharacter.DefaultId)
    {
        this.synchronization = synchronization;
        zip = new ZipArchive(input, ZipArchiveMode.Read, true);
        try
        {
            files = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            foreach (var file in zip.Entries)
            {
                if (files.ContainsKey(file.FullName)) throw InvalidBackup();
                files.Add(file.FullName, file);
            }
            Manifest = Decode<ChatBackupManifest>(Read(ManifestPath, JsonBytes));
            string packageCharacter = Manifest == null ? null : Manifest.CharacterId ?? ChatCharacter.DefaultId;
            if (Manifest == null || Manifest.Format != FormatFor(synchronization, packageCharacter))
                throw new ChatException(synchronization ? "请选择桌宠生成的聊天同步包。" : "请选择桌宠生成的聊天备份。");
            if (Manifest.Version != Version) throw new ChatException("暂不支持这个聊天备份版本，请使用对应版本的程序。");
            if (packageCharacter != characterId)
                throw new ChatException("这个聊天包属于另一位桌宠，请先切换到对应角色。");
            ValidateManifest();
        }
        catch { zip.Dispose(); throw; }
    }

    internal static void Write(Stream output, IEnumerable<ChatBackupConversation> conversations,
        Func<string, ChatSticker> findSticker, Func<string, byte[]> readImage, bool synchronization = false,
        string characterId = ChatCharacter.DefaultId)
    {
        var manifest = new ChatBackupManifest { Format = FormatFor(synchronization, characterId), Version = Version, CreatedUtc = DateTimeOffset.UtcNow.ToString("o"),
            CharacterId = characterId, Conversations = new List<ChatBackupEntry>(), Attachments = new List<ChatBackupAttachment>() };
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            foreach (var conversation in conversations)
            {
                ValidateConversation(conversation, conversation.Id);
                if (synchronization) ChatSyncMerge.Validate(conversation);
                byte[] data = Encode(conversation);
                Write(archive, ConversationPath(conversation.Id), data, JsonBytes);
                manifest.Conversations.Add(new ChatBackupEntry { Id = conversation.Id, Sha256 = Hash(data) });
                referenced.Add(conversation.Draft.StickerId);
                foreach (var turn in conversation.Turns) { referenced.Add(turn.UserStickerId); referenced.Add(turn.AssistantStickerId); }
            }
            foreach (string id in referenced.Where(IsId).OrderBy(value => value, StringComparer.Ordinal))
            {
                var sticker = findSticker(id);
                byte[] image = sticker == null ? null : readImage(id);
                if (image == null) continue;
                ValidateImage(image);
                Write(archive, AttachmentPath(id), image, ImageBytes);
                manifest.Attachments.Add(new ChatBackupAttachment { Id = id, Name = sticker.Name, Meaning = sticker.Meaning, Sha256 = Hash(image) });
            }
            Write(archive, ManifestPath, Encode(manifest), JsonBytes);
        }
    }

    private static string FormatFor(bool synchronization, string characterId)
    {
        if (characterId == ChatCharacter.DefaultId) return synchronization ? SyncFormat : Format;
        return synchronization ? RoleSyncFormat : RoleFormat;
    }

    private void ValidateManifest()
    {
        if (Manifest.Conversations == null || Manifest.Attachments == null ||
            files.Count != 1L + Manifest.Conversations.Count + Manifest.Attachments.Count) throw InvalidBackup();
        var expected = new HashSet<string>(StringComparer.Ordinal) { ManifestPath };
        foreach (var entry in Manifest.Conversations) ValidateEntry(entry, expected, ConversationPath);
        foreach (var entry in Manifest.Attachments)
        {
            ValidateEntry(entry, expected, AttachmentPath);
            if (string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > ChatStickerLibrary.NameLimit ||
                string.IsNullOrWhiteSpace(entry.Meaning) || entry.Meaning.Length > ChatStickerLibrary.MeaningLimit) throw InvalidBackup();
        }
    }

    private void ValidateEntry(ChatBackupEntry entry, HashSet<string> expected, Func<string, string> filePath)
    {
        if (entry == null || !IsId(entry.Id) || entry.Sha256 == null || entry.Sha256.Length != 64 || !entry.Sha256.All(IsHex)) throw InvalidBackup();
        string path = filePath(entry.Id);
        if (!expected.Add(path) || !files.ContainsKey(path)) throw InvalidBackup();
    }

    internal ChatBackupConversation ReadConversation(ChatBackupEntry entry)
    {
        var conversation = Decode<ChatBackupConversation>(ReadChecked(ConversationPath(entry.Id), JsonBytes, entry.Sha256));
        ValidateConversation(conversation, entry.Id);
        if (synchronization) ChatSyncMerge.Validate(conversation);
        else conversation.Sync = null;
        return conversation;
    }

    private static void ValidateConversation(ChatBackupConversation conversation, string id)
    {
        if (conversation == null || !IsId(id) || conversation.Id != id || string.IsNullOrWhiteSpace(conversation.Title) ||
            conversation.Title.Length > ChatSession.ConversationTitleLimit || conversation.Draft == null || conversation.Draft.Text == null ||
            conversation.Turns == null) throw InvalidBackup();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var turn in conversation.Turns)
        {
            if (turn == null || turn.TopicMaterial != null || !IsId(turn.Id) || !ids.Add(turn.Id) || turn.User == null || turn.Assistant == null ||
                turn.PublicMemoryKeys != null && (turn.PublicMemoryKeys.Count > 5000 || turn.PublicMemoryKeys.Any(key => !IsId(key))) ||
                turn.ProfileMemoryKeys != null && (turn.ProfileMemoryKeys.Count > 5000 || turn.ProfileMemoryKeys.Any(key => !IsId(key))) ||
                (turn.ConflictedFromId != null && (!IsId(turn.ConflictedFromId) || turn.ConflictedFromId == turn.Id))) throw InvalidBackup();
        }
    }

    internal byte[] ReadAttachment(ChatBackupAttachment entry)
    {
        byte[] data = ReadChecked(AttachmentPath(entry.Id), ImageBytes, entry.Sha256);
        ValidateImage(data);
        return data;
    }

    private byte[] ReadChecked(string path, int maximum, string checksum)
    {
        byte[] data = Read(path, maximum);
        if (Hash(data) != checksum) throw new ChatException("备份中的文件校验未通过。请重新导出备份。");
        return data;
    }

    private byte[] Read(string path, int maximum)
    {
        ZipArchiveEntry entry;
        if (!files.TryGetValue(path, out entry) || entry.Length <= 0 || entry.Length > maximum) throw InvalidBackup();
        var data = new byte[(int)entry.Length];
        using (var stream = entry.Open())
        {
            int read = 0;
            while (read < data.Length)
            {
                int count = stream.Read(data, read, data.Length - read);
                if (count == 0) throw InvalidBackup();
                read += count;
            }
            if (stream.ReadByte() != -1) throw InvalidBackup();
        }
        return data;
    }

    private static void Write(ZipArchive archive, string path, byte[] data, int maximum)
    {
        if (data.Length > maximum) throw new ChatException("备份中的单个文件超过可处理的大小。");
        using (var stream = archive.CreateEntry(path, CompressionLevel.Optimal).Open()) stream.Write(data, 0, data.Length);
    }

    private static void ValidateImage(byte[] image)
    {
        byte[] pngHeader = { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 };
        if (image.Length < 33 || !image.Take(pngHeader.Length).SequenceEqual(pngHeader) ||
            (ReadDimension(image, 16) < 1 || ReadDimension(image, 16) > 256) ||
            (ReadDimension(image, 20) < 1 || ReadDimension(image, 20) > 256)) throw InvalidBackup();
    }

    private static uint ReadDimension(byte[] data, int i)
    {
        return ((uint)data[i] << 24) | ((uint)data[i + 1] << 16) | ((uint)data[i + 2] << 8) | data[i + 3];
    }
    private static string ConversationPath(string id) { return "conversations/" + id + ".json"; }
    private static string AttachmentPath(string id) { return "stickers/" + id + ".png"; }
    private static bool IsHex(char value) { return (value >= '0' && value <= '9') || (value >= 'a' && value <= 'f'); }
    internal static bool IsId(string value) { return value != null && value.Length == 32 && value.All(IsHex); }
    internal static string DerivedId(string source) { return Hash(utf8.GetBytes(source)).Substring(0, 32); }
    internal static string Fingerprint(object value) { return Hash(Encode(value)); }
    internal static string Hash(byte[] bytes)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }
    private static byte[] Encode(object value)
    {
        var conversation = value as ChatBackupConversation;
        if (conversation != null)
            value = new { conversation.Id, conversation.Title, conversation.Draft, Turns = conversation.Turns.Select(PortableTurn), conversation.Sync };
        var turn = value as ChatTurn;
        if (turn != null) value = PortableTurn(turn);
        return utf8.GetBytes(ChatStorage.Json().Serialize(value));
    }

    private static object PortableTurn(ChatTurn turn)
    {
        // Keep the portable JSON and merge fingerprints independent of device-only metadata.
        if (turn.ProfileMemoryKeys != null && turn.ProfileMemoryKeys.Count != 0)
            return new { turn.Id, turn.ConflictedFromId, turn.User, turn.Assistant, turn.UserStickerId, turn.AssistantStickerId,
                turn.UserTimeUtc, turn.TimeUtc, turn.IsOpening, turn.LocalOnlyOpening, turn.PublicMemoryKeys, turn.ProfileMemoryKeys };
        if (turn.PublicMemoryKeys != null && turn.PublicMemoryKeys.Count != 0)
            return new { turn.Id, turn.ConflictedFromId, turn.User, turn.Assistant, turn.UserStickerId, turn.AssistantStickerId,
                turn.UserTimeUtc, turn.TimeUtc, turn.IsOpening, turn.LocalOnlyOpening, turn.PublicMemoryKeys };
        return new { turn.Id, turn.ConflictedFromId, turn.User, turn.Assistant, turn.UserStickerId, turn.AssistantStickerId,
            turn.UserTimeUtc, turn.TimeUtc, turn.IsOpening, turn.LocalOnlyOpening };
    }
    private static T Decode<T>(byte[] bytes) { return ChatStorage.Json().Deserialize<T>(utf8.GetString(bytes)); }
    private static ChatException InvalidBackup() { return new ChatException("聊天备份内容不完整或格式有误。"); }
    public void Dispose() { zip.Dispose(); }
}
