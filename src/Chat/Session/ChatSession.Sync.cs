using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

internal sealed partial class ChatSession
{
    internal async Task<int> ExportBackupAsync(string path)
    {
        BeginBackup();
        try { return await Task.Run(() => new ChatBackupService(storage).Export(path)); }
        finally { EndBackup(); }
    }

    internal void ExportKnowledge(string path)
    {
        if (Busy || BackupBusy) throw new ChatException("请先等待当前操作完成。");
        ChatKnowledgeTransfer.Export(path, Character.Id, UserProfile, DefaultPersona, Memory.Notes);
    }

    internal int ImportKnowledge(string path)
    {
        if (Busy || BackupBusy) throw new ChatException("请先等待当前操作完成。");
        int added = ApplyKnowledge(ChatKnowledgeTransfer.Read(path, Character.Id));
        Notify();
        return added;
    }

    private int ApplyKnowledge(ChatKnowledgePackage data)
    {
        var profile = new ChatUserProfile {
            PreferredName = string.IsNullOrWhiteSpace(UserProfile.PreferredName) ? data.Profile.PreferredName : UserProfile.PreferredName,
            Interests = string.IsNullOrWhiteSpace(UserProfile.Interests) ? data.Profile.Interests : UserProfile.Interests,
            Communication = string.IsNullOrWhiteSpace(UserProfile.Communication) ? data.Profile.Communication : UserProfile.Communication,
            Background = string.IsNullOrWhiteSpace(UserProfile.Background) ? data.Profile.Background : UserProfile.Background,
            Habits = string.IsNullOrWhiteSpace(UserProfile.Habits) ? data.Profile.Habits : UserProfile.Habits };
        profile = profile.Normalize();
        int added = Memory.ImportConfirmed(data.Memories);
        if (profile.PreferredName != UserProfile.PreferredName || profile.Interests != UserProfile.Interests || profile.Communication != UserProfile.Communication || profile.Background != UserProfile.Background || profile.Habits != UserProfile.Habits)
            SaveUserProfile(profile);
        if (roleSettings == null && DefaultPersona == Character.BundledPersona && !string.IsNullOrWhiteSpace(data.Persona) && data.Persona != DefaultPersona)
        {
            var updated = new ChatRoleSettings { Persona = data.Persona };
            storage.SaveRoleSettings(updated);
            roleSettings = updated;
        }
        return added;
    }

    internal ChatKnowledgeSyncState LoadKnowledgeSync() { return ChatKnowledgeSync.Load(storage); }

    internal void SaveKnowledgeSyncOptions(ChatKnowledgeSyncOptions options)
    {
        if (Busy || BackupBusy) throw new ChatException("请等待当前操作完成。");
        if (options.HasScope || options.Automatic) ChatKnowledgeSync.Folder(options, Character.Id);
        var state = LoadKnowledgeSync();
        state.Options = options;
        state.LastAttemptUtcTicks = 0;
        ChatKnowledgeSync.Save(storage, state);
        Notify();
    }

