using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;

// The same manifest describes bundled and creator artwork. Only built-in
// legacy clips can select a code-based player; authored clips use local data.
internal sealed class PetCharacterPack
{
    public sealed class ActionSpec
    {
        public string id { get; set; }
        public string label { get; set; }
        public string rig { get; set; }
        public string builtin { get; set; }
    }
    public sealed class Pose
    {
        public string id { get; set; }
        public string style { get; set; }
        public string label { get; set; }
        public string image { get; set; }
        public double[] screen { get; set; }
        public PetTimerCase timerCase { get; set; }
        public double[] head { get; set; }
        public double[] framing { get; set; }
        public string idleMotion { get; set; }
        public bool outline { get; set; }
        public ActionSpec[] actions { get; set; }
    }
    public int version { get; set; }
    public string id { get; set; }
    public string name { get; set; }
    public CharacterThemeSpec theme { get; set; }
    public string chatPersona { get; set; }
    public Dictionary<string, string> chatStickers { get; set; }
    public ReminderVoice reminderVoice { get; set; }
    internal ReminderProfile Reminders { get; private set; }
    public string entrance { get; set; }
    public string alertEffects { get; set; }
    public string thoughtBubble { get; set; }
    internal PetAlertEffect[] AlertEffects { get; private set; }
    internal PetThoughtArt ThoughtArt { get; private set; }
    public Pose[] poses { get; set; }
    internal PetAppearance[] Appearances { get; private set; }
    internal PetEntryMotion Entry { get; private set; }
    internal PetPackAssets Assets { get; private set; }

    internal static PetCharacterPack Read(PetPackAssets assets, string manifest)
    {
        var pack = assets.Json<PetCharacterPack>(manifest);
        PetPackAssets.Require(pack.version == 1, "角色包版本不受支持，请使用 version 1。");
        CheckId(pack.id); CheckLabel(pack.name);
        PetPackAssets.Require(pack.chatPersona == null || pack.chatPersona.Length <= 3000, "角色包的聊天性格最多 3000 字。");
        PetPackAssets.Require(pack.poses != null && pack.poses.Length > 0 && pack.poses.Length <= 32, "请提供 1 至 32 个姿态。");
        pack.Assets = assets;
        pack.AlertEffects = PetAlertEffect.Load(pack);
        pack.Reminders = ReminderProfile.Load(pack);
        pack.ThoughtArt = PetThoughtArt.Load(pack);
        if (pack.entrance != null)
        {
            pack.Entry = assets.Json<PetEntryMotion>(pack.entrance);
            pack.Entry.Validate();
        }
        var ids = new HashSet<string>();
        var actionIds = new HashSet<string>();
        pack.Appearances = pack.poses.Select(p => pack.MakeAppearance(p,ids,actionIds)).ToArray();
        if (pack.chatStickers != null)
            foreach (var sticker in pack.chatStickers)
                PetPackAssets.Require(ChatStickerLibrary.IsBuiltIn(sticker.Key) && pack.poses.Any(p => p.image == sticker.Value), "聊天表情需使用有效语义 ID 和角色自身的姿势图片。");
        return pack;
    }
    internal static void CheckId(string value)
    {
        PetPackAssets.Require(value != null && Regex.IsMatch(value,@"\A[a-z0-9][a-z0-9-]{0,63}\z"),"无效的角色、姿态或动作 ID：" + value);
    }
    internal static void CheckLabel(string value)
    { PetPackAssets.Require(!string.IsNullOrWhiteSpace(value) && value.Length<=80,"缺少名称或名称过长。"); }
    private static bool Unit(double[] v,int n)
    { return v != null && v.Length == n && v.All(x => x >= 0 && x <= 1); }

    private PetAppearance MakeAppearance(Pose p,HashSet<string> ids,HashSet<string> actionIds)
    {
        PetPackAssets.Require(p != null,"姿态为空。");
        CheckId(p.id); CheckLabel(p.style); CheckLabel(p.label);
        PetPackAssets.Require(ids.Add(p.id),"姿态 ID 重复：" + p.id);
        PetPackAssets.Require(Unit(p.screen,4) && p.screen[2]>0 && p.screen[3]>0 && p.screen[0]+p.screen[2]<=1 && p.screen[1]+p.screen[3]<=1 &&
            Unit(p.head,2),"表盘或头部锚点超出画布：" + p.id);
        PetPackAssets.Require(p.framing == null || (p.framing.Length == 2 &&
            p.framing[0] > 0 && p.framing[0] <= 2 && Math.Abs(p.framing[1]) <= 1), "立绘构图参数无效：" + p.id);
        PetPackAssets.Require(p.idleMotion == null || p.idleMotion == "bounce" || p.idleMotion == "shake" || p.idleMotion == "sway","未知的待机动作：" + p.idleMotion);
        Assets.CheckImage(p.image,1024,1536);
        if (Assets.IsEmbedded && p.timerCase != null)
            p.timerCase.Register(p.image);
        string prefix = Assets.IsEmbedded ? "" : "pack:" + id + "/";
        PetAppearance appearance = null;
        var specs = p.actions ?? new ActionSpec[0];
        PetPackAssets.Require(specs.Length<=48,"一个姿态的动作过多。");
        var actions = new List<PetIdleAction>();
        foreach (var spec in specs)
        {
            PetPackAssets.Require(spec != null,"动作为空。");
            CheckId(spec.id); CheckLabel(spec.label);
            PetPackAssets.Require(actionIds.Add(spec.id),"动作 ID 重复：" + spec.id);
            Func<PetIdleClip> play;
            if (spec.rig != null && spec.builtin == null)
            {
                var rig = PetLayeredMotion.Load(Assets,spec.rig,p.image);
                play = delegate { return PetIdleClip.Layered(appearance,rig); };
            }
            else
            {
                PetPackAssets.Require(Assets.IsEmbedded && spec.rig == null,"动作需要指定本包的 rig 文件：" + spec.id);
                switch (spec.builtin)
                {
                    case "stomp": play = PetIdleClip.CreateAngryStomp; break;
                    case "point": play = PetIdleClip.CreateAngryPoint; break;
                    case "encourage": play = PetIdleClip.CreateAngryEncourage; break;
                    default: throw new InvalidDataException("未知的内置动作：" + spec.builtin);
                }
            }
            actions.Add(new PetIdleAction(prefix+spec.id,spec.label,play));
        }
        appearance = new PetAppearance(this,p,prefix+p.id,actions.ToArray());
        return appearance;
    }
}

internal sealed class PetEntryMotion
{
    public double[][] offsets { get; set; }
    internal int Duration { get { return (int)offsets[offsets.Length-1][0]; } }
    internal void Validate()
    {
        PetLayeredMotion.CheckKeys(offsets,3,60000);
        var last = offsets[offsets.Length-1];
        PetPackAssets.Require(offsets.Length >= 2 && last[1] == 0 && last[2] == 0 &&
            offsets.All(k => Math.Abs(k[1])<=2 && Math.Abs(k[2])<=2),"入场轨迹必须收在站姿原点。");
    }
    internal Vector At(long time)
    { return new Vector(PetLayeredMotion.Value(offsets,time,1),PetLayeredMotion.Value(offsets,time,2)); }
}
