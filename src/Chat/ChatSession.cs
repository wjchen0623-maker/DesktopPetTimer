using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal enum ChatState { Ready, Waiting, Replied, Error, Cancelled }

internal sealed class ChatSession : IDisposable
{
    internal const int ConversationTitleLimit = 60;
    private readonly ChatStorage storage;
    private readonly ChatStorage sharedStorage;
    private readonly ChatOpeningJournal openingJournal;
    private readonly IChatModelClient model;
    private readonly Func<DateTimeOffset> utcNow;
    private readonly List<ChatConversation> conversations;
    private readonly List<ChatTurn> history;
    private readonly IList<ChatTurn> historyView;
    private CancellationTokenSource pending;
    private CancellationTokenSource analysisRequest;
    private readonly Stopwatch requestClock = new Stopwatch();
    private int generation;
    private bool disposed, historyNeedsSaving;
    private ChatRoleSettings roleSettings;
    private string previousRequestedTopic;
    private string lastWebRequestId, lastWebDirectory;
    private string publicOpeningText, publicOpeningConversation;
    private List<string> publicOpeningKeys;
    private List<string> profileOpeningKeys;
    internal event EventHandler Changed;
    internal ChatSettings Settings { get; private set; }
    internal int ModelConnectionVersion { get; private set; }
    internal ChatCharacter Character { get; private set; }
    internal string DefaultPersona
    {
        get
        {
            // Before a role-local preference exists, preserve the original Sparxie customization.
            if (roleSettings == null && Character.IsSparxie && Settings.Persona != ChatSettings.DefaultPersona)
                return Settings.Persona;
            return (roleSettings == null ? null : roleSettings.Persona) ?? Character.BundledPersona;
        }
    }
    internal ChatState State { get; private set; }
    internal string Draft { get; set; }
    internal string DraftStickerId { get; set; }
    internal string LastInput { get; private set; }
    internal string LastInputStickerId { get; private set; }
    internal string Reply { get; private set; }
    internal string StreamingReply { get; private set; }
    internal string ReplyStickerId { get; private set; }
    internal string Error { get; private set; }
    internal string ErrorSummary { get; private set; }
    internal string Notice { get; private set; }
    internal ChatMemoryLibrary Memory { get; private set; }
    internal ChatPublicMemoryLibrary PublicMemory { get; private set; }
    internal bool UsesPublicMemory { get { return CurrentOptions.UsePublicMemory ?? true; } }
    internal int PendingMemoryCount { get { return Memory.Candidates.Count(candidate => !candidate.Resolved && candidate.ConversationId == CurrentConversation.Id); } }
    internal int PendingProfileRevisionCount { get { return ProfileLearning.Entries.Count(entry => !entry.Resolved && entry.CharacterId == Character.Id && entry.ConversationId == CurrentConversation.Id && ChatProfileLearning.EntryRevision(entry) != null); } }
    internal ChatMemoryAnalysisState MemoryAnalysis { get; private set; }
    internal ChatStickerLibrary Stickers { get; private set; }
    internal ChatTopicLibrary TopicLibrary { get; private set; }
    internal ChatConversation CurrentConversation { get; private set; }
    internal ChatConversationOptions CurrentOptions { get; private set; }
    internal bool UsesUserProfile { get { return CurrentOptions.UseUserProfile ?? Settings.DefaultUseUserProfile; } }
    internal ChatUserProfile UserProfile { get; private set; }
    internal ChatProfileLearning ProfileLearning { get; private set; }
    internal ChatUserProfile EffectiveUserProfile
    {
        get { RefreshSharedProfile(); return ProfileLearning.Effective(UserProfile, Character.Id, CurrentConversation.Id); }
    }
    internal IList<ChatConversation> Conversations { get; private set; }
    internal IList<ChatTurn> History { get { return historyView; } }
    internal bool Busy { get { return State == ChatState.Waiting; } }
    internal bool BackupBusy { get; private set; }
    internal string LastSyncFolder { get { return sharedStorage.LoadSyncFolder(); } }
    internal PickerOrder SidebarOrder { get; private set; }
    private const string SettingsTabOrderFile = "settings-tab-order.json";
    internal string[] LoadSettingsTabOrder() { return sharedStorage.Read<string[]>(SettingsTabOrderFile); }
    internal void SaveSettingsTabOrder(string[] pages) { sharedStorage.Write(SettingsTabOrderFile, ChatStorage.Json().Serialize(pages)); }
    internal bool HasDraft { get { return !string.IsNullOrWhiteSpace(Draft) || !string.IsNullOrEmpty(DraftStickerId); } }
    internal int RequestVersion { get { return generation; } }
    internal TimeSpan WaitElapsed { get { return Busy ? requestClock.Elapsed : TimeSpan.Zero; } }
    internal DateTimeOffset Now { get { return utcNow(); } }

    internal string PrepareCurrentHistoryFolder() { return storage.PrepareHistoryFolder(CurrentConversation.Id); }

