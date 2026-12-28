using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class ChatSession
{
    internal void SetAutomaticMemoryAnalysis(bool enabled)
    {
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, autoAnalysis: enabled);
        if (!enabled && analysisRequest != null) analysisRequest.Cancel();
    }

    internal void SetOrdinaryOpeningsEnabled(bool enabled)
    {
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, blockOrdinaryOpenings: !enabled);
    }

    internal int MemoryRetrievalLevel { get { return CurrentOptions.MemoryRetrievalLevel ?? ChatMemorySearch.Balanced; } }

    internal void SetMemoryRetrievalLevel(int level)
    {
        if (level < ChatMemorySearch.Light || level > ChatMemorySearch.Rich) throw new ChatException("请选择记忆检索范围。");
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, memoryRetrievalLevel: level);
    }

    internal ChatMemoryRetrieval PreviewMemoryRetrieval(string query)
    {
        return PreviewKnowledge(query).Memory;
    }

    internal int ProfileFieldMask { get { return CurrentOptions.ProfileFieldMask ?? ChatProfileMemory.AllFields; } }
    internal int ProfileContextMode { get { return CurrentOptions.ProfileContextMode ?? ChatProfileMemory.Topic; } }

    internal void SetProfileContext(int fields, int mode)
    {
        if (fields < 0 || fields > ChatProfileMemory.AllFields || mode < ChatProfileMemory.Topic || mode > ChatProfileMemory.Full)
            throw new ChatException("请选择有效的画像字段和调用方式。");
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, profileFields: fields, profileContextMode: mode);
    }

    internal ChatKnowledgeSelection PreviewKnowledge(string query, bool allowBroadRecall = true)
    {
        var permitted = PublicMemory.ForRole(Character.Id, UsesPublicMemory);
        var profile = ProfileForRequest(query);
        var changes = ContextChanges(query);
        var selection = ChatProfileMemory.Prepare(profile, ProfileFieldMask, ProfileContextMode, query, null, permitted, changes);
        var authorized = AuthorizedHistory(selection.AllowedPublicKeys, selection.AuthorizedProfile);
        var recent = allowBroadRecall ? RecentRetrievalContext(authorized) : null;
        if (recent != null && recent.Count > 0 && ChatMemorySearch.IsFollowup(query))
            selection = ChatProfileMemory.Prepare(profile, ProfileFieldMask, ProfileContextMode, query, recent, permitted, changes);
        selection.AuthorizedHistory = authorized;
        selection.Memory = Memory.RetrieveForRequest(CurrentConversation.Id, query, allowBroadRecall, MemoryRetrievalLevel, recent, selection.PublicNotes);
        ChatProfileMemory.ApplyRolePriority(selection, selection.Memory.SelectedNotes);
        return selection;
    }

    private ChatUserProfile ProfileForRequest(string query)
    {
        RefreshSharedProfile();
        return UsesUserProfile ? ProfileLearning.Effective(UserProfile, Character.Id, CurrentConversation.Id, query) : null;
    }

    private IList<ChatFactRevision> ContextChanges(string query)
    {
        var changes = ChatFactRevision.StatedFacts(query).ToList();
        changes.AddRange(Memory.Candidates.Where(item => !item.Resolved && item.ConversationId == CurrentConversation.Id &&
            item.RevisionTargets != null && item.RevisionTargets.Count > 0)
            .Select(item => ChatFactRevision.Parse(item.Evidence) ?? ChatFactRevision.DirectConflict(item.Evidence)).Where(change => change != null));
        if (UsesUserProfile)
            changes.AddRange(ProfileLearning.Entries.Where(item => !item.Resolved && item.CharacterId == Character.Id && item.ConversationId == CurrentConversation.Id &&
                (ProfileFieldMask & (1 << Array.IndexOf(ChatProfileMemory.Fields, item.Field))) != 0)
                .Select(ChatProfileLearning.EntryRevision).Where(change => change != null));
        return changes;
    }

    internal void SetPublicMemoryEnabled(bool enabled)
    {
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, publicMemory: enabled);
    }

    internal string PublishMemory(string noteId, string text, bool allRoles, IEnumerable<string> roles)
    {
        var note = Memory.Notes.FirstOrDefault(item => item.Id == noteId);
        if (note == null || !note.IsEnabled(CurrentConversation.Id) || Memory.IsSuspended(note, CurrentConversation.Id) ||
            note.ArchiveIn(CurrentConversation.Id) != null || Memory.ReplacedBy(note, CurrentConversation.Id) != null)
            throw new ChatException("只能公开本会话已启用且当前生效的记忆。");
        return PublicMemory.Save(null, text, allRoles, roles, Character.Id, CurrentConversation.Id, note.Id);
    }

    private IList<ChatTurn> AuthorizedHistory(IEnumerable<string> permitted, IList<ChatProfileMemoryLine> profile)
    {
        var keys = new HashSet<string>(permitted, StringComparer.Ordinal);
        var profileKeys = new HashSet<string>(profile.Select(line => line.Key), StringComparer.Ordinal);
        return history.Where(turn => (turn.PublicMemoryKeys == null || turn.PublicMemoryKeys.All(keys.Contains)) &&
            (turn.ProfileMemoryKeys == null || turn.ProfileMemoryKeys.All(profileKeys.Contains))).ToList();
    }

    private IList<ChatTurn> AuthorizedHistory()
    {
        var profile = ProfileForRequest(null);
        var selection = ChatProfileMemory.Prepare(profile, ProfileFieldMask, ChatProfileMemory.Full, null, null,
            PublicMemory.ForRole(Character.Id, UsesPublicMemory), ContextChanges(null));
        return AuthorizedHistory(selection.AllowedPublicKeys, selection.AuthorizedProfile);
    }

    internal void SetAutomaticMemoryOrganization(bool enabled)
    {
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, autoOrganization: enabled);
    }

    internal ChatMemoryOrganization OrganizeMemory(bool automatic = false)
    {
        if (Busy || BackupBusy) return null;
        if (automatic)
        {
            DateTimeOffset last;
            if (!CurrentOptions.AutomaticMemoryOrganization ||
                DateTimeOffset.TryParse(CurrentOptions.LastMemoryOrganizationUtc, out last) &&
                Now - last < ChatMemoryQuality.OrganizationInterval) return null;
        }
        var result = Memory.Organize(CurrentConversation.Id, Now);
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, lastOrganization: Now.ToUniversalTime().ToString("o"));
        return result;
    }

    private IList<string> RecentRetrievalContext(IList<ChatTurn> authorized)
    {
        return authorized.Where(turn => turn.IncludedInModelHistory && !turn.IsOpening && !string.IsNullOrWhiteSpace(turn.User))
            .Reverse().Take(2).Select(turn => LimitContext(turn.User)).ToList();
    }

    internal void SetAutomaticMemorySave(bool enabled)
    {
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, autoMemorySave: enabled);
        if (enabled)
        {
            Memory.CollectCandidates(CurrentConversation.Id, history, true);
            Notify();
        }
    }

    internal void SetProfileLearningMode(int mode)
    {
        if (mode < ChatProfileLearning.Off || mode > ChatProfileLearning.Automatic) throw new ChatException("请选择画像提炼方式。");
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, profileLearningMode: mode);
        if (mode != ChatProfileLearning.Off)
        {
            RefreshSharedProfile();
            ProfileLearning.CollectLocal(Character.Id, CurrentConversation.Id, history, mode, UserProfile);
            Notify();
        }
    }

    internal void ResolveProfileEntry(string id, string text, bool confirm)
    {
        RefreshSharedProfile();
        ProfileLearning.Resolve(id, text, confirm, UserProfile);
        Notify();
    }

    internal void RestoreProfileVersion(string id)
    {
        RefreshSharedProfile();
        ProfileLearning.RestoreVersion(id, UserProfile);
        Notify();
    }

    internal int ConfirmProfileEntries(IDictionary<string, string> edited)
    {
        RefreshSharedProfile();
        int count = ProfileLearning.ConfirmNonConflicting(UserProfile, edited);
        Notify();
        return count;
    }

    internal void ResetProfileAnalysis()
    {
        if (BackupBusy || Busy) throw new ChatException("请等待当前操作完成后重新提炼。");
        SaveAnalysis(new ChatMemoryAnalysisState { AnalyzedKeys = MemoryAnalysis.AnalyzedKeys, Draft = MemoryAnalysis.Draft,
            Approved = MemoryAnalysis.Approved, ApprovedKeys = MemoryAnalysis.ApprovedKeys,
            ProfileAnalyzedKeys = new List<string>(), LastAutomaticAttemptUtc = MemoryAnalysis.LastAutomaticAttemptUtc, RequiredSummaryKey = MemoryAnalysis.RequiredSummaryKey });
        Notify();
    }

    internal string ApprovedMemorySummary { get { return ChatMemoryAnalysisBatch.ApprovedSummary(AuthorizedHistory(), MemoryAnalysis); } }

    internal bool CancelMemoryAnalysis()
    {
        if (analysisRequest == null) return false;
        analysisRequest.Cancel();
        return true;
    }

    internal void SaveApprovedSummary(string text)
    {
        if (BackupBusy) throw new ChatException("请等待当前分析结束。");
        text = (text ?? "").Trim();
        if (text.Length > ChatMemoryAnalysisBatch.SummaryLimit) throw new ChatException("摘要最多 1200 字。");
        var batch = new ChatMemoryAnalysisBatch(AuthorizedHistory(), MemoryAnalysis);
        if (text.Length > 0 && batch.Prefix.Count == 0) throw new ChatException("摘要对应的记录已经变化，请重新分析。");
        string required = ChatMemoryAnalysisBatch.LatestRevisionKey(AuthorizedHistory(), MemoryAnalysis.RequiredSummaryKey);
        if (text.Length > 0 && required != null && !batch.Prefix.Contains(required)) throw new ChatException("资料已经发生更正，请先分析包含最新更正的记录，再确认摘要。");
        var updated = new ChatMemoryAnalysisState { AnalyzedKeys = MemoryAnalysis.AnalyzedKeys, ProfileAnalyzedKeys = MemoryAnalysis.ProfileAnalyzedKeys,
            Draft = text.Length == 0 ? MemoryAnalysis.Draft : text,
            Approved = text, ApprovedKeys = text.Length > 0 ? batch.Prefix : new List<string>(), LastAutomaticAttemptUtc = MemoryAnalysis.LastAutomaticAttemptUtc,
            RequiredSummaryKey = required };
        SaveAnalysis(updated);
        Notify();
    }

    private void SaveAnalysis(ChatMemoryAnalysisState state)
    {
        storage.SaveMemoryAnalysis(CurrentConversation.Id, state);
        MemoryAnalysis = state;
    }

    internal async Task<bool> AnalyzeMemoryAsync(bool automatic = false)
    {
        if (disposed || Busy || BackupBusy) return false;
        var batch = new ChatMemoryAnalysisBatch(AuthorizedHistory(), MemoryAnalysis, CurrentOptions.ProfileLearningMode != ChatProfileLearning.Off);
        if (batch.Turns.Count == 0 || (automatic && (!CurrentOptions.AutomaticMemoryAnalysis || !batch.AutomaticDue(MemoryAnalysis, Now)))) return false;
        var settings = ConversationSettings();
        settings.Validate(true);
        string conversation = CurrentConversation.Id;
        BeginBackup(false);
        using (var request = new CancellationTokenSource())
        {
            analysisRequest = request;
            try
            {
                if (automatic)
                {
                    MemoryAnalysis.LastAutomaticAttemptUtc = Now.ToUniversalTime().ToString("o");
                    SaveAnalysis(MemoryAnalysis);
                }
                request.CancelAfter(TimeSpan.FromSeconds(settings.ActiveTimeout));
                var response = await WaitForReply(model.ReplyAsync(settings, batch.Messages(), request.Token), request.Token);
                if (disposed || CurrentConversation.Id != conversation || request.IsCancellationRequested) return false;
                var result = batch.Parse(response);
                if (batch.ProcessMemory)
                {
                    if (CurrentOptions.AutomaticMemorySave) Memory.CollectCandidates(conversation, batch.Turns, true);
                    Memory.AddAnalysisCandidates(conversation, batch, result);
                }
                bool appliedProfile = batch.ProcessProfile && CurrentOptions.ProfileLearningMode != ChatProfileLearning.Off;
                if (appliedProfile)
                {
                    RefreshSharedProfile();
                    ProfileLearning.CollectAnalysis(Character.Id, conversation, batch, result.ProfileCandidates, CurrentOptions.ProfileLearningMode, UserProfile);
                }
                SaveAnalysis(new ChatMemoryAnalysisState { AnalyzedKeys = batch.ProcessMemory ? batch.Prefix.Concat(batch.Keys).ToList() : MemoryAnalysis.AnalyzedKeys,
                    ProfileAnalyzedKeys = appliedProfile ? batch.ProfilePrefix.Concat(batch.Keys).ToList() : MemoryAnalysis.ProfileAnalyzedKeys,
                    Draft = batch.ProcessMemory ? result.Summary : MemoryAnalysis.Draft,
                    Approved = MemoryAnalysis.Approved, ApprovedKeys = MemoryAnalysis.ApprovedKeys, LastAutomaticAttemptUtc = MemoryAnalysis.LastAutomaticAttemptUtc,
                    RequiredSummaryKey = MemoryAnalysis.RequiredSummaryKey });
                return true;
            }
            finally { analysisRequest = null; EndBackup(); }
        }
    }

    internal void SaveUserProfile(ChatUserProfile profile)
    {
        var clean = profile.Normalize();
        sharedStorage.SaveUserProfile(clean);
        UserProfile = clean;
    }

    private void RefreshSharedProfile()
    {
        UserProfile = sharedStorage.LoadUserProfile();
        ProfileLearning.Reload();
    }

    internal void CollectCurrentMemoryCandidates()
    {
        CollectPersonalCandidates(history);
        Notify();
    }

    private void CollectPersonalCandidates(IEnumerable<ChatTurn> turns, bool live = false)
    {
        var records = turns.ToList();
        Memory.CollectCandidates(CurrentConversation.Id, records, CurrentOptions.AutomaticMemorySave, live);
        RefreshSharedProfile();
        ProfileLearning.CollectLocal(Character.Id, CurrentConversation.Id, records, CurrentOptions.ProfileLearningMode, UserProfile, live);
        var changed = live ? records.LastOrDefault(turn => turn.IncludedInModelHistory && !turn.IsOpening && (ChatFactRevision.FromMessage(turn.User).Count > 0 ||
            Memory.HasPendingRevision(CurrentConversation.Id, turn.Id) || ProfileLearning.HasPendingRevision(Character.Id, CurrentConversation.Id, turn.Id) ||
            UsesUserProfile && ProfileLearning.ConflictsWithMessage(UserProfile, turn.User))) : null;
        if (changed != null)
        {
            var state = MemoryAnalysis;
            SaveAnalysis(new ChatMemoryAnalysisState { AnalyzedKeys = state.AnalyzedKeys, ProfileAnalyzedKeys = state.ProfileAnalyzedKeys,
                Draft = state.Draft, Approved = state.Approved, ApprovedKeys = new List<string>(), LastAutomaticAttemptUtc = state.LastAutomaticAttemptUtc,
                RequiredSummaryKey = ChatMemoryAnalysisBatch.KeyFor(changed) });
        }
    }
}
