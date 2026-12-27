using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class PetAppearance
{
    // The first pose is the fallback for new and legacy preferences.
    internal static readonly PetAppearance[] All = typeof(PetAppearance).Assembly.GetManifestResourceNames()
        .Where(file => file.StartsWith("Characters.", StringComparison.Ordinal) && file.EndsWith(".pet.json", StringComparison.Ordinal))
        .Select(file => PetCharacterPack.Read(PetPackAssets.Embedded, file))
        .OrderByDescending(pack => pack.id == "sparxie")
        .ThenBy(pack => pack.id, StringComparer.Ordinal)
        .SelectMany(pack => pack.Appearances).ToArray();

    internal readonly PetCharacterPack Character;
    internal readonly string Id, Style, Label, ResourceName, IdleMotion;
    internal readonly Rect Screen;
    internal readonly Point Head;
    internal readonly ReadOnlyCollection<PetIdleAction> IdleActions;
    internal readonly bool ValidateOutlineOnImport;
    private readonly double imageScale, imageTopOffset;
    private readonly bool hasTimerCase;
    private SolidColorBrush timerInk;
    private static readonly FontFamily CaseDigits = new FontFamily("Arial");
    private PetOutline alertOutline;
    internal bool SupportsIdleAnimation { get { return IdleActions.Count > 0; } }
    internal PetOutline AlertOutline
    {
        get { return alertOutline ?? (alertOutline = new PetOutline(Image, ValidateOutlineOnImport)); }
    }
    public string DisplayLabel { get { return Label; } }

    internal PetAppearance(PetCharacterPack character, PetCharacterPack.Pose pose, string id, PetIdleAction[] actions)
    {
        Character = character;
        Id = id; Style = pose.style; Label = pose.label; ResourceName = pose.image; IdleMotion = pose.idleMotion;
        Screen = new Rect(pose.screen[0],pose.screen[1],pose.screen[2],pose.screen[3]);
        hasTimerCase = character.Assets.IsEmbedded && pose.timerCase != null;
        Head = new Point(pose.head[0],pose.head[1]);
        imageScale = pose.framing == null ? 1 : pose.framing[0];
        imageTopOffset = pose.framing == null ? 0 : pose.framing[1];
        // Older external packs can request early validation of a silhouette.
        ValidateOutlineOnImport = pose.outline;
        IdleActions = Array.AsReadOnly(actions);
    }

    internal static PetAppearance Find(string id)
    {
        return All.FirstOrDefault(item => item.Id == id) ?? All[0];
    }

    internal BitmapSource Image
    {
        get { return Character.Assets.Image(ResourceName); }
    }

    internal void Arrange(Image sprite, Grid screen, TextBlock digits, double width, double height, double padding)
    {
        ArrangeImage(Image, Screen, sprite, screen, digits, width, height, padding);
    }

    internal void ArrangeImage(BitmapSource image, Rect timerScreen, Image sprite, Grid screen,
        TextBlock digits, double width, double height, double padding, bool setSource = true)
    {
        double fit = Math.Min(width / image.PixelWidth, height / image.PixelHeight);
        double fittedHeight = image.PixelHeight * fit;
        double artWidth = image.PixelWidth * fit * imageScale;
        double artHeight = fittedHeight * imageScale;
        double left = padding + (width - artWidth) / 2;
        double top = padding + (height - fittedHeight) / 2 + fittedHeight * imageTopOffset;
        if (setSource) sprite.Source = image;
        sprite.Width = artWidth;
        sprite.Height = artHeight;
        Canvas.SetLeft(sprite, left);
        Canvas.SetTop(sprite, top);
        screen.Width = timerScreen.Width * artWidth;
        screen.Height = timerScreen.Height * artHeight;
        // Sample the resting pose only once. Animation frames keep the same ink.
        if (timerInk == null) timerInk = CharacterStyle.TimerBrush(Character.theme, Image, Screen);
        digits.Foreground = timerInk;
        digits.FontFamily = hasTimerCase ? CaseDigits : PetWindow.TimerFontFamily;
        Canvas.SetLeft(screen, left + timerScreen.X * artWidth);
        Canvas.SetTop(screen, top + timerScreen.Y * artHeight);
        // Reserve enough room for all six digits and both colons.
        digits.FontSize = hasTimerCase ? Math.Min(screen.Height * .82, screen.Width / 4.32)
            : Math.Min(screen.Height * .78, screen.Width / 4.95);
    }
}
