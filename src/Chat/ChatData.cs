using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class ChatLocalModelSettings
{
    public string ServiceUrl { get; set; }
    public string Model { get; set; }
    public int TimeoutSeconds { get; set; }
    public bool StreamReplies { get; set; }

    public ChatLocalModelSettings() { ServiceUrl = Model = ""; TimeoutSeconds = 60; }
    internal ChatLocalModelSettings Snapshot() { return (ChatLocalModelSettings)MemberwiseClone(); }
}

internal sealed class ChatSettings
{
    internal const string CharacterName = "火花";
    internal const int PersonaLimit = 4000;
    internal const string LegacyDefaultPersona = "你是桌宠甜梦。性格活泼、调皮但体贴，称呼用户为‘搭档’。日常聊天回复一至三句；用户认真求助时收起玩笑，清楚、认真地回答。";
    internal const string DefaultPersona = "你是桌宠火花（Sparxie），使用‘甜梦电波’形象。性格活泼、调皮但体贴，称呼用户为‘搭档’。日常聊天回复一至三句；用户认真求助时收起玩笑，清楚、认真地回答。";
    // Keep the legacy flat connection fields as the third-party profile.
    public string ServiceUrl { get; set; }
    public string Model { get; set; }
    public string Persona { get; set; }
    public int HistoryRounds { get; set; }
    public int AutoHideSeconds { get; set; }
    public int TimeoutSeconds { get; set; }
    public bool StreamReplies { get; set; }
    public bool UseLocalModel { get; set; }
    public ChatLocalModelSettings LocalModel { get; set; }
    public bool DefaultUseUserProfile { get; set; }
    public bool FullWindow { get; set; }
    public ChatProactiveSettings Proactive { get; set; }
    /// <summary>允许聊天用固定句式提到临近的日程事件；不额外申请模型请求。</summary>
    public bool ReminderTopics { get; set; }
    public bool ReminderHistoryTopics { get; set; }
    public bool ReminderModelGreetings { get; set; }

    internal bool AllowsReminder(ReminderChatHint hint)
    {
        return Proactive.Enabled && (hint.Historical ? ReminderHistoryTopics : ReminderTopics);
    }
    public string ProtectedApiKey { get; set; }
    [ScriptIgnore] public string ApiKey { get { return UseLocalModel ? "" : ThirdPartyApiKey; } set { ThirdPartyApiKey = value; } }
    internal string ThirdPartyApiKey { get; set; }
    internal string ActiveServiceUrl { get { return UseLocalModel ? LocalModel == null ? "" : LocalModel.ServiceUrl : ServiceUrl; } }
    internal string ActiveModel { get { return UseLocalModel ? LocalModel == null ? "" : LocalModel.Model : Model; } }
    internal int ActiveTimeout { get { return UseLocalModel ? LocalModel == null ? 60 : LocalModel.TimeoutSeconds : TimeoutSeconds; } }
    internal bool ActiveStreaming { get { return UseLocalModel ? LocalModel != null && LocalModel.StreamReplies : StreamReplies; } }

    public ChatSettings()
    {
        ServiceUrl = Model = ApiKey = ProtectedApiKey = "";
        Persona = DefaultPersona;
        DefaultUseUserProfile = true;
        HistoryRounds = 6;
        AutoHideSeconds = 0;
        TimeoutSeconds = 60;
        Proactive = new ChatProactiveSettings();
    }

    internal ChatSettings Snapshot()
    {
        var copy = (ChatSettings)MemberwiseClone();
        copy.Proactive = Proactive.Snapshot();
        if (LocalModel != null) copy.LocalModel = LocalModel.Snapshot();
        return copy;
    }

    internal bool SameConnectionAs(ChatSettings other)
    {
        return UseLocalModel == other.UseLocalModel && ActiveServiceUrl == other.ActiveServiceUrl && ActiveModel == other.ActiveModel &&
            ApiKey == other.ApiKey && ActiveTimeout == other.ActiveTimeout && ActiveStreaming == other.ActiveStreaming;
    }

