using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Built-in portraits only. Positions and paths use the original 1024 x 1536 canvas.
// The timer case and the visible fingers move as a single sprite. Digits stay live.
internal sealed class PetTimerCase
{
    public string asset { get; set; }
    public double[] bounds { get; set; }
    public string fingers { get; set; }

    internal void Register(string portrait)
    {
        PetPackAssets.Require(asset != null && asset != portrait && PetPackAssets.Embedded.Contains(asset) &&
            bounds != null && bounds.Length == 4 && bounds.All(v => v >= 0) &&
            bounds[2] > 0 && bounds[3] > 0 && bounds[0] + bounds[2] <= 1024 &&
            bounds[1] + bounds[3] <= 1536, "表壳或位置无效：" + portrait);
        AppResources.AddLayer(portrait, Compose);
    }

    private BitmapSource Compose(BitmapSource portrait)
    {
        var canvas = new Rect(0, 0, portrait.PixelWidth, portrait.PixelHeight);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(portrait, canvas);
            dc.DrawImage(AppResources.Image(asset, 900), new Rect(bounds[0], bounds[1], bounds[2], bounds[3]));
            if (fingers != null)
            {
                dc.PushClip(Geometry.Parse(fingers));
                dc.DrawImage(portrait, canvas);
                dc.Pop();
            }
        }
        var result = new RenderTargetBitmap(portrait.PixelWidth, portrait.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        return result;
    }
}
