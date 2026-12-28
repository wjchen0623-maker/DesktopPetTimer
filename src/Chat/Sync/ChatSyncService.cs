using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class ChatSyncResult
{
    internal int UpdatedConversations, ConflictCopies;
    internal bool Published;
}

internal sealed class ChatSyncService
{
    private readonly ChatStorage storage;
    private readonly ChatBackupService snapshots;

    internal ChatSyncService(ChatStorage storage) { this.storage = storage; snapshots = new ChatBackupService(storage); }

    internal ChatSyncResult SynchronizeWithRetry(Func<IChatSyncTransport> connect)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { using (var transport = connect()) return Synchronize(transport); }
            catch (ChatSyncStaleSnapshotException)
            {
                if (attempt >= 2) throw new ChatException("云端记录在同步期间多次更新。请稍后再试。");
            }
        }
    }

    internal ChatSyncResult Synchronize(IChatSyncTransport transport)
    {
        using (storage.OpenBackupLock())
        using (var staged = storage.OpenSyncScratch())
        {
            string defaultId = storage.DefaultBackupId();
            var local = storage.LoadConversations(true).ToDictionary(item => ChatBackupService.PortableId(item, defaultId), StringComparer.Ordinal);
            var attachments = new SyncAttachments(storage);
            ChatBackupManifest previous;
            using (var input = transport.OpenSnapshot())
            using (var remote = input == null ? null : new ChatBackupArchive(input, true, storage.CharacterId))
            {
                previous = remote == null ? null : remote.Manifest;
                if (remote != null) attachments.AddShared(remote);
                ChatBackupArchive.Write(staged, MergeConversations(local, remote, attachments), attachments.Find, attachments.Read, true, storage.CharacterId);
            }

            var result = new ChatSyncResult();
            staged.Position = 0;
            using (var merged = new ChatBackupArchive(staged, true, storage.CharacterId))
            {
                SyncAttachments.ValidateIds(merged.Manifest);
                result.Published = !Equivalent(previous, merged.Manifest);
            }
            if (result.Published)
            {
                staged.Position = 0;
                transport.Publish(staged);
            }

            staged.Position = 0;
            using (var merged = new ChatBackupArchive(staged, true, storage.CharacterId)) ApplyLocal(merged, local, attachments, result);
            return result;
        }
    }

    private IEnumerable<ChatBackupConversation> MergeConversations(IDictionary<string, ChatConversation> local, ChatBackupArchive remote,
        SyncAttachments attachments)
    {
        var shared = remote == null ? new Dictionary<string, ChatBackupEntry>(StringComparer.Ordinal) :
            remote.Manifest.Conversations.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
        foreach (string id in local.Keys.Union(shared.Keys, StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal))
        {
            ChatConversation item;
            ChatBackupEntry entry;
            var mine = local.TryGetValue(id, out item) ? ReadLocal(item, id, attachments) : null;
            var theirs = shared.TryGetValue(id, out entry) ? remote.ReadConversation(entry) : null;
            if (theirs == null && item != null && item.Id == ChatStorage.DefaultConversationId && mine.Turns.Count == 0 &&
                mine.Sync.DeletedTurnIds.Count == 0 && mine.Sync.TitleRevision == 0) continue;
            yield return ChatSyncMerge.Merge(mine, theirs);
        }
    }

    private ChatBackupConversation ReadLocal(ChatConversation item, string id, SyncAttachments attachments)
    {
        var snapshot = snapshots.Snapshot(item, id, true);
        ChatBackupService.RemapStickers(snapshot, attachments.SharedIds);
        return snapshot;
    }

    private void ApplyLocal(ChatBackupArchive archive, IDictionary<string, ChatConversation> local, SyncAttachments attachments, ChatSyncResult result)
    {
        var localStickerIds = attachments.ImportShared(archive);
        foreach (var entry in archive.Manifest.Conversations)
        {
            var incoming = archive.ReadConversation(entry);
            result.ConflictCopies += incoming.Turns.Count(turn => turn.ConflictedFromId != null);
            ChatBackupService.RemapStickers(incoming, localStickerIds);
            ChatConversation item;
            if (local.TryGetValue(entry.Id, out item) &&
                ChatBackupArchive.Fingerprint(snapshots.Snapshot(item, entry.Id, true)) == ChatBackupArchive.Fingerprint(incoming))
                continue;
            if (item == null) storage.AddRestoredConversation(incoming);
            else storage.ApplySyncedConversation(item.Id, incoming);
            result.UpdatedConversations++;
        }
    }

    private static bool Equivalent(ChatBackupManifest previous, ChatBackupManifest merged)
    {
        return previous != null && SameEntries(previous.Conversations, merged.Conversations) &&
            SameEntries(previous.Attachments, merged.Attachments);
    }

    private static bool SameEntries(IEnumerable<ChatBackupEntry> previous, IEnumerable<ChatBackupEntry> merged)
    {
        return previous.OrderBy(entry => entry.Id, StringComparer.Ordinal).Select(entry => entry.Id + entry.Sha256)
            .SequenceEqual(merged.OrderBy(entry => entry.Id, StringComparer.Ordinal).Select(entry => entry.Id + entry.Sha256));
    }

    private sealed class SyncAttachments
    {
        private sealed class Source
        {
            internal ChatSticker Sticker;
            internal Func<byte[]> Read;
        }

        private readonly ChatStorage storage;
        private readonly Dictionary<string, Source> sources = new Dictionary<string, Source>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> localIds = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> SharedIds = new Dictionary<string, string>(StringComparer.Ordinal);

        internal SyncAttachments(ChatStorage storage)
        {
            this.storage = storage;
            foreach (var sticker in storage.LoadStickers())
            {
                byte[] image = storage.ReadBackupStickerImage(sticker.Id);
                if (image == null) continue;
                string shared = SharedId(sticker.Name, sticker.Meaning, ChatBackupArchive.Hash(image));
                SharedIds.Add(sticker.Id, shared);
                if (localIds.ContainsKey(shared)) continue;
                localIds.Add(shared, sticker.Id);
                sources.Add(shared, new Source { Sticker = sticker, Read = () => storage.ReadBackupStickerImage(sticker.Id) });
            }
        }

        internal void AddShared(ChatBackupArchive remote)
        {
            ValidateIds(remote.Manifest);
            foreach (var entry in remote.Manifest.Attachments)
            {
                remote.ReadAttachment(entry);
                if (sources.ContainsKey(entry.Id)) continue;
                var item = new ChatSticker { Id = entry.Id, Name = entry.Name, Meaning = entry.Meaning };
                sources.Add(entry.Id, new Source { Sticker = item, Read = () => remote.ReadAttachment(entry) });
            }
        }

        internal static void ValidateIds(ChatBackupManifest manifest)
        {
            foreach (var entry in manifest.Attachments)
                if (entry.Id != SharedId(entry.Name, entry.Meaning, entry.Sha256)) throw new ChatException("同步附件标识校验未通过。");
        }

        internal ChatSticker Find(string id)
        {
            Source item;
            return sources.TryGetValue(id, out item) ? item.Sticker : null;
        }

        internal byte[] Read(string id) { return sources[id].Read(); }

        internal IDictionary<string, string> ImportShared(ChatBackupArchive merged)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in merged.Manifest.Attachments)
            {
                string target;
                if (!localIds.TryGetValue(entry.Id, out target))
                {
                    target = storage.HasStickerFiles(entry.Id) ? Guid.NewGuid().ToString("N") : entry.Id;
                    storage.SaveSticker(new ChatSticker { Id = target, Name = entry.Name, Meaning = entry.Meaning }, merged.ReadAttachment(entry));
                }
                result.Add(entry.Id, target);
            }
            return result;
        }

        private static string SharedId(string name, string meaning, string checksum)
        {
            return ChatBackupArchive.DerivedId("sync-sticker\n" + ChatBackupArchive.Fingerprint(new { Name = name, Meaning = meaning, Sha256 = checksum }));
        }
    }
}
