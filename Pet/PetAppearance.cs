using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class PetAppearance
{
    internal static readonly PetAppearance[] All =
    {
        new PetAppearance("portrait-original", "立绘", "原始表情 · 双手捧着", "Pet.png", new Rect(0.3714, 0.2929, 0.2571, 0.0548),
            new PetIdleAction("portrait-original-wave", "微笑挥手", delegate { return PetIdleClip.Wave; })),
        new PetAppearance("portrait-happy", "立绘", "开心 · 举过头顶", "PortraitHappy.png", new Rect(0.3564, 0.0293, 0.2852, 0.0586)),
        new PetAppearance("portrait-angry", "立绘", "生气 · 叉腰悬挂", "PortraitAngry.png", new Rect(0.3789, 0.3034, 0.2422, 0.0508),
            new PetIdleAction("portrait-angry-stomp", "生气跺脚", PetIdleClip.CreateAngryStomp),
            new PetIdleAction("portrait-angry-point", "指人质问 · 别摸鱼", PetIdleClip.CreateAngryPoint),
            new PetIdleAction("portrait-angry-encourage", "俯身鼓劲 · 打起精神", PetIdleClip.CreateAngryEncourage)),
        new PetAppearance("portrait-uneasy", "立绘", "不安 · 抱臂斜挎", "PortraitUneasy.png", new Rect(0.3730, 0.4160, 0.2412, 0.0508)),
        new PetAppearance("chibi-original", "Q 版", "原始表情 · 双手捧着", "ChibiStanding.png", new Rect(0.410, 0.452, 0.181, 0.057)),
        new PetAppearance("chibi-happy", "Q 版", "开心 · 举过头顶", "ChibiHappy.png", new Rect(0.2868, 0.0438, 0.4283, 0.0943)),
        new PetAppearance("chibi-angry", "Q 版", "生气 · 叉腰悬挂", "ChibiAngry.png", new Rect(0.3988, 0.4872, 0.2039, 0.0642)),
        new PetAppearance("chibi-uneasy", "Q 版", "不安 · 抱臂斜挎", "ChibiUneasy.png", new Rect(0.3545, 0.5033, 0.2930, 0.0553))
    };

    internal readonly string Id, Style, Label, ResourceName;
    internal readonly Rect Screen;
    internal readonly ReadOnlyCollection<PetIdleAction> IdleActions;
    private PetOutline cardOutline;
    internal bool SupportsIdleAnimation { get { return IdleActions.Count > 0; } }
    internal PetOutline CardOutline
    {
        get
        {
            // Opt in one appearance while the new effect is being evaluated.
            if (Id != "portrait-original") return null;
            return cardOutline ?? (cardOutline = new PetOutline(Image));
        }
    }
    internal Point Head
    {
        get
        {
            bool raisedArms = Id.EndsWith("-happy");
            return new Point(0.5, Style == "Q 版" ? (raisedArms ? 0.34 : 0.27) : (raisedArms ? 0.27 : 0.15));
        }
    }
    public string DisplayLabel { get { return Label; } }

    private PetAppearance(string id, string style, string label, string resourceName, Rect screen, params PetIdleAction[] idleActions)
    {
        Id = id;
        Style = style;
        Label = label;
        ResourceName = resourceName;
        Screen = screen;
        IdleActions = Array.AsReadOnly(idleActions);
    }

    internal static PetAppearance Find(string id)
    {
        return All.FirstOrDefault(item => item.Id == id) ?? All[0];
    }

    internal BitmapSource Image
    {
        get { return AppResources.Image(ResourceName); }
    }

    internal void Arrange(Image sprite, Grid screen, TextBlock digits, double width, double height, double padding)
    {
        ArrangeImage(Image, Screen, sprite, screen, digits, width, height, padding);
    }

    internal static void ArrangeImage(BitmapSource image, Rect timerScreen, Image sprite, Grid screen,
        TextBlock digits, double width, double height, double padding, bool setSource = true)
    {
        double scale = Math.Min(width / image.PixelWidth, height / image.PixelHeight);
        double artWidth = image.PixelWidth * scale;
        double artHeight = image.PixelHeight * scale;
        double left = padding + (width - artWidth) / 2;
        double top = padding + (height - artHeight) / 2;
        if (setSource) sprite.Source = image;
        sprite.Width = artWidth;
        sprite.Height = artHeight;
        Canvas.SetLeft(sprite, left);
        Canvas.SetTop(sprite, top);
        screen.Width = timerScreen.Width * artWidth;
        screen.Height = timerScreen.Height * artHeight;
        Canvas.SetLeft(screen, left + timerScreen.X * artWidth);
        Canvas.SetTop(screen, top + timerScreen.Y * artHeight);
        // Eight monospaced characters must fit inside every pose's timer.
        digits.FontSize = Math.Min(screen.Height * 0.78, screen.Width / 4.95);
    }
}