    internal async Task<int> ExchangeKnowledgeAsync(bool automatic = false)
    {
        var state = LoadKnowledgeSync();
        if (automatic && (!state.Options.Automatic || Now.UtcTicks - state.LastAttemptUtcTicks < TimeSpan.FromMinutes(5).Ticks)) return 0;
        BeginBackup(false);
        try
        {
            state.LastAttemptUtcTicks = Now.UtcTicks;
            ChatKnowledgeSync.Save(storage, state);
            string folder = ChatKnowledgeSync.Folder(state.Options, Character.Id);
            string device = ChatKnowledgeSync.DeviceId(sharedStorage);
            var peers = await Task.Run(() => ChatKnowledgeSync.ReadPeers(folder, Character.Id, device));
            if (disposed) return 0;
            var seen = new HashSet<string>(state.Seen);
            var local = ChatKnowledgeSync.Scoped(Character.Id, state.Options, UserProfile, DefaultPersona, Memory.Notes);
            ChatKnowledgeSync.Unseen(local, seen);
            var incoming = peers.Select(peer => ChatKnowledgeSync.Unseen(ChatKnowledgeSync.Scoped(Character.Id, state.Options,
                peer.Profile, peer.Persona, peer.Memories), seen)).ToList();
            if (seen.Count > 50000) throw new ChatException("资料同步索引已达到上限。");
            int added = 0;
            foreach (var package in incoming) added += ApplyKnowledge(package);
            state.Seen = seen.OrderBy(id => id, StringComparer.Ordinal).ToList();
            ChatKnowledgeSync.Save(storage, state);
            local = ChatKnowledgeSync.Scoped(Character.Id, state.Options, UserProfile, DefaultPersona, Memory.Notes);
            await Task.Run(() => ChatKnowledgeTransfer.Export(Path.Combine(folder, device + ".json"), Character.Id,
                local.Profile, local.Persona, local.Memories));
            state.LastSuccessUtcTicks = Now.UtcTicks;
            ChatKnowledgeSync.Save(storage, state);
            return added;
        }
        finally { EndBackup(); }
    }

    internal async Task<ChatBackupResult> RestoreBackupAsync(string path)
    {
        BeginBackup();
        try { return await Task.Run(() => new ChatBackupService(storage).Restore(path)); }
        finally { FinishCatalogUpdate(false); }
    }

    internal async Task<ChatSyncResult> SyncFolderAsync(string directory)
    {
        BeginBackup();
        try
        {
            return await Task.Run(delegate
            {
                using (var transport = new ChatFolderSyncTransport(directory, storage.CharacterId))
                {
                    var result = new ChatSyncService(storage).Synchronize(transport);
                    sharedStorage.SaveSyncFolder(directory);
                    return result;
                }
            });
        }
        finally { FinishCatalogUpdate(true); }
    }

    internal Task<bool> ProcessWebMessageAsync(string directory) { return ProcessWebMessageAsync(directory, null); }

    private async Task<bool> ProcessWebMessageAsync(string directory, string requestId)
    {
        if (Busy || BackupBusy || HasDraft) throw new ChatException("请先完成当前聊天并清空草稿。");
        string selected = CurrentConversation.Id;
        int connectionVersion = ModelConnectionVersion;
        await SyncFolderAsync(directory);
        if (CurrentConversation.Id != selected || HasDraft || Busy || connectionVersion != ModelConnectionVersion)
            throw new ChatException("当前会话或模型连接已经改变，请重新发起处理。");
        string conversation = ChatBackupService.PortableId(CurrentConversation, storage.DefaultBackupId());
        var request = ChatWebOutbox.Pending(directory, Character.Id, conversation, History, storage.LoadSyncState(selected, true).DeletedTurnIds)
            .FirstOrDefault(item => requestId == null || item.Id == requestId);
        if (request == null) return false;
        string queuedId = request.Id;
        using (ChatWebOutbox.Lock(directory, queuedId))
        {
            await SyncFolderAsync(directory);
            if (CurrentConversation.Id != selected || HasDraft || Busy || connectionVersion != ModelConnectionVersion)
                throw new ChatException("当前会话或模型连接已经改变，请重新发起处理。");
            request = ChatWebOutbox.Pending(directory, Character.Id, conversation, History, storage.LoadSyncState(selected, true).DeletedTurnIds)
                .FirstOrDefault(item => item.Id == queuedId);
            if (request == null) return false;
            if (request.Completed)
            {
                var turn = new ChatTurn { Id = request.Id, User = request.Text, Assistant = request.Assistant,
                    UserTimeUtc = DateTimeOffset.Parse(request.CreatedUtc).ToUniversalTime().ToString("o"),
                    TimeUtc = DateTimeOffset.Parse(request.RepliedUtc).ToUniversalTime().ToString("o") };
                SaveTurn(turn);
                Reply = turn.Assistant; LastInput = turn.User; Error = ErrorSummary = "";
                ReplyStickerId = LastInputStickerId = null;
                lastWebRequestId = lastWebDirectory = null;
                State = ChatState.Replied;
                try { CollectPersonalCandidates(new[] { turn }); }
                catch (IOException) { Notice = "回复已保存，记忆候选暂未保存。"; }
                catch (UnauthorizedAccessException) { Notice = "回复已保存，记忆候选目录无法访问。"; }
                Notify();
            }
            else await SendAsync(request.Text, null, request.Id, directory);
            if (State != ChatState.Replied || !History.Any(turn => turn.Id == request.Id)) throw new ChatException("网页消息尚未获得回复，可稍后重试。");
            await SyncFolderAsync(directory);
        }
        return true;
    }

