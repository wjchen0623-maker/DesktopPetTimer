using Android.Content;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using System.Text;
using System.Text.Json.Nodes;

namespace DesktopPetTimer.Mobile;

internal sealed class ChatStorage(Context context) : IChatConversationStore
{
    private const string Alias = "sweetdream-chat-key-v1";
    private ISharedPreferences Settings => Preferences.Get(context);

    internal string Service => Settings.GetString("chat_url", "")!;
    internal string Model => Settings.GetString("chat_model", "")!;
    internal bool HasKey => !string.IsNullOrEmpty(Settings.GetString("chat_key", ""));
    internal string Persona(string role) => Settings.GetString("persona_" + role, role == "sparxie"
        ? "你是桌宠火花（Sparxie），性格活泼、调皮但体贴，称呼用户为‘搭档’。日常聊天一至三句；认真求助时清楚回答。"
        : "以角色身份与用户自然、体贴地对话。日常简短回复，认真求助时清楚回答。")!;
    public string Draft(string role) => Settings.GetString("draft_" + role, "")!;
    public void SaveDraft(string role, string text) => Settings.Edit()!.PutString("draft_" + role, text)!.Apply();

    public JsonArray History(string role)
    {
        string json = Settings.GetString("history_" + role, "[]")!;
        return JsonNode.Parse(json)?.AsArray() ?? new JsonArray();
    }

    public void SaveCompletedTurn(string role, JsonArray history, string draft)
    {
        if (!Settings.Edit()!.PutString("history_" + role, history.ToJsonString())!.PutString("draft_" + role, draft)!.Commit())
            throw new IOException("聊天记录保存失败。");
    }

    internal void SaveSettings(string role, string service, string model, string persona, string? newKey)
    {
        ChatProtocol.Endpoint(service);
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(persona) || persona.Length > 4000)
            throw new InvalidOperationException("模型和角色人设不能为空，人设最多 4000 字。");
        string? protectedKey = string.IsNullOrWhiteSpace(newKey) ? null : Encrypt(newKey.Trim());
        using var edit = Settings.Edit()!;
        edit.PutString("chat_url", service.Trim());
        edit.PutString("chat_model", model.Trim());
        edit.PutString("persona_" + role, persona.Trim());
        if (protectedKey is not null) edit.PutString("chat_key", protectedKey);
        if (!edit.Commit()) throw new IOException("聊天设置保存失败。");
    }

    internal void ClearKey() => Settings.Edit()!.Remove("chat_key")!.Commit();

    internal string ReadKey()
    {
        string stored = Settings.GetString("chat_key", "")!;
        if (stored.Length == 0) return "";
        try
        {
            var parts = stored.Split('.');
            using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            using var key = Key(false);
            using var spec = new GCMParameterSpec(128, Convert.FromBase64String(parts[0]));
            cipher.Init(Javax.Crypto.CipherMode.DecryptMode, key, spec);
            return Encoding.UTF8.GetString(cipher.DoFinal(Convert.FromBase64String(parts[1]))!);
        }
        catch (Exception) { throw new InvalidOperationException("无法读取以前保存的 API Key，请重新填写。"); }
    }

    private static string Encrypt(string keyText)
    {
        using var key = Key(true);
        using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
        cipher.Init(Javax.Crypto.CipherMode.EncryptMode, key);
        return Convert.ToBase64String(cipher.GetIV()!) + "." + Convert.ToBase64String(cipher.DoFinal(Encoding.UTF8.GetBytes(keyText))!);
    }

    private static IKey Key(bool create)
    {
        using var store = KeyStore.GetInstance("AndroidKeyStore")!;
        store.Load(null);
        var existing = store.GetKey(Alias, null);
        if (existing is not null) return existing;
        if (!create) throw new InvalidOperationException("Missing Android Keystore key");
        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        using var specification = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!.SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!.Build();
        generator.Init(specification);
        return generator.GenerateKey()!;
    }
}