    internal static bool IsLocalAddress(Uri uri)
    {
        IPAddress address;
        return string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
            IPAddress.TryParse(uri.Host.Trim('[', ']'), out address) && IPAddress.IsLoopback(address);
    }

    internal Uri Endpoint(bool models)
    { return Endpoint(ActiveServiceUrl, UseLocalModel, models); }

    private static Uri Endpoint(string url, bool local, bool models)
    {
        Uri uri;
        if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out uri) ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && IsLocalAddress(uri))) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment) || local && !IsLocalAddress(uri))
            throw new ChatException(local ? "本机模型仅支持 localhost、127.0.0.1 等回环接口地址。" :
                "请填写有效的 HTTPS 接口地址。原有本机接口可继续使用回环 HTTP 地址。");
        var builder = new UriBuilder(uri);
        string path = builder.Path.TrimEnd('/');
        const string suffix = "/chat/completions";
        if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) path = path.Substring(0, path.Length - suffix.Length);
        builder.Path = path + (models ? "/models" : suffix);
        return builder.Uri;
    }

    internal void Validate(bool connection)
    {
        ValidateConnection(connection);
        ValidateDialogue();
        Proactive.Validate(ReminderTopics || ReminderHistoryTopics);
    }

    internal void ValidateConnection(bool connection)
    {
        if (connection || !string.IsNullOrWhiteSpace(ActiveServiceUrl)) Endpoint(false);
        if (connection && string.IsNullOrWhiteSpace(ActiveModel)) throw new ChatException("请先在聊天设置中填写或选择模型名称。");
        if (connection && !IsLocalAddress(Endpoint(false)) && string.IsNullOrWhiteSpace(ApiKey))
            throw new ChatException("请先在聊天设置中填写 API Key。");
        if (ActiveTimeout < 10 || ActiveTimeout > 180) throw new ChatException("请求超时应为 10–180 秒。");
    }

    internal void MigrateModelSettings()
    {
        if (LocalModel != null || UseLocalModel) return;
        LocalModel = new ChatLocalModelSettings();
        Uri address;
        // Keep authenticated legacy endpoints working in their original slot.
        if (!string.IsNullOrEmpty(ProtectedApiKey) || !string.IsNullOrWhiteSpace(ThirdPartyApiKey) ||
            !Uri.TryCreate((ServiceUrl ?? "").Trim(), UriKind.Absolute, out address) || !IsLocalAddress(address)) return;
        LocalModel.ServiceUrl = ServiceUrl;
        LocalModel.Model = Model;
        LocalModel.TimeoutSeconds = TimeoutSeconds;
        LocalModel.StreamReplies = StreamReplies;
        UseLocalModel = true;
        ServiceUrl = Model = "";
        TimeoutSeconds = 60;
        StreamReplies = false;
    }

    internal void ValidateDialogue()
    {
        if (string.IsNullOrWhiteSpace(Persona) || Persona.Length > PersonaLimit) throw new ChatException("人物性格需要填写，最多 4000 字。");
        if (HistoryRounds < 0 || HistoryRounds > 20) throw new ChatException("携带历史的轮数应为 0–20。");
        if (AutoHideSeconds < 0 || AutoHideSeconds > 600) throw new ChatException("气泡停留时间应为 0–600 秒；0 表示常驻。");
    }
}

internal sealed class ChatTurn
{
    public string Id { get; set; }
    public string ConflictedFromId { get; set; }
    public string User { get; set; }
    public string Assistant { get; set; }
    public string UserStickerId { get; set; }
    public string AssistantStickerId { get; set; }
    public string UserTimeUtc { get; set; }
    // Completion timestamp retained for compatibility with existing histories.
    public string TimeUtc { get; set; }
    public bool IsOpening { get; set; }
    public bool LocalOnlyOpening { get; set; }
    public ChatTopicReference TopicMaterial { get; set; }
    public List<string> PublicMemoryKeys { get; set; }
    public List<string> ProfileMemoryKeys { get; set; }
    public string ProactiveOfferId { get; set; }
    internal bool IncludedInModelHistory { get { return !LocalOnlyOpening && TopicMaterial == null; } }
    internal ChatTurn Snapshot() { return (ChatTurn)MemberwiseClone(); }
}