    internal ChatWebDavSettings LoadWebDavSettings() { return sharedStorage.LoadWebDavSettings(); }
    internal void SaveWebDavSettings(ChatWebDavSettings settings) { sharedStorage.SaveWebDavSettings(settings); }

    internal async Task CheckWebDavAsync(ChatWebDavSettings settings)
    {
        BeginBackup(false);
        try
        {
            await Task.Run(delegate
            {
                using (var transport = new ChatWebDavTransport(settings, storage.OpenSyncScratch, storage.CharacterId)) transport.CheckCollection();
            });
        }
        finally { EndBackup(); }
    }

    internal async Task<ChatSyncResult> SyncWebDavAsync(ChatWebDavSettings settings)
    {
        BeginBackup();
        try
        {
            return await Task.Run(() => new ChatSyncService(storage).SynchronizeWithRetry(
                () => new ChatWebDavTransport(settings, storage.OpenSyncScratch, storage.CharacterId)));
        }
        finally { FinishCatalogUpdate(true); }
    }

    private void BeginBackup(bool flush = true)
    {
        if (disposed || Busy || BackupBusy) throw new ChatException("请等当前操作结束后再备份、恢复或同步。");
        if (flush)
        {
            if (historyNeedsSaving) SaveHistory();
            storage.SaveDraft(Draft, CurrentConversation.Id, DraftStickerId);
        }
        BackupBusy = true;
        Notify();
    }

    private void EndBackup()
    {
        BackupBusy = false;
        if (!disposed) Notify();
    }

    private void FinishCatalogUpdate(bool reloadHistory)
    {
        try { if (!disposed) RefreshBackupCatalog(reloadHistory); }
        finally { EndBackup(); }
    }

    private void RefreshBackupCatalog(bool reloadHistory)
    {
        string selected = CurrentConversation.Id;
        try
        {
            var updated = storage.LoadConversations();
            var next = updated.Find(item => item.Id == selected) ?? updated[0];
            var updatedHistory = reloadHistory ? storage.LoadHistory(next.Id) : null;
            var options = next.Id == selected ? CurrentOptions : storage.LoadConversationOptions(next.Id);
            var stickers = new ChatStickerLibrary(storage, Character.Pack);
            conversations.Clear();
            conversations.AddRange(updated);
            Conversations = conversations.AsReadOnly();
            CurrentConversation = next;
            CurrentOptions = options;
            if (next.Id != selected) MemoryAnalysis = storage.LoadMemoryAnalysis(next.Id);
            Stickers = stickers;
            if (reloadHistory)
            {
                history.Clear();
                history.AddRange(updatedHistory);
            }
        }
        catch (IOException) { Notice = "请重新打开桌宠以刷新恢复后的对话列表。"; }
        catch (UnauthorizedAccessException) { Notice = "请重新打开桌宠以刷新恢复后的对话列表。"; }
        catch (ChatException) { Notice = "请重新打开桌宠以刷新恢复后的对话列表。"; }
    }
}
