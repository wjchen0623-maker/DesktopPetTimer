using System;
using System.Windows;
using System.Windows.Media.Imaging;

internal sealed class PetAnimationFrame
{
    internal BitmapSource Image;
    internal Rect Screen;
    internal int UntilMilliseconds;
    internal Point? Head;
    internal string Caption;
    internal bool Anger;
}

// Frame, timer and cue coordinates are authored together for each action.
internal sealed class PetIdleClip
{
    internal readonly PetAnimationFrame[] Frames;
    internal int Duration { get { return Frames[Frames.Length - 1].UntilMilliseconds; } }
    private PetIdleClip(PetAnimationFrame[] frames) { Frames = frames; }
    private static readonly Lazy<PetIdleClip> wave = new Lazy<PetIdleClip>(CreateWave);
    internal static PetIdleClip Wave { get { return wave.Value; } }

    private static PetIdleClip CreateWave()
    {
        BitmapSource sheet = AppResources.Image("PortraitWave.png");
        var images = new BitmapSource[3];
        for (int i = 0; i < images.Length; i++)
        {
            images[i] = new CroppedBitmap(sheet, new Int32Rect(130 + i * 724, 0, 482, 724));
            images[i].Freeze();
        }
        int[] sequence = { 0, 1, 2, 1, 2, 1, 2, 0 };
        var frames = new PetAnimationFrame[sequence.Length];
        int elapsed = 0;
        for (int i = 0; i < frames.Length; i++)
        {
            elapsed += i == 0 || i == frames.Length - 1 ? 260 : 320;
            frames[i] = new PetAnimationFrame
            {
                Image = images[sequence[i]],
                Screen = new Rect(180.0 / 482, 225.0 / 724, 125.0 / 482, 37.0 / 724),
                UntilMilliseconds = elapsed
            };
        }
        return new PetIdleClip(frames);
    }

    internal static PetIdleClip CreateAngryStomp()
    {
        return AngrySheet("AngryStomp.png",
            new[] { new Rect(245, 291, 150, 48), new Rect(231, 326, 150, 48), new Rect(212, 295, 149, 49) },
            new[] { new Point(.54, .15), new Point(.52, .21), new Point(.49, .15) },
            new[] { -1, 0, 1, 2, 0, 1, 2, -1 },
            new[] { 160, 300, 160, 360, 300, 160, 900, 240 }, null, true);
    }

    internal static PetIdleClip CreateAngryPoint()
    {
        return AngrySheet("AngryPoint.png",
            new[] { new Rect(197, 319, 156, 52), new Rect(192, 319, 155, 52), new Rect(185, 321, 157, 50) },
            new[] { new Point(.535, .15), new Point(.523, .15), new Point(.51, .16) },
            new[] { -1, 0, 1, 2, 1, 0, -1 },
            new[] { 160, 300, 1400, 600, 850, 260, 240 }, "你怎么还在摸鱼？", false);
    }

    internal static PetIdleClip CreateAngryEncourage()
    {
        return AngrySheet("AngryEncourage.png",
            new[] { new Rect(235, 305, 133, 48), new Rect(233, 343, 134, 48), new Rect(230, 319, 143, 47) },
            new[] { new Point(.51, .15), new Point(.51, .23), new Point(.51, .16) },
            new[] { -1, 0, 1, 2, 1, 0, -1 },
            new[] { 160, 320, 1300, 650, 900, 300, 240 }, "快点打起精神啊！", false);
    }

    private static PetIdleClip AngrySheet(string resource, Rect[] screens, Point[] heads,
        int[] sequence, int[] holds, string caption, bool anger)
    {
        BitmapSource sheet = AppResources.Image(resource);
        var images = new BitmapSource[3];
        var displays = new Rect[3];
        for (int i = 0; i < 3; i++)
        {
            int x = sheet.PixelWidth * i / 3, width = sheet.PixelWidth * (i + 1) / 3 - x;
            images[i] = new CroppedBitmap(sheet, new Int32Rect(x, 0, width, sheet.PixelHeight));
            images[i].Freeze();
            Rect screen = screens[i];
            displays[i] = new Rect((screen.X + 1) / width, (screen.Y + 1) / sheet.PixelHeight,
                (screen.Width - 2) / width, (screen.Height - 2) / sheet.PixelHeight);
        }
        PetAppearance rest = PetAppearance.Find("portrait-angry");
        var frames = new PetAnimationFrame[sequence.Length];
        int elapsed = 0;
        for (int i = 0; i < frames.Length; i++)
        {
            int pose = sequence[i];
            elapsed += holds[i];
            frames[i] = new PetAnimationFrame
            {
                Image = pose < 0 ? rest.Image : images[pose],
                Screen = pose < 0 ? rest.Screen : displays[pose],
                Head = pose < 0 ? rest.Head : heads[pose],
                UntilMilliseconds = elapsed,
                Caption = pose >= 1 ? caption : null,
                Anger = pose >= 1 && anger
            };
        }
        return new PetIdleClip(frames);
    }
}
