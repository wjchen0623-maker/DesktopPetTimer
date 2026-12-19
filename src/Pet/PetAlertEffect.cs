using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class PetAlertEffect
{
    public string id { get; set; }
    public string label { get; set; }
    public string motion { get; set; }
    public string color { get; set; }
    public string accent { get; set; }
    public string shape { get; set; }
    public string detail { get; set; }
    public string[] suits { get; set; }
    public string image { get; set; }
    public string[] images { get; set; }
    public int size { get; set; }
    internal Color Glow { get; private set; }
    internal Brush Dial { get; private set; }
    internal DrawingImage Sprite { get; private set; }
    internal BitmapSource[] Textures { get; private set; }

    internal static PetAlertEffect[] Load(PetCharacterPack pack)
    {
        var effects = pack.alertEffects == null
            ? new[] { new PetAlertEffect { id = "soft-glow", label = "柔和呼吸光", motion = "glow", color = "#B6CBD5" } }
            : pack.Assets.Json<PetAlertEffect[]>(pack.alertEffects);
        return Prepare(pack, effects);
    }

    internal static PetAlertEffect[] Prepare(PetCharacterPack pack, PetAlertEffect[] effects)
    {
        PetPackAssets.Require(effects.Length >= 1 && effects.Length <= 16, "每个角色须有 1 至 16 个提醒特效。");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var effect in effects)
        {
            PetPackAssets.Require(effect != null, "提醒特效为空。");
            PetCharacterPack.CheckId(effect.id);
            PetCharacterPack.CheckLabel(effect.label);
            PetPackAssets.Require(ids.Add(effect.id), "同角色提醒特效 ID 重复：" + effect.id);
            effect.Glow = ParseColor(effect.color);
            var c = effect.Glow;
            effect.Dial = new SolidColorBrush(Color.FromRgb((byte)(c.R / 3), (byte)(c.G / 3), (byte)(c.B / 3)));
            effect.Dial.Freeze();
            switch (effect.motion)
            {
                case "glow":
                    effect.size = 24;
                    var light = new RadialGradientBrush();
                    light.GradientStops.Add(new GradientStop(Colors.White, 0));
                    light.GradientStops.Add(new GradientStop(c, 0.38));
                    light.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
                    effect.Sprite = new DrawingImage(new GeometryDrawing(light, null,
                        new EllipseGeometry(new Point(12, 12), 12, 12)));
                    effect.Sprite.Freeze();
                    break;
                case "cards":
                case "rabbits":
                    PetPackAssets.Require(pack.Assets.IsEmbedded && pack.id == "sparxie", "牌阵和兔偶属于火花。");
                    if (effect.motion == "cards")
                        PetPackAssets.Require(effect.suits != null && effect.suits.Length == 4 && effect.suits.All(s => !string.IsNullOrEmpty(s) && s.Length <= 2), "牌阵需要四个花色。");
                    else if (effect.images != null)
                        effect.LoadTextures(pack.Assets);
                    else
                    {
                        PetPackAssets.Require(effect.image != null && effect.image.EndsWith(".png", StringComparison.OrdinalIgnoreCase), "兔偶需要角色内的 PNG 贴图。");
                        effect.Textures = new[] { AppResources.Image(effect.image, 256) };
                    }
                    break;
                case "scatter":
                // Existing packs can keep their vector motif definitions.
                case "orbit":
                case "fan":
                case "rise":
                case "fall":
                    PetPackAssets.Require(effect.size >= 10 && effect.size <= 56, "粒子尺寸应为 10 至 56。");
                    if (effect.images != null)
                    {
                        effect.LoadTextures(pack.Assets);
                        break;
                    }
                    var group = new DrawingGroup();
                    using (var dc = group.Open())
                    {
                        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 32, 32));
                        var fill = new SolidColorBrush(c);
                        var ink = new SolidColorBrush(ParseColor(effect.accent));
                        dc.DrawGeometry(fill, new Pen(ink, 1.1), ParseShape(effect.shape));
                        if (effect.detail != null)
                            dc.DrawGeometry(ink, new Pen(ink, 0.75), ParseShape(effect.detail));
                    }
                    effect.Sprite = new DrawingImage(group);
                    effect.Sprite.Freeze();
                    break;
                default: throw new System.IO.InvalidDataException("未知的提醒运动方式：" + effect.motion);
            }
        }
        return effects;
    }

    private void LoadTextures(PetPackAssets assets)
    {
        PetPackAssets.Require(image == null && images.Length >= 1 && images.Length <= 8 &&
            images.Distinct(StringComparer.OrdinalIgnoreCase).Count() == images.Length,
            "提醒特效须提供 1 至 8 个不同的 PNG 图案。");
        Textures = new BitmapSource[images.Length];
        for (int i = 0; i < images.Length; i++)
        {
            string name = images[i];
            assets.CheckImage(name, 256, 256);
            Textures[i] = assets.Image(name);
            PetPackAssets.Require(Textures[i].PixelWidth == 256 && Textures[i].PixelHeight == 256,
                "提醒特效图案须为 256 × 256 PNG：" + name);
        }
    }

    private static Color ParseColor(string value)
    {
        PetPackAssets.Require(value != null && Regex.IsMatch(value, @"\A#[0-9a-fA-F]{6}\z"), "提醒配色须为 #RRGGBB。");
        return (Color)ColorConverter.ConvertFromString(value);
    }

    private static Geometry ParseShape(string path)
    {
        PetPackAssets.Require(!string.IsNullOrWhiteSpace(path) && path.Length <= 2048, "粒子图案路径为空或过长。");
        var geometry = Geometry.Parse(path);
        PetPackAssets.Require(!geometry.Bounds.IsEmpty && new Rect(-1, -1, 34, 34).Contains(geometry.Bounds), "粒子图案超出 32 × 32 画布。");
        return geometry;
    }

    public override string ToString() { return label; }
}
