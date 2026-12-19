using System.Linq;

internal sealed class ChatUserProfile
{
    internal const int FieldLimit = 300;
    internal const int ContextBudget = 1700;
    public string PreferredName { get; set; }
    public string Interests { get; set; }
    public string Communication { get; set; }
    public string Background { get; set; }
    public string Habits { get; set; }

    internal bool HasContent { get { return !string.IsNullOrEmpty(PreferredName) ||
        !string.IsNullOrEmpty(Interests) || !string.IsNullOrEmpty(Communication) || !string.IsNullOrEmpty(Background) || !string.IsNullOrEmpty(Habits); } }

    internal ChatUserProfile Normalize()
    {
        var profile = new ChatUserProfile
        {
            PreferredName = (PreferredName ?? "").Trim(),
            Interests = (Interests ?? "").Trim(),
            Communication = (Communication ?? "").Trim(), Background = (Background ?? "").Trim(), Habits = (Habits ?? "").Trim()
        };
        if (new[] { profile.PreferredName, profile.Interests, profile.Communication, profile.Background, profile.Habits }.Any(value => value.Length > FieldLimit) ||
            ChatStorage.Json().Serialize(profile).Length > ContextBudget)
            throw new ChatException("用户画像超过长度上限，请缩短其中的内容。");
        return profile;
    }
}
