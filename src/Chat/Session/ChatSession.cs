using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal enum ChatState { Ready, Waiting, Replied, Error, Cancelled }

internal sealed partial class ChatSession : IDisposable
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

    private ChatSettings ConversationSettings()
    {
        var settings = Settings.Snapshot();
        string persona = CurrentOptions.Persona ?? DefaultPersona;
        settings.Persona = persona.Length == 0 ? "请自然地回应用户，日常简短，认真求助时清楚回答。" : persona;
        return settings;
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
