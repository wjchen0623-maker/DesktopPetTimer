using System;
using System.IO;
using System.Windows.Media;
using System.Text.RegularExpressions;

internal sealed class ChatCharacter
{
    internal const string DefaultId = "sparxie";
    internal static readonly ChatCharacter Sparxie = new ChatCharacter(DefaultId, ChatSettings.CharacterName);
    public string Id { get; private set; }
    public string Name { get; private set; }
    private readonly Lazy<ImageSource> portrait;
    public ImageSource Portrait { get { return portrait == null ? null : portrait.Value; } }
    internal string BundledPersona { get; private set; }
    internal string IdentityPrompt { get; private set; }
    internal PetCharacterPack Pack { get; private set; }
    internal bool IsSparxie { get { return Id == DefaultId; } }

    internal ChatCharacter(string id, string name, string style = null, Func<ImageSource> loadPortrait = null, PetCharacterPack pack = null)
    {
        if (id == null || !Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]{0,63}\z")) throw new ArgumentException("Invalid character ID", "id");
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Missing character name", "name");
        Id = id;
        Name = name;
        Pack = pack;
        if (loadPortrait != null) portrait = new Lazy<ImageSource>(loadPortrait);
        BundledPersona = string.IsNullOrWhiteSpace(style) ? (IsSparxie ? ChatSettings.DefaultPersona : "") : style.Trim();
        IdentityPrompt = "你是桌宠，以下 JSON 字符串是你的角色名称：" + ChatStorage.Json().Serialize(Name) + "。\n";
    }

    internal ChatStorage OpenStorage(string root)
    {
        root = Path.GetFullPath(root);
        string folder = Path.Combine(root, "characters", "role-" + Id);
        if (IsSparxie) ChatStorageMigration.MoveLegacySparxie(root, folder);
        return new ChatStorage(folder, Id);
    }
}