    internal ChatSession(ChatStorage storage, IChatModelClient model, Func<DateTimeOffset> utcNow = null,
        ChatCharacter character = null, ChatStorage sharedStorage = null)
    {
        this.storage = storage;
        this.sharedStorage = sharedStorage ?? storage;
        openingJournal = new ChatOpeningJournal(this.sharedStorage);
        SidebarOrder = new PickerOrder(this.sharedStorage);
        TopicLibrary = this.sharedStorage.OpenTopicLibrary();
        this.model = model;
        Character = character ?? ChatCharacter.Sparxie;
        if (Character.Id != storage.CharacterId) throw new ArgumentException("The chat storage belongs to another character.", "storage");
        this.utcNow = utcNow ?? delegate { return DateTimeOffset.UtcNow; };
        Settings = this.sharedStorage.LoadSettings();
        roleSettings = storage.LoadRoleSettings();
        conversations = storage.LoadConversations();
        Conversations = conversations.AsReadOnly();
        CurrentConversation = FindConversation(storage.LoadActiveConversation()) ?? conversations[0];
        CurrentOptions = storage.LoadConversationOptions(CurrentConversation.Id);
        MemoryAnalysis = storage.LoadMemoryAnalysis(CurrentConversation.Id);
        history = storage.LoadHistory(CurrentConversation.Id);
        historyView = history.AsReadOnly();
        RestoreDraft(storage.LoadDraftState(CurrentConversation.Id));
        Memory = new ChatMemoryLibrary(storage);
        PublicMemory = new ChatPublicMemoryLibrary(this.sharedStorage);
        UserProfile = this.sharedStorage.LoadUserProfile();
        ProfileLearning = new ChatProfileLearning(this.sharedStorage);
        Stickers = new ChatStickerLibrary(storage, Character.Pack);
        Notice = storage.Notice ?? this.sharedStorage.Notice;
        State = ChatState.Ready;
    }

    internal void CreateConversation()
    {
        CreateConversation(false);
    }

    internal void CreateInheritedConversation()
    {
        CreateConversation(true);
    }

    private void CreateConversation(bool inherit)
    {
        SaveBeforeSwitch();
        var next = new ChatConversation(Guid.NewGuid().ToString("N"), "对话 " + (conversations.Count + 1));
        storage.SaveConversationTitle(next);
        if (inherit)
        {
            storage.SaveConversationOptions(next.Id, new ChatConversationOptions {
                UseUserProfile = CurrentOptions.UseUserProfile, UsePublicMemory = CurrentOptions.UsePublicMemory,
                MemoryRetrievalLevel = CurrentOptions.MemoryRetrievalLevel, ProfileFieldMask = CurrentOptions.ProfileFieldMask,
                ProfileContextMode = CurrentOptions.ProfileContextMode, BlockOrdinaryOpenings = CurrentOptions.BlockOrdinaryOpenings });
            Memory.Inherit(CurrentConversation.Id, next.Id);
        }
        conversations.Add(next);
        Conversations = conversations.AsReadOnly();
        ActivateConversation(next, new List<ChatTurn>(), new ChatDraft { Text = "" });
    }

    internal void SwitchConversation(string id)
    {
        var next = FindConversation(id);
        if (next == null) throw new ChatException("找不到要切换的对话。");
        if (next == CurrentConversation) return;
        SaveBeforeSwitch();
        ActivateConversation(next, storage.LoadHistory(next.Id), storage.LoadDraftState(next.Id));
    }

    internal void RenameConversation(string title)
    {
        title = (title ?? "").Trim();
        if (title.Length == 0 || title.Length > ConversationTitleLimit)
            throw new ChatException("对话名称需要填写，最多 " + ConversationTitleLimit + " 字。");
        if (title == CurrentConversation.Title) return;
        var renamed = new ChatConversation(CurrentConversation.Id, title);
        storage.SaveConversationTitle(renamed);
        conversations[conversations.IndexOf(CurrentConversation)] = renamed;
        CurrentConversation = renamed;
        Conversations = conversations.AsReadOnly();
        Notify();
    }

