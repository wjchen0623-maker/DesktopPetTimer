using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>内置角色和导入包共用可选的根目录 Reminders.json。未配置时继续使用旧版或系统文案。</summary>
internal sealed class ReminderProfile
{
    public ReminderVoice voice { get; set; }
    public PetAlertEffect[] motifs { get; set; }
    public Dictionary<string, string> effects { get; set; }
    private readonly Dictionary<string, PetAlertEffect> byScene = new Dictionary<string, PetAlertEffect>(StringComparer.Ordinal);

    private PetAlertEffect glow;

    internal PetAlertEffect ThemeGlow(PetCharacterPack role, System.Windows.Media.Color accent)
    {
        if (glow == null || glow.Glow != accent)
        {
            var spec = new PetAlertEffect { id = "theme-glow", label = "主题呼吸光", motion = "glow",
                color = string.Format("#{0:X2}{1:X2}{2:X2}", accent.R, accent.G, accent.B) };
            glow = PetAlertEffect.Prepare(role, new[] { spec })[0];
        }
        return glow;
    }

    internal PetAlertEffect Effect(ReminderOccurrence item, PetAlertEffect fallback)
    {
        if (item == null || ReminderStore.Study(item.Event)) return fallback;
        PetAlertEffect effect;
        if (item.Event.Important && byScene.TryGetValue("important", out effect)) return effect;
        if (byScene.TryGetValue(ReminderVoice.Scene(item), out effect)) return effect;
        return byScene.TryGetValue("reminder", out effect) ? effect : fallback;
    }

    private void ResolveEffects(PetCharacterPack pack)
    {
        var available = pack.AlertEffects.ToDictionary(effect => effect.id, StringComparer.Ordinal);
        if (motifs != null)
        {
            PetPackAssets.Require(motifs.All(m => m != null && m.image == null && m.images == null &&
                (m.motion == "glow" || m.motion == "scatter")), "日程专用图案仅支持 glow 或 scatter 矢量特效。");
            foreach (var motif in PetAlertEffect.Prepare(pack, motifs))
            {
                PetPackAssets.Require(!available.ContainsKey(motif.id), "日程图案与角色特效重名：" + motif.id);
                available.Add(motif.id, motif);
            }
        }
        if (effects == null) return;
        foreach (var pair in effects)
        {
            PetPackAssets.Require(pair.Key == "important" || (ReminderVoice.Scenes.Contains(pair.Key) &&
                pair.Key != "upcoming" && pair.Key != "followUp"), "未知日程特效场景：" + pair.Key);
            PetPackAssets.Require(pair.Value != null && available.ContainsKey(pair.Value), "当前角色没有该日程特效：" + pair.Value);
            byScene.Add(pair.Key, available[pair.Value]);
        }
    }

    internal static ReminderProfile Load(PetCharacterPack pack)
    {
        var assets = pack.Assets;
        string name = assets.IsEmbedded ? "Characters." + pack.id + ".Reminders.json" : "Reminders.json";
        var profile = assets.Contains(name) ? assets.Json<ReminderProfile>(name) : new ReminderProfile();
        PetPackAssets.Require(profile.voice == null || pack.reminderVoice == null,
            "请在 Reminders.json 的 voice 和 pet.json 的 reminderVoice 中择一配置日程台词。");
        profile.voice = profile.voice ?? pack.reminderVoice;
        if (profile.voice != null) profile.voice.Validate();
        profile.ResolveEffects(pack);
        return profile;
    }
}
