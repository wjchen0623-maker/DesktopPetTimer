using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// All fields are optional. A role pack supplies data, never WPF markup.
internal sealed class CharacterThemeSpec
{
    public string accent { get; set; }
    public string trim { get; set; }
    public string background { get; set; }
    public string ink { get; set; }
    public string timerInk { get; set; }
    public string button { get; set; }
    public string pattern { get; set; }
    public string caption { get; set; }
}

internal sealed class CharacterStyle
{
    internal readonly Color Accent, Trim, Ground, Ink;
    internal readonly Color? Button;
    internal bool Light { get { return Luminance(Ground) > .45; } }
    internal readonly BitmapSource Portrait;
    internal readonly DrawingBrush Header;
    internal readonly string Name, Caption;

    internal CharacterStyle(PetCharacterPack pack)
    {
        var pose = pack.Appearances[0];
        var image = pose.Image;
        var spec = pack.theme ?? new CharacterThemeSpec();
        Color accent, trim, ground, ink, button;
        if (!TryColor(spec.accent, out accent)) accent = SampleAccent(image);
        Ground = TryColor(spec.background, out ground) ? ground : Mix(Color.FromRgb(14,15,19),accent,.055);
        Accent = Readable(accent, Ground, 4.5);
        Trim = TryColor(spec.trim, out trim) ? trim : Mix(accent, Colors.White, .45);
        Ink = Readable(TryColor(spec.ink, out ink) ? ink :
            Mix(Light ? Colors.Black : Colors.White, Trim, .10), Ground, 7);
        Button = TryColor(spec.button, out button) ? button : (Color?)null;
        Name = pack.name;
        Caption = string.IsNullOrWhiteSpace(spec.caption) || spec.caption.Length > 40 ? "桌宠计时" : spec.caption.Trim();
        Portrait = CropPortrait(image, pose.Head);
        Header = DrawHeader(spec.pattern);
    }

    // Read the dial itself, since its background can differ from the dialog palette.
    internal static SolidColorBrush TimerBrush(CharacterThemeSpec theme, BitmapSource image, Rect screen)
    {
        Color ink;
        if (theme == null || (!TryColor(theme.timerInk, out ink) && !TryColor(theme.accent, out ink)))
            ink = SampleAccent(image);
        int x = Math.Min(image.PixelWidth - 1, (int)((screen.X + screen.Width / 2) * image.PixelWidth));
        int y = Math.Min(image.PixelHeight - 1, (int)((screen.Y + screen.Height / 2) * image.PixelHeight));
        var pixel = new byte[4];
        var source = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        source.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        var face = Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        var brush = new SolidColorBrush(Readable(ink, face, 7));
        brush.Freeze();
        return brush;
    }

