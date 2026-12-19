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
        return Resize(new CroppedBitmap(image, new Int32Rect(x,y,side,side)), 96);
    }

    private DrawingBrush DrawHeader(string pattern)
    {
        if (pattern == "wings" || pattern == "petals") return DrawCostumeHeader(pattern);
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
