using Android.Content;
using Android.Graphics;
using Android.Views;

namespace DesktopPetTimer.Mobile;

internal sealed class PetView : View
{
    private readonly Paint paint = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private Bitmap? portrait;
    private PetPose? pose;
    private string text = "00:00:00";
    private bool alert;
    private long alertStart;

    internal PetView(Context context) : base(context)
    {
        ContentDescription = "桌宠计时器";
        paint.SetTypeface(Typeface.Create("monospace", TypefaceStyle.Bold));
        paint.TextAlign = Paint.Align.Center;
    }

    internal void SetPose(PetPose value)
    {
        if (pose?.Key == value.Key) return;
        var image = PetCatalog.Load(Context!, value);
        portrait?.Dispose();
        portrait = image;
        pose = value;
        Invalidate();
    }

    internal void RefreshCountdown()
    {
        var remaining = Countdown.RemainingText(Context!);
        bool nowAlerting = Countdown.Alerting(Context!);
        if (nowAlerting && !alert) alertStart = Android.OS.SystemClock.UptimeMillis();
        if (text == remaining && alert == nowAlerting) return;
        text = remaining;
        alert = nowAlerting;
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (portrait is null || pose is null) return;
        float scale = Math.Min(Width / (float)portrait.Width, Height / (float)portrait.Height);
        float w = portrait.Width * scale, h = portrait.Height * scale;
        float left = (Width - w) / 2, top = (Height - h) / 2;
        using var bounds = new RectF(left, top, left + w, top + h);
        paint.Color = Color.White;
        paint.Alpha = 255;
        canvas.DrawBitmap(portrait, null, bounds, paint);
        var d = pose.Screen;
        float x = left + w * (d[0] + d[2] / 2), y = top + h * (d[1] + d[3] / 2);
        float dialWidth = w * d[2], dialHeight = h * d[3];
        paint.TextSize = Math.Max(1, dialHeight * .9f);
        float measured = paint.MeasureText(text);
        if (measured > dialWidth * .94f) paint.TextSize *= dialWidth * .94f / measured;
        paint.Color = alert ? Color.ParseColor("#FFF3B4") : Color.White;
        paint.SetShadowLayer(Math.Max(1, paint.TextSize * .11f), 0, 0, Color.Black);
        canvas.DrawText(text, x, y - (paint.Ascent() + paint.Descent()) / 2, paint);
        paint.ClearShadowLayer();
        if (!alert) return;
        float pulse = .5f + .5f * (float)Math.Sin((Android.OS.SystemClock.UptimeMillis() - alertStart) / 220.0);
        paint.Color = Color.Argb((int)(90 + 110 * pulse), 255, 194, 222);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = Math.Max(2, scale * 8);
        using var dial = new RectF(x - dialWidth / 2, y - dialHeight / 2, x + dialWidth / 2, y + dialHeight / 2);
        canvas.DrawRoundRect(dial, dialHeight / 5, dialHeight / 5, paint);
        paint.SetStyle(Paint.Style.Fill);
        PostInvalidateDelayed(50);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { portrait?.Dispose(); paint.Dispose(); }
        base.Dispose(disposing);
    }
}
