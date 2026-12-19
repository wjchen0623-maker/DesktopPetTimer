using System;

/// <summary>内置角色和导入包共用可选的根目录 Reminders.json。未配置时继续使用旧版或系统文案。</summary>
internal sealed class ReminderProfile
{
    public ReminderVoice voice { get; set; }

    internal static ReminderProfile Load(PetCharacterPack pack)
    {
        var assets = pack.Assets;
        string name = assets.IsEmbedded ? "Characters." + pack.id + ".Reminders.json" : "Reminders.json";
        var profile = assets.Contains(name) ? assets.Json<ReminderProfile>(name) : new ReminderProfile();
        PetPackAssets.Require(profile.voice == null || pack.reminderVoice == null,
            "请在 Reminders.json 的 voice 和 pet.json 的 reminderVoice 中择一配置日程台词。");
        profile.voice = profile.voice ?? pack.reminderVoice;
        if (profile.voice != null) profile.voice.Validate();
        return profile;
    }
}