internal sealed class ChatDraft
{
    public string Text { get; set; }
    public string StickerId { get; set; }
}

internal sealed class ChatConversation
{
    public string Id { get; private set; }
    public string Title { get; private set; }

    internal ChatConversation(string id, string title) { Id = id; Title = title; }
}

internal sealed class ChatRoleSettings
{
    public string Persona { get; set; }
}

internal sealed class ChatConversationOptions
{
    public bool AutomaticMemoryAnalysis { get; set; }
    public bool AutomaticMemorySave { get; set; }
    public int ProfileLearningMode { get; set; }
    public int? MemoryRetrievalLevel { get; set; }
    public bool AutomaticMemoryOrganization { get; set; }
    public string LastMemoryOrganizationUtc { get; set; }
    public string Persona { get; set; }
    public bool? UseUserProfile { get; set; }
    public bool? UsePublicMemory { get; set; }
    public int? ProfileFieldMask { get; set; }
    public int? ProfileContextMode { get; set; }
    public bool BlockReminderOpenings { get; set; }
    public bool BlockOrdinaryOpenings { get; set; }
}

internal sealed class ChatMessage
{
    public string role { get; set; }
    public string content { get; set; }
    public ChatMessage(string role, string content) { this.role = role; this.content = content; }
}

internal sealed class ChatException : Exception
{
    internal readonly string Summary;
    internal ChatException(string message, string summary = "暂时无法回复") : base(message) { Summary = summary; }
}