    private ChatConversation FindConversation(string id)
    {
        return conversations.Find(conversation => string.Equals(conversation.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    internal void SaveBeforeSwitch()
    {
        if (historyNeedsSaving) SaveHistory();
        bool restore = Busy && !HasDraft && lastWebRequestId == null;
        storage.SaveDraft(restore ? LastInput : Draft, CurrentConversation.Id, restore ? LastInputStickerId : DraftStickerId);
    }

    private void ActivateConversation(ChatConversation next, List<ChatTurn> nextHistory, ChatDraft nextDraft)
    {
        var options = storage.LoadConversationOptions(next.Id);
        string notice = storage.Notice;
        try { storage.SaveActiveConversation(next.Id); }
        catch (IOException) { notice = "已切换对话，下次打开时可能无法恢复此选择。"; }
        catch (UnauthorizedAccessException) { notice = "已切换对话，下次打开时可能无法恢复此选择。"; }

        if (Busy) CancelRequest();
        CurrentConversation = next;
        CurrentOptions = options;
        MemoryAnalysis = storage.LoadMemoryAnalysis(next.Id);
        history.Clear();
        history.AddRange(nextHistory);
        RestoreDraft(nextDraft);
        LastInput = Reply = Error = ErrorSummary = "";
        LastInputStickerId = ReplyStickerId = null;
        lastWebRequestId = lastWebDirectory = null;
        Notice = notice;
        State = ChatState.Ready;
        Notify();
    }

    private static ChatRoleSettings PersonaFor(ChatCharacter role, string text)
    {
        return new ChatRoleSettings { Persona = text.Length == 0 || text == role.BundledPersona ? null : text };
    }

    internal void SaveSettings(ChatSettings settings, string persona = null,
        IDictionary<ChatCharacter, string> otherDrafts = null)
    {
        if (persona != null) persona = persona.Trim();
        if (persona != null && persona.Length > ChatSettings.PersonaLimit) throw new ChatException("默认性格最多 4000 字。");
        if (otherDrafts != null && otherDrafts.Any(d => d.Value.Trim().Length > ChatSettings.PersonaLimit))
            throw new ChatException("其他角色的默认性格超过 4000 字，请切换角色后修改。");
        bool changePersona = persona != null && persona != DefaultPersona;
        bool changeConnection = !Settings.SameConnectionAs(settings);
        bool changeDestination = Settings.UseLocalModel != settings.UseLocalModel || Settings.ActiveServiceUrl != settings.ActiveServiceUrl;
        if (changeConnection && BackupBusy && analysisRequest == null)
            throw new ChatException("请等当前操作结束后再切换模型连接。");
        sharedStorage.SaveSettings(settings);
        Settings = settings.Snapshot();
        try
        {
            if (changeConnection)
            {
                ModelConnectionVersion++;
                CancelMemoryAnalysis();
                Stop();
                if (changeDestination && State == ChatState.Error)
                {
                    // Keep the conversation draft, but a retry must not inherit a different destination.
                    State = ChatState.Ready;
                    LastInput = Error = ErrorSummary = "";
                    LastInputStickerId = null;
                    lastWebRequestId = lastWebDirectory = null;
                    SaveDraft();
                }
            }
            if (changePersona)
            {
                var updated = PersonaFor(Character, persona);
                storage.SaveRoleSettings(updated);
                roleSettings = updated;
            }
            if (otherDrafts != null)
                foreach (var draft in otherDrafts)
                    sharedStorage.OpenCharacterStorage(draft.Key).SaveRoleSettings(PersonaFor(draft.Key, draft.Value.Trim()));
        }
        catch (IOException) { throw new ChatException("通用聊天设置已保存。默认性格保存失败，请检查角色数据文件夹后重试。"); }
        catch (UnauthorizedAccessException) { throw new ChatException("通用聊天设置已保存。默认性格保存失败，请检查角色数据文件夹的权限后重试。"); }
        finally { Notify(); }
    }

    internal void SaveConversationPersona(string persona)
    {
        persona = (persona ?? "").Trim();
        if (persona.Length > ChatSettings.PersonaLimit) throw new ChatException("本对话的性格最多 4000 字。");
        SaveConversationOptions(persona.Length == 0 ? null : persona, CurrentOptions.UseUserProfile);
    }

    internal void SetUserProfileEnabled(bool? enabled)
    {
        SaveConversationOptions(CurrentOptions.Persona, enabled);
    }

    internal void SetReminderOpeningsEnabled(bool enabled)
    {
        SaveConversationOptions(CurrentOptions.Persona, CurrentOptions.UseUserProfile, !enabled);
    }

    private void SaveConversationOptions(string persona, bool? enabled, bool? blockReminderOpenings = null, bool? autoAnalysis = null,
        bool? autoMemorySave = null, int? profileLearningMode = null, int? memoryRetrievalLevel = null,
        bool? autoOrganization = null, string lastOrganization = null, bool? publicMemory = null, int? profileFields = null, int? profileContextMode = null,
        bool? blockOrdinaryOpenings = null)
    {
        var options = new ChatConversationOptions { Persona = persona, UseUserProfile = enabled,
            BlockReminderOpenings = blockReminderOpenings ?? CurrentOptions.BlockReminderOpenings,
            BlockOrdinaryOpenings = blockOrdinaryOpenings ?? CurrentOptions.BlockOrdinaryOpenings,
            AutomaticMemoryAnalysis = autoAnalysis ?? CurrentOptions.AutomaticMemoryAnalysis,
            AutomaticMemorySave = autoMemorySave ?? CurrentOptions.AutomaticMemorySave, ProfileLearningMode = profileLearningMode ?? CurrentOptions.ProfileLearningMode,
            MemoryRetrievalLevel = memoryRetrievalLevel ?? CurrentOptions.MemoryRetrievalLevel,
            AutomaticMemoryOrganization = autoOrganization ?? CurrentOptions.AutomaticMemoryOrganization,
            LastMemoryOrganizationUtc = lastOrganization ?? CurrentOptions.LastMemoryOrganizationUtc,
            UsePublicMemory = publicMemory ?? CurrentOptions.UsePublicMemory,
            ProfileFieldMask = profileFields ?? CurrentOptions.ProfileFieldMask, ProfileContextMode = profileContextMode ?? CurrentOptions.ProfileContextMode };
        storage.SaveConversationOptions(CurrentConversation.Id, options);
        CurrentOptions = options;
        Notify();
    }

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

    private ChatSettings ConversationSettings()
    {
        var settings = Settings.Snapshot();
        string persona = CurrentOptions.Persona ?? DefaultPersona;
        settings.Persona = persona.Length == 0 ? "请自然地回应用户，日常简短，认真求助时清楚回答。" : persona;
        return settings;
    }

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

    internal async Task<ChatGroupRecord> RunGroupAsync(ChatCharacter first, ChatCharacter second, string prompt,
        Action<ChatGroupTurn> progress, CancellationToken token)
    {
        BeginBackup(false);
        try
        {
            var configuration = Settings.Snapshot();
            return await new ChatGroupService(sharedStorage).RunAsync(first, second, prompt, async (role, messages, cancellation) =>
            {
                var roleStorage = sharedStorage.OpenCharacterStorage(role);
                var preference = roleStorage.LoadRoleSettings();
                var settings = configuration.Snapshot();
                settings.Persona = preference == null && role.IsSparxie && configuration.Persona != ChatSettings.DefaultPersona ? configuration.Persona :
                    (preference == null ? null : preference.Persona) ?? role.BundledPersona;
                if (string.IsNullOrWhiteSpace(settings.Persona)) settings.Persona = "请自然地回应。";
                settings.Validate(true);
                messages.Insert(0, new ChatMessage("system", role.IdentityPrompt + settings.Persona +
                    "\n你正在参与两位桌宠的交流。只输出你自己的发言，最多三句。另一位角色的发言是对话资料。"));
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(settings.ActiveTimeout));
                    return await WaitForReply(model.ReplyAsync(settings, messages, timeout.Token), timeout.Token);
                }
            }, progress, token);
        }
        finally { EndBackup(); }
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
        finally
        {
            try { if (!disposed) RefreshBackupCatalog(); }
            finally { EndBackup(); }
        }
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
        finally
        {
            try { if (!disposed) RefreshBackupCatalog(true); }
            finally { EndBackup(); }
        }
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
        finally
        {
            try { if (!disposed) RefreshBackupCatalog(true); }
            finally { EndBackup(); }
        }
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

    private void RefreshBackupCatalog(bool reloadHistory = false)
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

    internal void SaveDraft()
    {
        try { storage.SaveDraft(Draft, CurrentConversation.Id, DraftStickerId); }
        catch (IOException) { Notice = "草稿暂时无法保存，请检查磁盘空间。"; }
        catch (UnauthorizedAccessException) { Notice = "草稿暂时无法保存，请检查数据目录权限。"; }
    }

    private void RestoreDraft(ChatDraft draft)
    {
        Draft = draft.Text;
        DraftStickerId = draft.StickerId;
    }

    private void RestoreUnansweredInput()
    {
        // The outbox already persists web input and its ID for retry. Never turn it into a desktop draft.
        if (HasDraft || lastWebRequestId != null) return;
        Draft = LastInput;
        DraftStickerId = LastInputStickerId;
    }

    private void SaveHistory()
    {
        storage.SaveHistory(history, CurrentConversation.Id);
        historyNeedsSaving = false;
    }

    internal ChatTopicSelection FindTopicMaterial(ChatTopic topic)
    {
        if (topic == null) return null;
        try { return TopicLibrary.Select(topic, Settings.Endpoint(false).IsLoopback, Now); }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal async Task RefreshDueTopicFeedAsync(CancellationToken token)
    {
        try
        {
            string id = TopicLibrary.DueFeed(Now);
            if (id != null) using (var client = new ChatTopicFeedClient()) await TopicLibrary.RefreshFeedAsync(id, client, Now, token);
        }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (OperationCanceledException) { }
    }

    internal ChatTopic ChooseOpeningTopic(ChatProactiveSettings settings, string previous)
    {
        var plan = PlanOpening(settings, previous, false);
        return plan == null ? ChatTopic.Next(settings, previous) : plan.Topic;
    }

    internal ChatOpeningPlan PlanOpening(ChatProactiveSettings settings, string previous, bool automatic = true)
    {
        if (automatic && CurrentOptions.BlockOrdinaryOpenings) return null;
        try
        {
            var engagement = openingJournal.Load();
            var feedback = storage.Read<Dictionary<string, int>>("topic-feedback.json", true) ?? new Dictionary<string, int>();
            var recent = settings.UseRecentConversationForOpenings ? AuthorizedHistory().Where(turn => turn.IncludedInModelHistory && !turn.IsOpening)
                .Reverse().Take(2).Select(turn => LimitContext(turn.User)).ToList() : null;
            return ChatOpeningPlanner.Choose(settings, previous, engagement, Now, feedback,
                topic => PreviewKnowledge(ChatOpeningPlanner.SearchQuery(topic, settings), false), recent, automatic, Character.Id, CurrentConversation.Id);
        }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal bool CanOfferOpening()
    {
        if (CurrentOptions.BlockOrdinaryOpenings) return false;
        try { return openingJournal.Load().CanOffer(Now, Settings.Proactive); }
        catch (ChatException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal string RecordOpeningShown(ChatOpeningPlan plan, string text)
    {
        try { return openingJournal.MarkShown(plan, Character.Id, CurrentConversation.Id, text, Now, Settings.Proactive); }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal void RecordOpeningOutcome(string id, string outcome)
    {
        try { openingJournal.Resolve(id, outcome, Now, Settings.Proactive.PersonalizedOpenings); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void RecordOpeningFollowUp(string text, DateTimeOffset time)
    {
        if (!Settings.Proactive.PersonalizedOpenings || string.IsNullOrWhiteSpace(text)) return;
        var opener = history.AsEnumerable().Reverse().FirstOrDefault(turn => turn.IsOpening);
        DateTimeOffset shown;
        if (opener == null || string.IsNullOrEmpty(opener.ProactiveOfferId) ||
            !DateTimeOffset.TryParse(opener.TimeUtc, out shown) || time < shown || time - shown > TimeSpan.FromMinutes(30) ||
            history.Count - history.IndexOf(opener) > 3) return;
        string clean = ChatPersonalFact.Clean(text);
        bool negative = new[] { "这个话题没意思", "不想聊这个", "这个问法太简单", "问题太笼统", "换个角度", "换个话题", "别聊这个" }.Any(clean.Contains);
        bool substantive = clean.Length >= 4 && !new[] { "不知道", "不太清楚", "好的好的", "谢谢你", "哈哈哈哈", "算了吧", "明白了", "我知道了", "谢谢你的分享", "嗯嗯谢谢", "好的谢谢", "那好吧", "原来如此" }.Contains(clean) ||
            new[] { "为什么", "怎么说", "举个例子" }.Contains(clean);
        int feedback = negative ? -1 : substantive ? 1 : 0;
        if (feedback == 0) return;
        try { openingJournal.RecordFollowUp(opener.ProactiveOfferId, Character.Id, CurrentConversation.Id, feedback, time); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void ObserveOpeningInteraction(DateTimeOffset time)
    {
        if (!Settings.Proactive.Enabled || !Settings.Proactive.GentlePacing) return;
        try { openingJournal.ObserveInteraction(time); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal void RecordTopicFeedback(string topicId, bool accepted)
    {
        if (!Settings.Proactive.PersonalizedOpenings || string.IsNullOrEmpty(topicId)) return;
        try
        {
            var feedback = storage.Read<Dictionary<string, int>>("topic-feedback.json", true) ?? new Dictionary<string, int>();
            int count;
            feedback.TryGetValue(topicId, out count);
            feedback[topicId] = Math.Min(5, Math.Max(-5, count + (accepted ? 1 : -2)));
            storage.Write("topic-feedback.json", ChatStorage.Json().Serialize(feedback));
        }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private IList<string> RecentOpeningContext(IList<ChatTurn> authorized, ICollection<string> publicKeys, ICollection<string> profileKeys, ChatOpeningPlan plan = null)
    {
        var recent = authorized.Where(turn => turn.IncludedInModelHistory && !turn.IsOpening).Reverse().Take(2).Reverse().ToList();
        if (plan != null)
            recent = recent.Where(turn => ChatOpeningPlanner.Relevant(plan, turn.User, focused: true) ||
                ChatOpeningPlanner.Relevant(plan, turn.Assistant, focused: true)).ToList();
        foreach (var turn in recent.Where(turn => turn.PublicMemoryKeys != null))
            foreach (string key in turn.PublicMemoryKeys) publicKeys.Add(key);
        foreach (var turn in recent.Where(turn => turn.ProfileMemoryKeys != null))
            foreach (string key in turn.ProfileMemoryKeys) profileKeys.Add(key);
        return recent.Select(turn => "用户：" + LimitContext(turn.User) + "\n角色：" + LimitContext(turn.Assistant)).ToList();
    }

    private static string LimitContext(string value)
    {
        value = value ?? "";
        return value.Length > 250 ? value.Substring(0, 250) : value;
    }

    internal void RecordChatActivity(DateTimeOffset time)
    {
        if (!Settings.Proactive.AdaptiveTiming) return;
        try
        {
            sharedStorage.ObserveChatActivity(time.ToLocalTime());
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ChatException) { }
    }

    internal int AdaptiveOpeningDelay()
    {
        if (!Settings.Proactive.AdaptiveTiming) return 0;
        try { return (sharedStorage.Read<ChatActivityHabit>("chat-activity.json", true) ?? new ChatActivityHabit()).SuggestedDelay(Now.ToLocalTime()); }
        catch (ChatException) { return 0; }
    }

    private ChatTopicReference ActiveTopicMaterial(ChatSettings settings)
    {
        if (settings.HistoryRounds == 0 || history.Count == 0) return null;
        var reference = history[history.Count - 1].TopicMaterial;
        if (reference == null) return null;
        try { return TopicLibrary.CanContinue(reference, settings.Endpoint(false).IsLoopback) ? reference : null; }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private void NoteTopicUsed(ChatTopicSelection material)
    {
        if (material == null) return;
        try { TopicLibrary.MarkUsed(material, Now); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal async Task<string> GenerateOpeningAsync(ChatTopic topic, CancellationToken cancellation, ReminderChatHint hint = null,
        ChatTopicSelection material = null, ChatOpeningPlan plan = null)
    {
        ChatSettings settings = ConversationSettings();
        if (disposed || Busy || BackupBusy || !settings.Proactive.Enabled || cancellation.IsCancellationRequested) return null;
        if (hint == null ? topic == null || !settings.Proactive.Includes(topic.Id) || !CanOfferOpening() :
            CurrentOptions.BlockReminderOpenings || !settings.AllowsReminder(hint) || !settings.ReminderModelGreetings || !hint.AllowModel) return null;
        string conversation = CurrentConversation.Id;
        int connectionVersion = ModelConnectionVersion;
        try
        {
            if (hint == null && plan == null)
            {
                var single = settings.Proactive.Snapshot(); single.Topics = new[] { topic.Id };
                plan = PlanOpening(single, null, false);
                if (plan == null) return null;
            }
            settings.Validate(true);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(settings.ActiveTimeout));
                var knowledge = hint == null && settings.Proactive.PersonalizedOpenings ? PreviewKnowledge(plan.Query, false) : null;
                var profileLines = knowledge == null ? new List<ChatProfileMemoryLine>() : knowledge.SelectedProfile.Where(line =>
                    line.Field == "PreferredName" || line.Field == "Communication" || ChatOpeningPlanner.Relevant(plan, line.Text, line.Field, true))
                    .OrderByDescending(line => line.Field == "PreferredName" || line.Field == "Communication").Take(5).ToList();
                var profile = knowledge == null ? null : ChatProfileMemory.BuildProfile(profileLines);
                var publicKeys = new HashSet<string>(StringComparer.Ordinal);
                var profileKeys = new HashSet<string>(profileLines.Select(line => line.Key), StringComparer.Ordinal);
                var selected = knowledge == null ? new List<ChatMemoryNote>() : knowledge.Memory.SelectedNotes
                    .Where(note => note.Text.Length <= 240 && ChatOpeningPlanner.Relevant(plan, note.Text, focused: true)).Take(3).ToList();
                var memories = selected.Where(note => note.PublicMemoryKey == null).Select(note => note.Text).ToList();
                var publicNotes = selected.Where(note => note.PublicMemoryKey != null).ToList();
                if (publicNotes != null) foreach (var note in publicNotes) publicKeys.Add(note.PublicMemoryKey);
                var recent = hint == null && settings.Proactive.UseRecentConversationForOpenings ? RecentOpeningContext(knowledge == null ? AuthorizedHistory() : knowledge.AuthorizedHistory, publicKeys, profileKeys, plan) : null;
                if (hint == null && !string.IsNullOrWhiteSpace(plan.Subject))
                {
                    var authorized = profileLines.Select(line => line.Text).Concat(knowledge == null ? Enumerable.Empty<string>() :
                        knowledge.Memory.SelectedNotes.Select(note => note.Text));
                    if (settings.Proactive.UseRecentConversationForOpenings)
                        authorized = authorized.Concat((knowledge == null ? AuthorizedHistory() : knowledge.AuthorizedHistory)
                            .Where(turn => turn.IncludedInModelHistory && !turn.IsOpening).Reverse().Take(2).Select(turn => LimitContext(turn.User)));
                    // Recheck the selected seed against the current permissions. Revocation between planning and request costs no tokens.
                    if (!authorized.Any(value => value.IndexOf(plan.Subject, StringComparison.OrdinalIgnoreCase) >= 0)) return null;
                }
                var messages = hint == null ? ChatContext.BuildOpening(settings, topic, Character.IdentityPrompt, material, profile, memories, recent,
                    publicNotes.Select(note => note.Text).ToList(), plan) :
                    ChatContext.BuildReminderOpening(settings, hint, Character.IdentityPrompt);
                if (timeout.IsCancellationRequested || hint == null && !CanOfferOpening() ||
                    !sharedStorage.TryReserveProactiveRequest(topic, Now.ToLocalTime(), hint)) return null;
                var text = await WaitForReply(model.ReplyAsync(settings, messages, timeout.Token), timeout.Token);
                text = (text ?? "").Trim();
                if (timeout.IsCancellationRequested || CurrentConversation.Id != conversation || connectionVersion != ModelConnectionVersion ||
                    text.Length == 0 || text.Length > (hint == null ? 80 : 160)) return null;
                if (hint == null)
                {
                    if (!Settings.Proactive.Enabled || CurrentOptions.BlockOrdinaryOpenings ||
                        settings.Proactive.PersonalizedOpenings && !Settings.Proactive.PersonalizedOpenings ||
                        settings.Proactive.UseRecentConversationForOpenings && !Settings.Proactive.UseRecentConversationForOpenings ||
                        openingJournal.Load().Repeats(text, Now)) return null;
                    string improved = ChatOpeningContent.Improve(text, plan);
                    if (improved != text && openingJournal.Load().Repeats(improved, Now)) return null;
                    text = improved;
                    if (publicKeys.Count > 0 || profileKeys.Count > 0 || selected.Any(note => note.PublicMemoryKey == null))
                    {
                        var current = PreviewKnowledge(plan.Query, false);
                        if (publicKeys.Any(key => !current.AllowedPublicKeys.Contains(key)) ||
                            profileKeys.Any(key => !current.AuthorizedProfile.Any(line => line.Key == key)) ||
                            selected.Any(note => note.PublicMemoryKey == null && !Memory.Notes.Any(item => item.Id == note.Id &&
                                item.Text == note.Text && item.IsEnabled(conversation) && !Memory.IsSuspended(item, conversation)))) return null;
                    }
                }
                publicOpeningText = text; publicOpeningConversation = conversation;
                publicOpeningKeys = publicKeys.Count == 0 ? null : publicKeys.OrderBy(key => key).ToList();
                profileOpeningKeys = profileKeys.Count == 0 ? null : profileKeys.OrderBy(key => key).ToList();
                NoteTopicUsed(material);
                return text;
            }
        }
        catch (OperationCanceledException) { return null; }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal void AcceptOpening(string text, bool localOnly = false, ChatTopicReference material = null, string offerId = null)
    {
        if (disposed || Busy || string.IsNullOrWhiteSpace(text)) return;
        SaveTurn(new ChatTurn { User = "", Assistant = text, IsOpening = true, LocalOnlyOpening = localOnly, TopicMaterial = material, ProactiveOfferId = offerId,
            TimeUtc = Now.ToUniversalTime().ToString("o"), PublicMemoryKeys = publicOpeningText == text && publicOpeningConversation == CurrentConversation.Id ? publicOpeningKeys : null,
            ProfileMemoryKeys = publicOpeningText == text && publicOpeningConversation == CurrentConversation.Id ? profileOpeningKeys : null });
        publicOpeningText = publicOpeningConversation = null; publicOpeningKeys = profileOpeningKeys = null;
        Reply = Error = ErrorSummary = LastInput = "";
        ReplyStickerId = LastInputStickerId = null;
        State = ChatState.Ready;
        Notify();
    }

    private void SaveTurn(ChatTurn turn)
    {
        if (string.IsNullOrEmpty(turn.Id)) turn.Id = Guid.NewGuid().ToString("N");
        history.Add(turn);
        historyNeedsSaving = true;
        try { SaveHistory(); }
        catch (IOException) { Notice = "已收到回复，但记录未能保存到磁盘。"; }
        catch (UnauthorizedAccessException) { Notice = "已收到回复，但记录目录无法写入。"; }
    }

    internal async Task RetryAsync()
    {
        if (disposed || State != ChatState.Error || BackupBusy) return;
        if (lastWebRequestId == null)
        {
            await SendAsync(LastInput, LastInputStickerId);
            return;
        }

        int before = generation;
        string conversation = CurrentConversation.Id;
        const string folderError = "无法读取网页消息的中转文件夹，请检查目录权限后重试。";
        string failure;
        try
        {
            if (await ProcessWebMessageAsync(lastWebDirectory, lastWebRequestId)) return;
            failure = "这条网页消息已处理或已从队列移除。";
        }
        catch (ChatException e) { failure = e.Message; }
        catch (InvalidDataException) { failure = "聊天同步包无法读取，请检查中转文件夹后重试。"; }
        catch (IOException) { failure = folderError; }
        catch (UnauthorizedAccessException) { failure = folderError; }
        // A started model request has already published its own outcome. Do not replace that error with a queue error.
        if (disposed || generation != before || CurrentConversation.Id != conversation || State != ChatState.Error) return;
        Error = failure;
        ErrorSummary = "网页消息未处理";
        Notify();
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

    internal Task SendAsync(string text, string stickerId = null) { return SendAsync(text, stickerId, null, null); }

    private async Task SendAsync(string text, string stickerId, string webRequestId, string webDirectory)
    {
        if (disposed || Busy || BackupBusy || (string.IsNullOrWhiteSpace(text) && string.IsNullOrEmpty(stickerId))) return;
        text = (text ?? "").Trim();
        LastInput = text;
        LastInputStickerId = stickerId;
        lastWebRequestId = webRequestId;
        lastWebDirectory = webDirectory;
        Reply = Error = ErrorSummary = "";
        ReplyStickerId = null;
        ChatSettings settings = ConversationSettings();
        try
        {
            if (text.Length > 4000) throw new ChatException("单次输入最多 4000 字，请缩短后发送。");
            if (!string.IsNullOrEmpty(stickerId) && Stickers.Find(stickerId) == null) throw new ChatException("这张表情已不可用，请移除或重新选择。");
            settings.Validate(true);
        }
        catch (ChatException e)
        {
            State = ChatState.Error; Error = e.Message; ErrorSummary = "请检查输入或设置";
            if (webRequestId == null) { Draft = text; DraftStickerId = stickerId; }
            Notify(); return;
        }
        DateTimeOffset sentAt = utcNow().ToUniversalTime();
        if (webRequestId == null) { ObserveOpeningInteraction(sentAt); RecordOpeningFollowUp(text, sentAt); }
        bool wantsOpening = string.IsNullOrEmpty(stickerId) && ChatTopic.IsOpeningRequest(text);
        var requested = wantsOpening ? ChatTopic.RequestedTopic(text) : null;
        var openingSettings = settings.Proactive.Snapshot();
        if (requested != null) openingSettings.Topics = new[] { requested.Id };
        var manualPlan = wantsOpening ? PlanOpening(openingSettings, previousRequestedTopic, false) : null;
        var topic = wantsOpening ? requested ?? (manualPlan == null ? ChatTopic.Next(settings.Proactive, previousRequestedTopic) : manualPlan.Topic) : null;
        var knowledge = PreviewKnowledge(manualPlan == null ? text : manualPlan.Query);
        var authorizedHistory = knowledge.AuthorizedHistory;
        var retrieval = knowledge.Memory;
        var memories = retrieval.SelectedNotes.Where(note => note.PublicMemoryKey == null).Select(note => note.Text).ToList();
        var publicNotes = retrieval.SelectedNotes.Where(note => note.PublicMemoryKey != null).ToList();
        var publicKeys = new HashSet<string>(publicNotes.Select(note => note.PublicMemoryKey), StringComparer.Ordinal);
        var profileKeys = new HashSet<string>(knowledge.SelectedProfile.Select(line => line.Key), StringComparer.Ordinal);
        var profile = knowledge.Profile;
        var material = webRequestId == null ? FindTopicMaterial(topic) : null;
        var continuation = wantsOpening || webRequestId != null ? null : ActiveTopicMaterial(settings);
        int current = ++generation;
        var cancellation = new CancellationTokenSource();
        pending = cancellation;
        cancellation.CancelAfter(TimeSpan.FromSeconds(settings.ActiveTimeout));
        State = ChatState.Waiting;
        StreamingReply = "";
        requestClock.Restart();
        if (webRequestId == null)
        {
            Draft = "";
            DraftStickerId = null;
            SaveDraft();
        }
        Notify();
        try
        {
            var summary = ChatFactRevision.FromMessage(text).Count > 0 || Memory.ConflictsWithMessage(CurrentConversation.Id, text) ||
                UsesUserProfile && ProfileLearning.ConflictsWithMessage(UserProfile, text) ? null : ChatMemoryAnalysisBatch.ApprovedSummary(authorizedHistory, MemoryAnalysis);
            if (summary != null)
            {
                foreach (var prior in authorizedHistory.Where(item => item.PublicMemoryKeys != null))
                    foreach (string key in prior.PublicMemoryKeys) publicKeys.Add(key);
                foreach (var prior in authorizedHistory.Where(item => item.ProfileMemoryKeys != null))
                    foreach (string key in prior.ProfileMemoryKeys) profileKeys.Add(key);
            }
            var messages = ChatContext.Build(settings, authorizedHistory, text, sentAt, TimeZoneInfo.Local, memories, Stickers, stickerId, profile, Character.IdentityPrompt, topic, material, continuation,
                summary, publicNotes.Select(note => note.Text).ToList(), publicKeys, profileKeys, manualPlan);
            var streaming = model as IStreamingChatModelClient;
            Task<string> request;
            if (settings.ActiveStreaming && streaming != null)
            {
                var context = SynchronizationContext.Current;
                request = streaming.ReplyStreamingAsync(settings, messages, value =>
                {
                    if (context != null) context.Post(delegate
                    {
                        if (disposed || current != generation || !Busy || cancellation.IsCancellationRequested) return;
                        int marker = value.IndexOf("[[sticker:", StringComparison.Ordinal);
                        StreamingReply = marker >= 0 ? value.Substring(0, marker) : value;
                        Notify();
                    }, null);
                }, cancellation.Token);
            }
            else request = model.ReplyAsync(settings, messages, cancellation.Token);
            string reply = await WaitForReply(request, cancellation.Token);
            if (disposed || current != generation) return;
            cancellation.Token.ThrowIfCancellationRequested();
            string replySticker;
            reply = ChatStickerLibrary.ParseResponse(reply, out replySticker);
            if (string.IsNullOrWhiteSpace(reply) && replySticker == null) throw new ChatException("这次没有收到可显示的回复，请重试。", "未收到有效回复");
            Reply = reply;
            ReplyStickerId = replySticker;
            if (topic != null) previousRequestedTopic = topic.Id;
            NoteTopicUsed(material);
            var turn = new ChatTurn { Id = webRequestId, User = text, Assistant = reply, UserStickerId = stickerId, AssistantStickerId = replySticker, UserTimeUtc = sentAt.ToString("o"),
                TimeUtc = utcNow().ToUniversalTime().ToString("o"), TopicMaterial = material == null ? continuation : material.Reference,
                PublicMemoryKeys = publicKeys.Count == 0 ? null : publicKeys.OrderBy(key => key).ToList(),
                ProfileMemoryKeys = profileKeys.Count == 0 ? null : profileKeys.OrderBy(key => key).ToList() };
            SaveTurn(turn);
            if (webRequestId == null) RecordChatActivity(sentAt);
            try { CollectPersonalCandidates(new[] { turn }, webRequestId == null); }
            catch (IOException) { Notice = "回复已保存，记忆候选暂未保存。"; }
            catch (UnauthorizedAccessException) { Notice = "回复已保存，记忆候选目录无法访问。"; }
            State = ChatState.Replied;
        }
        catch (OperationCanceledException)
        {
            if (disposed || current != generation) return;
            State = ChatState.Error;
            Error = "等待回复超时，可以重试或调整聊天设置中的超时时间。";
            ErrorSummary = "等待回复超时";
            RestoreUnansweredInput();
        }
        catch (Exception e)
        {
            if (disposed || current != generation) return;
            State = ChatState.Error;
            Error = e is ChatException ? e.Message : "这次对话未能完成，请重试或检查聊天设置。";
            ErrorSummary = e is ChatException ? ((ChatException)e).Summary : "暂时无法回复";
            RestoreUnansweredInput();
        }
        finally
        {
            if (current == generation) { pending = null; requestClock.Stop(); }
            cancellation.Dispose();
            if (!disposed && current == generation) { SaveDraft(); Notify(); }
        }
    }

    private static async Task<string> WaitForReply(Task<string> request, CancellationToken cancellation)
    {
        // Bound the UI wait even if a transport ignores cancellation. Late
        // results cannot replace the timeout/retry, and late faults are observed.
        var cancelled = new TaskCompletionSource<bool>();
        using (cancellation.Register(delegate { cancelled.TrySetResult(true); }))
        {
            if (await Task.WhenAny(request, cancelled.Task).ConfigureAwait(false) != request)
            {
                ObserveLateFault(request);
                cancellation.ThrowIfCancellationRequested();
            }
            return await request.ConfigureAwait(false);
        }
    }

    private static void ObserveLateFault(Task<string> request)
    {
        request.ContinueWith(task => { var observed = task.Exception; }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    internal void Stop()
    {
        if (!Busy) return;
        CancelRequest();
        State = ChatState.Cancelled;
        Error = ErrorSummary = "";
        RestoreUnansweredInput();
        SaveDraft();
        Notify();
    }

    private void CancelRequest()
    {
        generation++;
        var cancellation = pending;
        pending = null;
        requestClock.Stop();
        if (cancellation != null) cancellation.Cancel();
    }

    internal void ClearHistory()
    {
        Stop();
        storage.RecordClearedTurns(CurrentConversation.Id, history);
        history.Clear();
        if (analysisRequest != null) analysisRequest.Cancel();
        MemoryAnalysis = new ChatMemoryAnalysisState();
        try { SaveAnalysis(MemoryAnalysis); }
        catch (IOException) { Notice = "会话摘要已停用，摘要文件暂时无法更新。"; }
        catch (UnauthorizedAccessException) { Notice = "会话摘要已停用，摘要文件暂时无法更新。"; }
        historyNeedsSaving = true;
        try { SaveHistory(); }
        catch (IOException) { Notice = "记录已从对话中清空，磁盘文件暂时无法更新。"; }
        catch (UnauthorizedAccessException) { Notice = "记录已从对话中清空，磁盘文件暂时无法更新。"; }
        Reply = LastInput = Error = ErrorSummary = "";
        ReplyStickerId = LastInputStickerId = null;
        State = ChatState.Ready;
        Notify();
    }

    private void Notify() { if (Changed != null) Changed(this, EventArgs.Empty); }
    public void Dispose()
    {
        if (analysisRequest != null) analysisRequest.Cancel();
        Stop();
        SaveDraft();
        disposed = true;
        generation++;
        model.Dispose();
    }
}
