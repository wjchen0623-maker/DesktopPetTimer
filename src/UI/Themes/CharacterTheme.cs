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
        var ground = style.Ground;
        var ink = style.Ink;
        var surface = CharacterStyle.Mix(ground,accent,style.Light ? .055 : .105);
        var bubble = CharacterStyle.Mix(ground,accent,style.Light ? .025 : .075);
        var inset = style.Light ? CharacterStyle.Mix(ground,Colors.White,.72) : CharacterStyle.Mix(Colors.Black,ground,.73);
        Set("WindowFill", ground);
        Set("Inset", inset);
        Set("Surface", surface);
        Set("BubbleFill", bubble);
        Set("Accent", accent);
        Set("Ink", ink);
        Set("Muted", CharacterStyle.Readable(CharacterStyle.Mix(ink,ground,.27),surface,4.5));
        Set("Placeholder", CharacterStyle.Readable(CharacterStyle.Mix(ink,ground,.44),inset,4.5));
        Set("Outline", CharacterStyle.Mix(ground,style.Light ? accent : style.Trim,style.Light ? .40 : .32));
        Set("DisclosureTint", CharacterStyle.Readable(CharacterStyle.Mix(ink,style.Trim,.60),surface,4.5));
        Set("Highlight", style.Button.HasValue ? CharacterStyle.Mix(style.Button.Value,style.Trim,.52) :
            CharacterStyle.Mix(accent,Colors.White,.35));
        Set("Hover", CharacterStyle.Mix(ground,accent,.25));
        Set("Selected", CharacterStyle.Mix(ground,accent,.35));
        Set("ScrollHandle", CharacterStyle.Mix(ground,accent,.67));
        // Checked controls and calendar selections share ordinary body text.
        // A solid action button can independently use the costume's deeper dye.
        var primary = CharacterStyle.Readable(CharacterStyle.Mix(ground,accent,.74),ink,4.5);
        Set("Primary",primary);
        var action = style.Button ?? primary;
        Set("ActionFill",action);
        Set("ActionInk",CharacterStyle.Contrast(ink,action) >= 4.5 ? ink :
            CharacterStyle.Readable(CharacterStyle.Mix(Colors.White,style.Trim,.08),action,4.5));
        Set("Error",CharacterStyle.Readable(style.Light ? Color.FromRgb(151,47,74) : Color.FromRgb(255,171,175),bubble,4.5));
        tokens["CharacterHeader"] = style.Header;
        tokens["CharacterPortrait"] = style.Portrait;
        tokens["CharacterName"] = style.Name;
        tokens["CharacterCaption"] = style.Caption;
        tokens["CharacterThoughtArt"] = pack.ThoughtArt;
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