    private static bool TryColor(string text, out Color color)
    {
        int rgb;
        color = Colors.Transparent;
        if (text == null || text.Length != 7 || text[0] != '#' ||
            !int.TryParse(text.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb)) return false;
        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    internal static Color Mix(Color a, Color b, double t)
    {
        return Color.FromRgb((byte)Math.Round(a.R+(b.R-a.R)*t), (byte)Math.Round(a.G+(b.G-a.G)*t), (byte)Math.Round(a.B+(b.B-a.B)*t));
    }

    private static double Linear(byte channel)
    {
        double value = channel / 255.0;
        return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
    }
    internal static double Luminance(Color color)
    {
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }

    internal static double Contrast(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }

    internal static Color Readable(Color text, Color background, double ratio)
    {
        var end = Contrast(Colors.White,background) > Contrast(Colors.Black,background) ? Colors.White : Colors.Black;
        // Test the original hue first, then move towards the higher-contrast endpoint.
        for (int step = 0; step < 20; step++)
        {
            var candidate = Mix(text,end,step*.05);
            if (Contrast(candidate,background) >= ratio) return candidate;
        }
        return end;
    }

    private static Color SampleAccent(BitmapSource image)
    {
        // Hue votes combine coverage and chroma; transparent margins, neutral hair
        // and skin highlights must not overwhelm a smaller costume accent.
        var small = Resize(image, 64);
        var rgba = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[rgba.PixelWidth * rgba.PixelHeight * 4];
        rgba.CopyPixels(pixels, rgba.PixelWidth * 4, 0);
        var votes = new double[24];
        var sums = new double[24,3];
        for (int i=0; i<pixels.Length; i+=4)
        {
            if (pixels[i+3] < 160) continue;
            byte b=pixels[i], g=pixels[i+1], r=pixels[i+2];
            var color = System.Drawing.Color.FromArgb(r,g,b);
            int chroma = Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b));
            if (chroma < 18) continue;
            float hue = color.GetHue();
            int bin = (int)((hue + 7.5) / 15) % votes.Length;
            double weight = chroma * (double)chroma * (hue >= 8 && hue < 48 && r > 185 && g > 122 && b > 90 ? .18 : 1);
            votes[bin] += weight;
            sums[bin,0] += r*weight; sums[bin,1] += g*weight; sums[bin,2] += b*weight;
        }
        int best = 0;
        for (int i=1; i<votes.Length; i++) if (votes[i] > votes[best]) best = i;
        if (votes[best] == 0) return Color.FromRgb(168,178,188);
        return Color.FromRgb((byte)(sums[best,0]/votes[best]), (byte)(sums[best,1]/votes[best]), (byte)(sums[best,2]/votes[best]));
    }

    internal static BitmapSource Resize(BitmapSource image, int width)
    {
        double scale = (double)width / image.PixelWidth;
        var bitmap = new TransformedBitmap(image, new ScaleTransform(scale,scale));
        bitmap.Freeze();
        return bitmap;
    }

    internal static BitmapSource CropPortrait(BitmapSource image, Point head)
    {
        int width = image.PixelWidth, height = image.PixelHeight;
        int side = Math.Max(1, (int)(Math.Min(width,height)*.46));
        int x = Math.Max(0, Math.Min(width-side, (int)(width*head.X-side*.5)));
        int y = Math.Max(0, Math.Min(height-side, (int)(height*head.Y-side*.54)));
        // A transformed crop would keep the entire portrait alive for the lifetime of the theme.
        var avatar = new WriteableBitmap(Resize(new CroppedBitmap(image, new Int32Rect(x,y,side,side)), 96));
        avatar.Freeze();
        return avatar;
    }

    private DrawingBrush DrawHeader(string pattern)
    {
        if (pattern == "wings" || pattern == "petals" || pattern == "starlight" || pattern == "thunderfan")
            return DrawCostumeHeader(pattern);
        var ground = Mix(Color.FromRgb(14,16,20), Accent, .15);
        var lines = new SolidColorBrush(Mix(ground, Trim, .32));
        var wash = new SolidColorBrush(Mix(ground, Accent, .21));
        var bounds = new Rect(0,0,40,40);
        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
        using (var dc = group.Open())
        {
            dc.DrawRectangle(new SolidColorBrush(ground), null, bounds);
            var pen = new Pen(lines, .9);
            switch (pattern)
            {
                case "plaid":
                    dc.DrawRectangle(wash, null, new Rect(0,0,10,40));
                    dc.DrawRectangle(wash, null, new Rect(0,0,40,10));
                    dc.DrawGeometry(null, pen, Geometry.Parse("M25,0 V40 M0,25 H40")); break;
                case "ruled":
                    dc.DrawGeometry(null, pen, Geometry.Parse("M0,12 H40 M0,32 H40 M7,0 V40"));
                    dc.DrawGeometry(wash, null, Geometry.Parse("M29,0 H35 V12 L32,9 L29,12 Z")); break;
                default:
                    dc.DrawGeometry(null, pen, Geometry.Parse("M20,5 L35,20 L20,35 L5,20 Z"));
                    dc.DrawEllipse(lines, null, new Point(20,20), 1.4, 1.4); break;
            }
        }
        var brush = new DrawingBrush(group) { TileMode=TileMode.Tile, ViewportUnits=BrushMappingMode.Absolute,
            ViewboxUnits=BrushMappingMode.Absolute, Viewport=bounds, Viewbox=bounds };
        brush.Freeze();
        return brush;
    }

    // One ornament per header. Keeping the left half quiet leaves room for the portrait and title.
    private DrawingBrush DrawCostumeHeader(string pattern)
    {
        var bounds = new Rect(0,0,360,50);
        var end = Mix(Ground, Button ?? Accent, Light ? .17 : .33);
        var thread = new Pen(new SolidColorBrush(Mix(end,Trim, Light ? .60 : .55)), .85);
        var wash = new SolidColorBrush(Mix(end,Accent,Light ? .15 : .26));
        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
        using (var dc = group.Open())
        {
            dc.DrawRectangle(new LinearGradientBrush(Ground,end,0),null,bounds);
            // Centre-crop a narrow menu so the stitching stays to the right of its two-line label.
            dc.PushTransform(new TranslateTransform(-40,0));
            if (pattern == "wings")
            {
                dc.DrawGeometry(wash,thread,Geometry.Parse("M228,49 Q248,23 296,3 Q279,28 244,43 Z M245,43 Q276,25 320,22 Q291,40 255,46 Z"));
                dc.DrawGeometry(null,thread,Geometry.Parse("M196,50 Q243,43 281,16 M252,45 Q280,37 299,29 M305,50 L348,7"));
                dc.DrawGeometry(thread.Brush,null,Geometry.Parse("M303,10 L305,5 L307,10 L305,15 Z M223,32 L224.5,29 L226,32 L224.5,35 Z"));
            }
            else if (pattern == "starlight")
            {
                // Kira's ribbon, a pair of beamed notes and the four-pointed star on her costume.
                dc.DrawGeometry(wash,thread,Geometry.Parse(
                    "M205,51 C247,12 285,65 342,1 C292,73 238,25 205,51 Z"));
                dc.DrawGeometry(null,thread,Geometry.Parse("M224,49 Q242,38 267,45 M304,20 Q319,15 332,1"));
                dc.DrawGeometry(thread.Brush,null,Geometry.Parse(
                    "M258,29 V16 L275,12 V25 H273.5 V16 L259.5,19.3 V29 Z " +
                    "M232,25 Q236,25 237,19 Q238,25 242,25 Q238,25 237,31 Q236,25 232,25 Z " +
                    "M308,31 L310,27 L312,31 L310,35 Z"));
                dc.DrawEllipse(thread.Brush,null,new Point(255,29),4.5,3);
                dc.DrawEllipse(thread.Brush,null,new Point(270.5,25),4.5,3);
                dc.DrawGeometry(wash,thread,Geometry.Parse(
                    "M292,7 Q293,20 303,21 Q293,22 292,35 Q291,22 281,21 Q291,20 292,7 Z"));
                dc.DrawGeometry(thread.Brush,null,Geometry.Parse("M292,16 L294,21 L292,26 L290,21 Z"));
            }
            else if (pattern == "thunderfan")
            {
                // Keqing's folded fan with a lightning-shaped inlay.
                dc.DrawGeometry(null,thread,Geometry.Parse("M188,51 L232,29 L240,32 M287,34 L328,14 L322,24 L350,10"));
                dc.DrawGeometry(wash,thread,Geometry.Parse(
                    "M266,43 L231,21 Q235,13 245,14 Q250,7 258,9 Q266,4 274,9 Q282,7 287,14 Q297,13 301,21 Z"));
                dc.DrawGeometry(null,thread,Geometry.Parse(
                    "M245,14 L263,40 M258,9 L262,30 M274,9 L270,30 M287,14 L269,40 M238,25 Q266,4 294,25"));
                dc.DrawGeometry(thread.Brush,null,Geometry.Parse(
                    "M270,12 L260,26 H266 L263,34 L273,22 H267 Z M262,42 L266,38 L270,42 L266,46 Z " +
                    "M217,26 L219,21 L221,26 L219,31 Z M311,13 L313,9 L315,13 L313,17 Z"));
            }
            else
            {
                // A plum blossom and a gilt cord recall the kimono embroidery.
                dc.DrawGeometry(null,thread,Geometry.Parse("M168,52 C206,53 208,28 245,30 S301,46 324,-3 M180,52 C208,52 214,33 242,34"));
                var petal = Geometry.Parse("M0,0 C-2,-4 -10,-8 -8,-14 Q-7,-18 -3,-16 L0,-19 Q9,-19 8,-12 C7,-7 3,-3 0,0 Z");
                dc.PushTransform(new TranslateTransform(267,26));
                for (int i=0; i<5; i++)
                {
                    dc.PushTransform(new RotateTransform(72*i));
                    dc.DrawGeometry(wash,thread,petal);
                    dc.Pop();
                }
                dc.DrawEllipse(thread.Brush,null,new Point(0,0),2.3,2.3);
                dc.Pop();
            }
            dc.Pop();
        }
        var brush = new DrawingBrush(group) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds,
            Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center };
        brush.Freeze();
        return brush;
    }
}
