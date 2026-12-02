using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// One pet per UI thread. All windows, including detached popups, share its palette.
internal sealed class CharacterTheme
{
    [ThreadStatic] private static CharacterTheme current;
    private readonly ConditionalWeakTable<PetCharacterPack, CharacterStyle> styles = new ConditionalWeakTable<PetCharacterPack, CharacterStyle>();
    private readonly Dictionary<string, ColorSource> colors = new Dictionary<string, ColorSource>();
    private readonly ResourceDictionary tokens = new ResourceDictionary();
    private PetCharacterPack active;
    internal CharacterStyle Style { get; private set; }

    private sealed class ColorSource : DependencyObject
    {
        internal static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(Color), typeof(ColorSource));
    }

    internal static CharacterTheme Current
    {
        get
        {
            if (current == null) Use(PetAppearance.All[0].Character);
            return current;
        }
    }

    internal static void Use(PetCharacterPack pack)
    {
        if (current == null) current = new CharacterTheme();
        if (!ReferenceEquals(current.active, pack)) current.Update(pack);
    }

    internal void Attach(ResourceDictionary resources)
    {
        if (!resources.MergedDictionaries.Contains(tokens)) resources.MergedDictionaries.Add(tokens);
    }

    internal Brush Brush(string key) { return (Brush)tokens[key]; }

    private void Set(string key, Color value)
    {
        ColorSource source;
        if (!colors.TryGetValue(key, out source))
        {
            source = new ColorSource();
            var brush = new SolidColorBrush();
            // C# controls that obtained a brush through FindResource keep the same
            // instance. The binding also prevents template sealing from freezing it.
            BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding
            { Source = source, Path = new PropertyPath(ColorSource.ValueProperty), Mode = BindingMode.OneWay });
            colors.Add(key, source);
            tokens[key] = brush;
        }
        source.SetValue(ColorSource.ValueProperty, value);
    }

    private void Update(PetCharacterPack pack)
    {
        var style = styles.GetValue(pack, key => new CharacterStyle(key));
        var accent = style.Accent;
        var ground = CharacterStyle.Mix(Color.FromRgb(14,15,19),accent,.055);
        var ink = CharacterStyle.Mix(Colors.White,style.Trim,.10);
        Set("WindowFill", ground);
        Set("Inset", CharacterStyle.Mix(Colors.Black,ground,.73));
        Set("Surface", CharacterStyle.Mix(ground,accent,.105));
        Set("BubbleFill", CharacterStyle.Mix(ground,accent,.075));
        Set("Accent", accent);
        Set("Ink", ink);
        Set("Muted", CharacterStyle.Mix(ink,ground,.27));
        Set("Placeholder", CharacterStyle.Mix(ink,ground,.44));
        Set("Outline", CharacterStyle.Mix(ground,style.Trim,.32));
        Set("DisclosureTint", CharacterStyle.Mix(ink,style.Trim,.60));
        Set("Highlight", CharacterStyle.Mix(accent,Colors.White,.35));
        Set("Hover", CharacterStyle.Mix(ground,accent,.25));
        Set("Selected", CharacterStyle.Mix(ground,accent,.35));
        Set("ScrollHandle", CharacterStyle.Mix(ground,accent,.67));
        var primary = CharacterStyle.Mix(ground,accent,.74);
        while ((CharacterStyle.Luminance(ink)+.05)/(CharacterStyle.Luminance(primary)+.05) < 4.5)
            primary = CharacterStyle.Mix(primary,ground,.08);
        Set("Primary",primary);
        Set("Error",Color.FromRgb(255,171,175));
        tokens["CharacterHeader"] = style.Header;
        tokens["CharacterPortrait"] = style.Portrait;
        tokens["CharacterName"] = style.Name;
        tokens["CharacterCaption"] = style.Caption;
        Style = style;
        active = pack;
    }

    internal System.Drawing.Icon TrayIcon()
    {
        // A 32px PNG in a single-entry ICO, entirely managed and owned by the caller.
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(CharacterStyle.Resize(Style.Portrait,32)));
        using (var png = new MemoryStream())
        using (var ico = new MemoryStream())
        using (var writer = new BinaryWriter(ico))
        {
            encoder.Save(png);
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)1);
            writer.Write((byte)32); writer.Write((byte)32); writer.Write((ushort)0);
            writer.Write((ushort)1); writer.Write((ushort)32); writer.Write((int)png.Length); writer.Write(22);
            png.Position = 0; png.CopyTo(ico); ico.Position = 0;
            using (var icon = new System.Drawing.Icon(ico)) return (System.Drawing.Icon)icon.Clone();
        }
    }
}