internal sealed class ChatStorage
{
    internal const string DefaultConversationId = "default";
    private readonly string root;
    private string savedDraft, savedDraftFile, savedDraftSticker;
    private static readonly byte[] entropy = Encoding.UTF8.GetBytes("SweetDreamTimer.Chat.v1");
    private static readonly byte[] webDavEntropy = Encoding.UTF8.GetBytes("SweetDreamTimer.Chat.WebDAV.v1");
    internal string Notice { get; private set; }
    internal string CharacterId { get; private set; }
    internal ChatStorage(string root, string characterId = ChatCharacter.DefaultId)
    {
        this.root = root;
        CharacterId = characterId;
    }
    internal static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }; }

    internal ChatTopicLibrary OpenTopicLibrary() { return new ChatTopicLibrary(Path.Combine(root, "topic-library")); }
    internal ChatStorage OpenCharacterStorage(ChatCharacter character) { return character.OpenStorage(root); }

    internal void ObserveChatActivity(DateTimeOffset localTime)
    {
        Directory.CreateDirectory(root);
        using (new FileStream(Path.Combine(root, "chat-activity.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            var habit = Read<ChatActivityHabit>("chat-activity.json", true) ?? new ChatActivityHabit();
            habit.Observe(localTime);
            Write("chat-activity.json", Json().Serialize(habit));
        }
    }

    internal FileStream OpenBackupLock()
    {
        Directory.CreateDirectory(root);
        return new FileStream(Path.Combine(root, "chat-backup.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }

    internal FileStream OpenPublicMemoryLock()
    {
        Directory.CreateDirectory(root);
        return new FileStream(Path.Combine(root, "public-memory.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }

    internal FileStream OpenProactiveJournalLock()
    {
        Directory.CreateDirectory(root);
        return new FileStream(Path.Combine(root, "proactive-engagement.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }

    internal Stream OpenSyncScratch()
    {
        return new FileStream(Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp"), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
    }

    internal string LoadSyncFolder()
    {
        ChatStorageMigration.RestoreSharedSyncSetting(root, "last-sync-folder.json");
        return Read<string>("last-sync-folder.json");
    }
    internal void SaveSyncFolder(string directory) { Write("last-sync-folder.json", Json().Serialize(directory)); }

    internal ChatWebDavSettings LoadWebDavSettings()
    {
        ChatStorageMigration.RestoreSharedSyncSetting(root, "webdav-settings.json");
        var settings = Read<ChatWebDavSettings>("webdav-settings.json") ?? new ChatWebDavSettings();
        if (!settings.RememberPassword) return settings;
        try { settings.Password = ReadLocalSecret(settings.ProtectedPassword, webDavEntropy); }
        catch (CryptographicException) { Notice = "原 WebDAV 口令无法读取，请重新填写。"; }
        catch (FormatException) { Notice = "原 WebDAV 口令无法读取，请重新填写。"; }
        return settings;
    }

    internal void SaveWebDavSettings(ChatWebDavSettings settings)
    {
        settings.Validate();
        var stored = new ChatWebDavSettings { Address = settings.CollectionUri().AbsoluteUri, UserName = settings.UserName,
            RememberPassword = settings.RememberPassword,
            ProtectedPassword = settings.RememberPassword ? ProtectLocalSecret(settings.Password, webDavEntropy) : "" };
        Write("webdav-settings.json", Json().Serialize(stored));
    }

    private static string ReadLocalSecret(string protectedValue, byte[] key)
    {
        return string.IsNullOrEmpty(protectedValue) ? "" : Encoding.UTF8.GetString(
            ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), key, DataProtectionScope.CurrentUser));
    }

    private static string ProtectLocalSecret(string value, byte[] key)
    {
        return string.IsNullOrEmpty(value) ? "" : Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(value), key, DataProtectionScope.CurrentUser));
    }

    internal string DefaultBackupId(bool create = true)
    {
        const string file = "default-transfer-id.json";
        var id = Read<string>(file);
        if (ChatBackupArchive.IsId(id)) return id;
        if (File.Exists(Path.Combine(root, file))) throw new ChatException("默认对话的备份标识无法读取。");
        if (!create) return null;
        id = Guid.NewGuid().ToString("N");
        Write(file, Json().Serialize(id));
        return id;
    }

    internal bool HasProactiveConsent()
    {
        var settings = Read<ChatSettings>("settings.json");
        return settings != null && settings.Proactive != null && settings.Proactive.Enabled;
    }

    internal ChatSettings LoadSettings()
    {
        ChatSettings settings = Read<ChatSettings>("settings.json") ?? new ChatSettings();
        try
        {
            settings.ApiKey = ReadLocalSecret(settings.ProtectedApiKey, entropy);
        }
        catch (Exception e)
        {
            if (!(e is CryptographicException) && !(e is FormatException)) throw;
            settings.ApiKey = "";
            Notice = "原 API Key 无法在当前 Windows 用户下读取，请重新填写。";
        }
        // Migrate only the original built-in persona; keep user-edited personas verbatim.
        if (string.IsNullOrWhiteSpace(settings.Persona) || settings.Persona == ChatSettings.LegacyDefaultPersona)
            settings.Persona = ChatSettings.DefaultPersona;
        settings.HistoryRounds = Math.Max(0, Math.Min(20, settings.HistoryRounds));
        settings.AutoHideSeconds = Math.Max(0, Math.Min(600, settings.AutoHideSeconds));
        settings.TimeoutSeconds = Math.Max(10, Math.Min(180, settings.TimeoutSeconds));
        if (settings.LocalModel != null)
            settings.LocalModel.TimeoutSeconds = Math.Max(10, Math.Min(180, settings.LocalModel.TimeoutSeconds));
        settings.MigrateModelSettings();
        settings.Proactive = (settings.Proactive ?? new ChatProactiveSettings()).Snapshot();
        try { settings.Proactive.Validate(settings.ReminderTopics || settings.ReminderHistoryTopics); }
        catch (ChatException) { settings.Proactive = new ChatProactiveSettings(); }
        return settings;
    }

    internal void SaveSettings(ChatSettings settings)
    {
        settings.Validate(false);
        var stored = settings.Snapshot();
        stored.ProtectedApiKey = ProtectLocalSecret(settings.ThirdPartyApiKey, entropy);
        Write("settings.json", Json().Serialize(stored));
    }

    internal ChatRoleSettings LoadRoleSettings()
    {
        var settings = Read<ChatRoleSettings>("role-settings.json");
        if (settings != null && (string.IsNullOrWhiteSpace(settings.Persona) || settings.Persona.Length > ChatSettings.PersonaLimit))
            settings.Persona = null;
        return settings;
    }

    internal void SaveRoleSettings(ChatRoleSettings settings)
    {
        Write("role-settings.json", Json().Serialize(settings));
    }

    internal List<ChatConversation> LoadConversations(bool strict = false)
    {
        var conversations = new List<ChatConversation> { ReadConversation(DefaultConversationId, "默认对话", strict) };
        var folder = new DirectoryInfo(Path.Combine(root, "conversations"));
        if (folder.Exists)
        {
            foreach (var directory in folder.EnumerateDirectories().OrderBy(item => item.CreationTimeUtc).ThenBy(item => item.Name))
            {
                Guid id;
                if (Guid.TryParseExact(directory.Name, "N", out id))
                    conversations.Add(ReadConversation(directory.Name, "对话 " + (conversations.Count + 1), strict));
            }
        }
        return conversations;
    }

    private ChatConversation ReadConversation(string id, string defaultTitle, bool strict)
    {
        var title = LoadSyncState(id, true).Title ?? Read<string>(ConversationFile(id, "title.json"), strict);
        return new ChatConversation(id, string.IsNullOrWhiteSpace(title) ? defaultTitle : title);
    }

    internal void SaveConversationTitle(ChatConversation conversation)
    {
        var state = LoadSyncState(conversation.Id, true);
        state.Title = conversation.Title;
        state.TitleRevision++;
        SaveSyncState(conversation.Id, state);
    }

    internal ChatSyncState LoadSyncState(string id, bool strict)
    {
        var state = Read<ChatSyncState>(ConversationFile(id, "sync-state.json"), strict) ?? new ChatSyncState();
        if (!state.IsValid()) throw new ChatException("对话的同步状态无法读取。");
        return state;
    }

    private void SaveSyncState(string id, ChatSyncState state)
    {
        if (!state.IsValid()) throw new ChatException("对话的同步状态有误。");
        Write(ConversationFile(id, "sync-state.json"), Json().Serialize(state));
    }

    internal void RecordClearedTurns(string id, IList<ChatTurn> turns)
    {
        if (turns.Count == 0) return;
        using (OpenBackupLock())
        {
            var state = LoadSyncState(id, true);
            string portableId = id == DefaultConversationId ? DefaultBackupId() : id.ToLowerInvariant();
            ChatBackupService.AssignLegacyIds(turns, portableId);
            state.DeletedTurnIds = state.DeletedTurnIds.Concat(turns.Select(ChatSyncMerge.OriginalId))
                .Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal).ToList();
            SaveSyncState(id, state);
        }
    }

    internal string LoadActiveConversation() { return Read<string>("active-conversation.json"); }
    internal void SaveActiveConversation(string id) { Write("active-conversation.json", Json().Serialize(id)); }

    internal ChatConversationOptions LoadConversationOptions(string id)
    {
        string file = ConversationFile(id, "conversation-settings.json");
        var options = Read<ChatConversationOptions>(file) ?? new ChatConversationOptions { UseUserProfile = File.Exists(Path.Combine(root, file)) ? (bool?)false : null };
        if (string.IsNullOrWhiteSpace(options.Persona) || options.Persona.Length > ChatSettings.PersonaLimit) options.Persona = null;
        if (options.ProfileLearningMode < ChatProfileLearning.Off || options.ProfileLearningMode > ChatProfileLearning.Automatic) options.ProfileLearningMode = ChatProfileLearning.Off;
        if (options.MemoryRetrievalLevel < ChatMemorySearch.Light || options.MemoryRetrievalLevel > ChatMemorySearch.Rich) options.MemoryRetrievalLevel = null;
        if (options.ProfileFieldMask < 0 || options.ProfileFieldMask > ChatProfileMemory.AllFields) options.ProfileFieldMask = null;
        if (options.ProfileContextMode < ChatProfileMemory.Topic || options.ProfileContextMode > ChatProfileMemory.Full) options.ProfileContextMode = null;
        return options;
    }

    internal void SaveConversationOptions(string id, ChatConversationOptions options)
    {
        Write(ConversationFile(id, "conversation-settings.json"), Json().Serialize(options));
    }

    internal ChatMemoryAnalysisState LoadMemoryAnalysis(string id)
    {
        return Read<ChatMemoryAnalysisState>(ConversationFile(id, "memory-analysis.json")) ?? new ChatMemoryAnalysisState();
    }

    internal void SaveMemoryAnalysis(string id, ChatMemoryAnalysisState state)
    {
        Write(ConversationFile(id, "memory-analysis.json"), Json().Serialize(state));
    }

    internal ChatUserProfile LoadUserProfile()
    {
        var profile = Read<ChatUserProfile>("user-profile.json") ?? new ChatUserProfile();
        try { return profile.Normalize(); }
        catch (ChatException) { Notice = "用户画像超出可读取的长度，请检查本机数据文件。"; }
        return new ChatUserProfile().Normalize();
    }

    internal void SaveUserProfile(ChatUserProfile profile)
    {
        Write("user-profile.json", Json().Serialize(profile));
    }

    internal List<ChatMemoryNote> LoadMemory()
    {
        return (Read<List<ChatMemoryNote>>("shared-memory.json") ?? new List<ChatMemoryNote>())
            .Where(note => note != null && !string.IsNullOrWhiteSpace(note.Id) && !string.IsNullOrWhiteSpace(note.Text)).ToList();
    }

    internal void SaveMemory(List<ChatMemoryNote> notes) { Write("shared-memory.json", Json().Serialize(notes)); }

    internal List<ChatMemoryCandidate> LoadMemoryCandidates()
    {
        return (Read<List<ChatMemoryCandidate>>("memory-candidates.json") ?? new List<ChatMemoryCandidate>())
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.Id) && !string.IsNullOrWhiteSpace(item.Text) && !string.IsNullOrWhiteSpace(item.ConversationId)).ToList();
    }

    internal void SaveMemoryCandidates(List<ChatMemoryCandidate> candidates) { Write("memory-candidates.json", Json().Serialize(candidates)); }

    internal List<ChatSticker> LoadStickers()
    {
        var stickers = new List<ChatSticker>();
        string folder = Path.Combine(root, "stickers");
        if (!Directory.Exists(folder)) return stickers;
        foreach (string file in Directory.EnumerateFiles(folder, "*.json").OrderBy(path => path, StringComparer.Ordinal))
        {
            string id = Path.GetFileNameWithoutExtension(file);
            Guid key;
            if (!Guid.TryParseExact(id, "N", out key)) continue;
            var sticker = Read<ChatSticker>(Path.Combine("stickers", Path.GetFileName(file)));
            if (sticker != null && sticker.Id == id && !string.IsNullOrWhiteSpace(sticker.Name) && sticker.Name.Length <= ChatStickerLibrary.NameLimit &&
                !string.IsNullOrWhiteSpace(sticker.Meaning) && sticker.Meaning.Length <= ChatStickerLibrary.MeaningLimit) stickers.Add(sticker);
        }
        return stickers;
    }

    internal string StickerImagePath(string id) { return Path.Combine(root, StickerFile(id, ".png")); }

    internal bool HasStickerFiles(string id)
    {
        return File.Exists(StickerImagePath(id)) || File.Exists(Path.Combine(root, StickerFile(id, ".json")));
    }

    internal byte[] ReadBackupStickerImage(string id)
    {
        string path = StickerImagePath(id);
        if (!File.Exists(path)) return null;
        using (var stream = File.OpenRead(path))
        {
            if (stream.Length > ChatBackupArchive.ImageBytes) throw new ChatException("聊天中的表情图片超过备份格式支持的大小。");
            using (var reader = new BinaryReader(stream)) return reader.ReadBytes((int)stream.Length);
        }
    }

    internal void SaveSticker(ChatSticker sticker, byte[] png)
    {
        Write(StickerFile(sticker.Id, ".png"), path => File.WriteAllBytes(path, png));
        try { Write(StickerFile(sticker.Id, ".json"), Json().Serialize(sticker)); }
        catch
        {
            try { File.Delete(StickerImagePath(sticker.Id)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static string StickerFile(string id, string extension)
    {
        Guid key;
        if (!Guid.TryParseExact(id, "N", out key)) throw new ArgumentException("Invalid sticker ID", "id");
        return Path.Combine("stickers", id + extension);
    }

    internal bool TryReserveProactiveRequest(ChatTopic topic, DateTimeOffset localNow, ReminderChatHint hint = null)
    {
        const string file = "proactive-usage.json";
        Directory.CreateDirectory(root);
        using (new FileStream(Path.Combine(root, "proactive-usage.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            var saved = Read<ChatSettings>("settings.json");
            if (saved == null || saved.Proactive == null || !saved.Proactive.Enabled) return false;
            var settings = saved.Proactive;
            settings.Validate(saved.ReminderTopics || saved.ReminderHistoryTopics);
            if (settings.IsQuiet(localNow.Hour)) return false;
            if (hint == null ? !settings.Includes(topic.Id) : !saved.AllowsReminder(hint) || !saved.ReminderModelGreetings || !hint.AllowModel) return false;
            string day = localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            long ticks = localNow.UtcDateTime.Ticks;
            var usage = Read<ChatProactiveUsage>(file);
            DateTime previousDay;
            if (usage == null && File.Exists(Path.Combine(root, file))) return false;
            if (usage != null && (!DateTime.TryParseExact(usage.LocalDay, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out previousDay) || usage.Attempts <= 0 || usage.LastAttemptUtcTicks <= 0 ||
                    string.CompareOrdinal(usage.LocalDay, day) > 0 || ticks - usage.LastAttemptUtcTicks < TimeSpan.FromMinutes(settings.IntervalMinutes).Ticks)) return false;
            int used = usage != null && usage.LocalDay == day ? usage.Attempts : 0;
            if (used >= settings.DailyLimit) return false;
            Write(file, Json().Serialize(new ChatProactiveUsage { LocalDay = day, Attempts = used + 1, LastAttemptUtcTicks = ticks }));
            return true;
        }
    }

    internal List<ChatTurn> LoadHistory(string id = DefaultConversationId, bool strict = false)
    {
        var all = Read<List<ChatTurn>>(ConversationFile(id, "history.json"), strict) ?? new List<ChatTurn>();
        var valid = all.Where(t => t != null && t.User != null && t.Assistant != null).ToList();
        if (strict && valid.Count != all.Count) throw new ChatException("本机有一条聊天记录格式有误，备份未完成。");
        var state = LoadSyncState(id, true);
        if (state.DeletedTurnIds.Count > 0)
        {
            string portableId = id == DefaultConversationId ? DefaultBackupId(false) : id.ToLowerInvariant();
            if (portableId == null) throw new ChatException("默认对话的同步标识丢失。");
            ChatBackupService.AssignLegacyIds(valid, portableId);
            var deleted = new HashSet<string>(state.DeletedTurnIds, StringComparer.Ordinal);
            valid.RemoveAll(turn => deleted.Contains(ChatSyncMerge.OriginalId(turn)) || deleted.Contains(turn.Id));
        }
        return valid;
    }

    internal string PrepareHistoryFolder(string id)
    {
        string history = Path.GetFullPath(Path.Combine(root, ConversationFile(id, "history.json")));
        return Directory.CreateDirectory(Path.GetDirectoryName(history)).FullName;
    }

    internal void SaveHistory(List<ChatTurn> turns, string id = DefaultConversationId)
    {
        Write(ConversationFile(id, "history.json"), Json().Serialize(turns));
    }

    internal void ApplySyncedConversation(string localId, ChatBackupConversation conversation)
    {
        var localTopics = LoadHistory(localId, true).Where(turn => turn.TopicMaterial != null).ToList();
        SaveSyncState(localId, conversation.Sync);
        SaveHistory(localTopics.Count == 0 ? conversation.Turns :
            conversation.Turns.Concat(localTopics).OrderBy(ChatSyncMerge.TurnTime).ToList(), localId);
    }

    internal void AddRestoredConversation(ChatBackupConversation conversation)
    {
        if (!ChatBackupArchive.IsId(conversation.Id)) throw new ArgumentException("Invalid restored conversation ID");
        string parent = Path.GetFullPath(Path.Combine(root, "conversations"));
        string target = Path.Combine(parent, conversation.Id);
        string stage = Path.Combine(parent, "." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            File.WriteAllText(Path.Combine(stage, "title.json"), Json().Serialize(conversation.Title));
            File.WriteAllText(Path.Combine(stage, "history.json"), Json().Serialize(conversation.Turns));
            File.WriteAllText(Path.Combine(stage, "draft.json"), Json().Serialize(conversation.Draft));
            if (conversation.Sync != null) File.WriteAllText(Path.Combine(stage, "sync-state.json"), Json().Serialize(conversation.Sync));
            Directory.Move(stage, target);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                File.Delete(Path.Combine(stage, "title.json"));
                File.Delete(Path.Combine(stage, "history.json"));
                File.Delete(Path.Combine(stage, "draft.json"));
                File.Delete(Path.Combine(stage, "sync-state.json"));
                Directory.Delete(stage);
            }
        }
    }
    internal string LoadDraft(string id = DefaultConversationId) { return LoadDraftState(id).Text; }

    internal ChatDraft LoadDraftState(string id = DefaultConversationId, bool strict = false)
    {
        var saved = Read<ChatDraft>(ConversationFile(id, "draft.json"), strict);
        if (saved != null)
        {
            saved.Text = saved.Text ?? "";
            return saved;
        }
        string path = Path.Combine(root, ConversationFile(id, "draft.txt"));
        try { return new ChatDraft { Text = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "" }; }
        catch (IOException) { if (strict) throw; Notice = "草稿暂时无法读取。"; }
        catch (UnauthorizedAccessException) { if (strict) throw; Notice = "草稿暂时无法读取。"; }
        return new ChatDraft { Text = "" };
    }
    internal void SaveDraft(string text, string id = DefaultConversationId, string stickerId = null)
    {
        text = text ?? "";
        string file = ConversationFile(id, "draft.json");
        if (file == savedDraftFile && text == savedDraft && stickerId == savedDraftSticker && File.Exists(Path.Combine(root, file))) return;
        Write(file, Json().Serialize(new ChatDraft { Text = text, StickerId = stickerId }));
        savedDraftFile = file;
        savedDraft = text;
        savedDraftSticker = stickerId;
    }

    private static string ConversationFile(string id, string name)
    {
        if (id == DefaultConversationId) return name;
        Guid guid;
        if (!Guid.TryParseExact(id, "N", out guid)) throw new ArgumentException("Invalid conversation ID", "id");
        return Path.Combine("conversations", id, name);
    }

    internal T Read<T>(string name, bool strict = false) where T : class
    {
        string path = Path.Combine(root, name);
        if (!File.Exists(path)) return null;
        try
        {
            var value = Json().Deserialize<T>(File.ReadAllText(path, Encoding.UTF8));
            if (strict && value == null) throw new InvalidOperationException();
            return value;
        }
        catch (Exception e)
        {
            if (!(e is IOException) && !(e is UnauthorizedAccessException) && !(e is ArgumentException) && !(e is InvalidOperationException)) throw;
            if (strict) throw new ChatException("有一份本机聊天文件无法读取，请检查数据目录。导出或恢复未完成。");
            // Keep the unreadable original before allowing a fresh configuration/history to be saved.
            try { File.Copy(path, path + ".unreadable-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff")); }
            catch (Exception backupError)
            {
                if (!(backupError is IOException) && !(backupError is UnauthorizedAccessException)) throw;
                throw new ChatException("聊天数据无法读取或备份，请先检查数据目录的访问权限。");
            }
            Notice = "部分聊天数据读取失败，已保留原文件的备份。";
            return null;
        }
    }

    internal void Write(string name, string text)
    {
        Write(name, path => File.WriteAllText(path, text, new UTF8Encoding(false)));
    }

    private void Write(string name, Action<string> writeTemporary)
    {
        string path = Path.Combine(root, name);
        string folder = Path.GetDirectoryName(path);
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            writeTemporary(temporary);
            // Some restricted Windows accounts cannot copy every legacy file metadata field.
            // Keep the atomic replacement while allowing unrelated metadata to be skipped.
            if (File.Exists(path)) File.Replace(temporary, path, null, true);
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
