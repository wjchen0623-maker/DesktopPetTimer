using System;
using System.IO;
using System.Text.RegularExpressions;

internal sealed class ChatCharacter
{
    internal const string DefaultId = "sparxie";
    internal static readonly ChatCharacter Sparxie = new ChatCharacter(DefaultId, ChatSettings.CharacterName);
    public string Id { get; private set; }
    public string Name { get; private set; }
    internal string Persona { get; private set; }
    internal bool IsSparxie { get { return Id == DefaultId; } }

    internal ChatCharacter(string id, string name, string style = null)
    {
        if (id == null || !Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]{0,63}\z")) throw new ArgumentException("Invalid character ID", "id");
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Missing character name", "name");
        Id = id;
        Name = name;
        Persona = "你是桌宠，以下 JSON 字符串是你的角色名称：" + ChatStorage.Json().Serialize(Name) + "。\n" +
            (string.IsNullOrWhiteSpace(style) ? "请自然地回应用户，日常简短，认真求助时清楚回答。" : style.Trim());
    }

    internal ChatStorage OpenStorage(string root)
    {
        root = Path.GetFullPath(root);
        string folder = Path.Combine(root, "characters", "role-" + Id);
        if (IsSparxie) ChatStorageMigration.MoveLegacySparxie(root, folder);
        return new ChatStorage(folder, Id);
    }
}
