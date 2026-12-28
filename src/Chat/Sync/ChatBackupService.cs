using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class ChatBackupResult
{
    internal int Added, Copies, Skipped;
}

internal sealed class ChatBackupService
{
    private readonly ChatStorage storage;

    internal ChatBackupService(ChatStorage storage) { this.storage = storage; }

    internal int Export(string path)
    {
        path = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new ChatException("请将聊天备份保存为 ZIP 文件。");
        string temporary = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
        using (storage.OpenBackupLock())
        {
            var conversations = storage.LoadConversations(true);
            string defaultId = storage.DefaultBackupId();
            var stickers = storage.LoadStickers().ToDictionary(sticker => sticker.Id, StringComparer.Ordinal);
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ChatBackupArchive.Write(output, conversations.Select(item => Snapshot(item, PortableId(item, defaultId))),
                        id => { ChatSticker sticker; return stickers.TryGetValue(id, out sticker) ? sticker : null; }, storage.ReadBackupStickerImage,
                        characterId: storage.CharacterId);
                    output.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null, true);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return conversations.Count;
        }
    }

    internal ChatBackupResult Restore(string path)
    {
        using (storage.OpenBackupLock())
        using (var source = File.OpenRead(path))
        using (var archive = new ChatBackupArchive(source, characterId: storage.CharacterId))
        {
            var stickerMap = new Dictionary<string, string>(StringComparer.Ordinal);
            var stickerPlans = PlanStickers(archive, stickerMap);
            var result = new ChatBackupResult();
            var plans = PlanConversations(archive, stickerMap, result);

            // Nothing has been published yet. Validate each archive entry before adding any chat data.
            foreach (var plan in stickerPlans)
                storage.SaveSticker(new ChatSticker { Id = plan.Value, Name = plan.Key.Name, Meaning = plan.Key.Meaning }, archive.ReadAttachment(plan.Key));
            foreach (var plan in plans)
            {
                var conversation = archive.ReadConversation(plan.Source);
                RemapStickers(conversation, stickerMap);
                conversation.Id = plan.Target;
                if (plan.Copy) conversation.Title = CopyTitle(conversation.Title);
                storage.AddRestoredConversation(conversation);
                result.Added++;
                if (plan.Copy) result.Copies++;
            }
            return result;
        }
    }

    private List<KeyValuePair<ChatBackupAttachment, string>> PlanStickers(ChatBackupArchive archive, IDictionary<string, string> mapping)
    {
        var local = storage.LoadStickers().ToDictionary(sticker => sticker.Id, StringComparer.Ordinal);
        var reserved = new HashSet<string>(StringComparer.Ordinal);
        var planned = new List<KeyValuePair<ChatBackupAttachment, string>>();
        foreach (var entry in archive.Manifest.Attachments)
        {
            archive.ReadAttachment(entry);
            string target = entry.Id;
            if (storage.HasStickerFiles(target) && !MatchesSticker(local, target, entry))
                target = ChatBackupArchive.DerivedId("sticker\n" + entry.Id + "\n" + ChatBackupArchive.Fingerprint(entry));
            if (!reserved.Add(target)) throw new ChatException("备份中的表情标识冲突。");
            if (!storage.HasStickerFiles(target)) planned.Add(new KeyValuePair<ChatBackupAttachment, string>(entry, target));
            else if (!MatchesSticker(local, target, entry)) throw new ChatException("备份中的表情与本机同标识的表情冲突。");
            mapping.Add(entry.Id, target);
        }
        return planned;
    }

    private bool MatchesSticker(IDictionary<string, ChatSticker> local, string id, ChatBackupAttachment incoming)
    {
        ChatSticker sticker;
        if (!local.TryGetValue(id, out sticker) || sticker.Name != incoming.Name || sticker.Meaning != incoming.Meaning) return false;
        byte[] bytes = storage.ReadBackupStickerImage(id);
        return bytes != null && ChatBackupArchive.Hash(bytes) == incoming.Sha256;
    }

    private sealed class RestorePlan
    {
        internal ChatBackupEntry Source;
        internal string Target;
        internal bool Copy;
    }

    private List<RestorePlan> PlanConversations(ChatBackupArchive archive, IDictionary<string, string> stickerMap, ChatBackupResult result)
    {
        string defaultId = storage.DefaultBackupId(false);
        var local = storage.LoadConversations().Where(item => PortableId(item, defaultId) != null)
            .ToDictionary(item => PortableId(item, defaultId), StringComparer.Ordinal);
        var reserved = new HashSet<string>(local.Keys, StringComparer.Ordinal);
        var planned = new List<RestorePlan>();
        foreach (var entry in archive.Manifest.Conversations)
        {
            var incoming = archive.ReadConversation(entry);
            RemapStickers(incoming, stickerMap);
            ChatConversation existing;
            bool copy = local.TryGetValue(entry.Id, out existing);
            string target = entry.Id;
            if (copy)
            {
                string incomingHash = ChatBackupArchive.Fingerprint(incoming);
                if (incomingHash == ChatBackupArchive.Fingerprint(Snapshot(existing, entry.Id))) { result.Skipped++; continue; }
                target = ChatBackupArchive.DerivedId("restore\n" + entry.Id + "\n" + incomingHash);
                if (local.ContainsKey(target)) { result.Skipped++; continue; }
            }
            if (!reserved.Add(target)) throw new ChatException("备份中的对话标识冲突。");
            planned.Add(new RestorePlan { Source = entry, Target = target, Copy = copy });
        }
        return planned;
    }

    internal ChatBackupConversation Snapshot(ChatConversation item, string id, bool synchronization = false)
    {
        var turns = storage.LoadHistory(item.Id, true);
        AssignLegacyIds(turns, id);
        turns.RemoveAll(turn => turn.TopicMaterial != null);
        var state = synchronization ? storage.LoadSyncState(item.Id, true) : null;
        if (state != null) state.Title = item.Title;
        return new ChatBackupConversation { Id = id, Title = item.Title, Turns = turns,
            Draft = synchronization ? new ChatDraft { Text = "" } : storage.LoadDraftState(item.Id, true), Sync = state };
    }

    internal static void AssignLegacyIds(IList<ChatTurn> turns, string id)
    {
        for (int i = 0; i < turns.Count; i++)
        {
            var turn = turns[i];
            if (!ChatBackupArchive.IsId(turn.Id)) turn.Id = ChatBackupArchive.DerivedId("legacy-turn\n" +
                ChatBackupArchive.Fingerprint(new { Conversation = id, Position = i, Turn = new
                {
                    turn.Id, turn.User, turn.Assistant, turn.UserStickerId, turn.AssistantStickerId, turn.UserTimeUtc, turn.TimeUtc, turn.IsOpening
                } }));
        }
    }

    internal static string PortableId(ChatConversation item, string defaultId)
    {
        return item.Id == ChatStorage.DefaultConversationId ? defaultId : item.Id.ToLowerInvariant();
    }

    internal static void RemapStickers(ChatBackupConversation conversation, IDictionary<string, string> map)
    {
        conversation.Draft.StickerId = MapSticker(conversation.Draft.StickerId, map);
        foreach (var turn in conversation.Turns)
        {
            turn.UserStickerId = MapSticker(turn.UserStickerId, map);
            turn.AssistantStickerId = MapSticker(turn.AssistantStickerId, map);
        }
    }

    private static string MapSticker(string id, IDictionary<string, string> map)
    {
        string target;
        return id != null && map.TryGetValue(id, out target) ? target : id;
    }

    private static string CopyTitle(string title)
    {
        const string suffix = "（恢复）";
        int length = Math.Min(title.Length, ChatSession.ConversationTitleLimit - suffix.Length);
        if (char.IsHighSurrogate(title[length - 1])) length--;
        return title.Substring(0, length) + suffix;
    }
}
