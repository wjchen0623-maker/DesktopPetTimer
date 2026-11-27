using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class ChatSettings
{
    internal const string CharacterName = "火花";
    internal const string LegacyDefaultPersona = "你是桌宠甜梦。性格活泼、调皮但体贴，称呼用户为‘搭档’。日常聊天回复一至三句；用户认真求助时收起玩笑，清楚、认真地回答。";
    internal const string DefaultPersona = "你是桌宠火花（Sparxie），使用‘甜梦电波’形象。性格活泼、调皮但体贴，称呼用户为‘搭档’。日常聊天回复一至三句；用户认真求助时收起玩笑，清楚、认真地回答。";
    public string ServiceUrl { get; set; }
    public string Model { get; set; }
    public string Persona { get; set; }
    public int HistoryRounds { get; set; }
    public int AutoHideSeconds { get; set; }
    public int TimeoutSeconds { get; set; }
    public bool FullWindow { get; set; }
    public string ProtectedApiKey { get; set; }
    [ScriptIgnore] public string ApiKey { get; set; }

    public ChatSettings()
    {
        ServiceUrl = Model = ApiKey = ProtectedApiKey = "";
        Persona = DefaultPersona;
        HistoryRounds = 6;
        AutoHideSeconds = 15;
        TimeoutSeconds = 60;
    }

    internal ChatSettings Snapshot() { return (ChatSettings)MemberwiseClone(); }

    internal Uri Endpoint(bool models)
    {
        Uri uri;
        if (!Uri.TryCreate((ServiceUrl ?? "").Trim(), UriKind.Absolute, out uri) ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
            throw new ChatException("请填写有效的 HTTPS 接口地址。本地服务可使用 http://localhost 或 http://127.0.0.1。");
        var builder = new UriBuilder(uri);
        string path = builder.Path.TrimEnd('/');
        const string suffix = "/chat/completions";
        if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) path = path.Substring(0, path.Length - suffix.Length);
        builder.Path = path + (models ? "/models" : suffix);
        return builder.Uri;
    }

    internal void Validate(bool connection)
    {
        if (connection || !string.IsNullOrWhiteSpace(ServiceUrl)) Endpoint(false);
        if (connection && string.IsNullOrWhiteSpace(Model)) throw new ChatException("请先在聊天设置中填写或选择模型名称。");
        if (connection && !Endpoint(false).IsLoopback && string.IsNullOrWhiteSpace(ApiKey))
            throw new ChatException("请先在聊天设置中填写 API Key。");
        if (string.IsNullOrWhiteSpace(Persona) || Persona.Length > 4000) throw new ChatException("人物性格需要填写，最多 4000 字。");
        if (HistoryRounds < 0 || HistoryRounds > 20) throw new ChatException("携带历史的轮数应为 0–20。");
        if (AutoHideSeconds < 0 || AutoHideSeconds > 600) throw new ChatException("气泡停留时间应为 0–600 秒；0 表示常驻。");
        if (TimeoutSeconds < 10 || TimeoutSeconds > 180) throw new ChatException("请求超时应为 10–180 秒。");
    }
}

internal sealed class ChatTurn
{
    public string User { get; set; }
    public string Assistant { get; set; }
    public string UserTimeUtc { get; set; }
    // Completion timestamp retained for compatibility with existing histories.
    public string TimeUtc { get; set; }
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
    private readonly string root;
    private string savedDraft;
    private static readonly byte[] entropy = Encoding.UTF8.GetBytes("SweetDreamTimer.Chat.v1");
    internal string Notice { get; private set; }
    internal ChatStorage(string root) { this.root = root; }
    internal static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }; }

    internal ChatSettings LoadSettings()
    {
        ChatSettings settings = Read<ChatSettings>("settings.json") ?? new ChatSettings();
        try
        {
            settings.ApiKey = string.IsNullOrEmpty(settings.ProtectedApiKey) ? "" : Encoding.UTF8.GetString(
                ProtectedData.Unprotect(Convert.FromBase64String(settings.ProtectedApiKey), entropy, DataProtectionScope.CurrentUser));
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
        return settings;
    }

    internal void SaveSettings(ChatSettings settings)
    {
        settings.Validate(false);
        var stored = settings.Snapshot();
        stored.ProtectedApiKey = string.IsNullOrEmpty(settings.ApiKey) ? "" : Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(settings.ApiKey), entropy, DataProtectionScope.CurrentUser));
        Write("settings.json", Json().Serialize(stored));
    }

    internal List<ChatTurn> LoadHistory()
    {
        return (Read<List<ChatTurn>>("history.json") ?? new List<ChatTurn>())
            .Where(t => t != null && t.User != null && t.Assistant != null).ToList();
    }
    internal void SaveHistory(List<ChatTurn> turns) { Write("history.json", Json().Serialize(turns)); }
    internal string LoadDraft()
    {
        try { return File.Exists(Path.Combine(root, "draft.txt")) ? File.ReadAllText(Path.Combine(root, "draft.txt"), Encoding.UTF8) : ""; }
        catch (IOException) { Notice = "草稿暂时无法读取。"; return ""; }
        catch (UnauthorizedAccessException) { Notice = "草稿暂时无法读取。"; return ""; }
    }
    internal void SaveDraft(string text)
    {
        text = text ?? "";
        if (text == savedDraft && File.Exists(Path.Combine(root, "draft.txt"))) return;
        Write("draft.txt", text);
        savedDraft = text;
    }

    private T Read<T>(string name) where T : class
    {
        string path = Path.Combine(root, name);
        if (!File.Exists(path)) return null;
        try { return Json().Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)); }
        catch (Exception e)
        {
            if (!(e is IOException) && !(e is UnauthorizedAccessException) && !(e is ArgumentException) && !(e is InvalidOperationException)) throw;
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

    private void Write(string name, string text)
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, name);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, text, new UTF8Encoding(false));
            // Some restricted Windows accounts cannot copy every legacy file metadata field.
            // Keep the atomic replacement while allowing unrelated metadata to be skipped.
            if (File.Exists(path)) File.Replace(temporary, path, null, true);
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
