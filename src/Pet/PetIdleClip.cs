using System;
using System.Windows;
using System.Windows.Media.Imaging;

internal sealed class PetAnimationFrame
{
    internal BitmapSource Image, PreviousImage;
    internal Rect Screen;
    internal Rect? ImageScreen, PreviousScreen;
    internal int UntilMilliseconds;
    internal Point? Head;
    internal string Caption;
    internal bool Anger;
    internal double Blend = 1;
    internal PetPoseMotion Motion = PetPoseMotion.Rest;
}

// Key times describe targets, not images to hard-cut between. Each sample derives
// its geometry and anchors from absolute elapsed time, independent of frame rate.
internal sealed class PetIdleClip
{
    internal readonly PetAnimationFrame[] Frames;
    internal int Duration { get { return Frames[Frames.Length - 1].UntilMilliseconds; } }
    private PetIdleClip(PetAnimationFrame[] frames) { Frames = frames; }
    private static readonly Lazy<PetIdleClip> wave = new Lazy<PetIdleClip>(CreateWave);
    internal static PetIdleClip Wave { get { return wave.Value; } }

    internal PetAnimationFrame Sample(long elapsed)
    {
        int index = 0;
        while (index < Frames.Length - 1 && elapsed >= Frames[index].UntilMilliseconds) index++;
        PetAnimationFrame b = Frames[index], a = Frames[Math.Max(0, index - 1)];
        double t = index == 0 ? 1 : PetPoseMotion.Smooth((double)(elapsed - a.UntilMilliseconds) /
            (b.UntilMilliseconds - a.UntilMilliseconds));
        PetPoseMotion motion = PetPoseMotion.Mix(a.Motion, b.Motion, t);
        Point headA = a.Head ?? new Point(.5, .15), headB = b.Head ?? new Point(.5, .15);
        var screen = new Rect(Mix(a.Screen.X, b.Screen.X, t), Mix(a.Screen.Y, b.Screen.Y, t),
            Mix(a.Screen.Width, b.Screen.Width, t), Mix(a.Screen.Height, b.Screen.Height, t));
        return new PetAnimationFrame { Image = b.Image, PreviousImage = a.Image, Blend = t,
            ImageScreen = b.Screen, PreviousScreen = a.Screen,
            Screen = motion.Map(screen), Head = motion.Map(new Point(Mix(headA.X, headB.X, t), Mix(headA.Y, headB.Y, t))),
            Motion = motion, Caption = elapsed >= 320 && elapsed < Duration - 300 ? b.Caption ?? a.Caption : null,
            Anger = elapsed >= 320 && elapsed < Duration - 300 && (a.Anger || b.Anger) };
    }
    private static double Mix(double a, double b, double t) { return PetPoseMotion.Lerp(a, b, t); }
    private static PetAnimationFrame Rest(PetAppearance rest, int time)
    { return new PetAnimationFrame { Image = rest.Image, Screen = rest.Screen, Head = rest.Head, UntilMilliseconds = time }; }
    private static PetAnimationFrame Pose(string resource, Rect screen, int time, PetPoseMotion motion, string caption, bool anger)
    {
        return new PetAnimationFrame { Image = AppResources.Image(resource), Screen = screen, Head = new Point(.5, .15),
            UntilMilliseconds = time, Motion = motion, Caption = caption, Anger = anger };
    }
    private static Rect Screen(double x, double y, double width, double height)
    { return new Rect(x / 1024, y / 1536, width / 1024, height / 1536); }

    private static PetIdleClip CreateWave()
    {
        var rest = PetAppearance.Find("portrait-original");
        Rect screen = Screen(382, 450, 259, 81);
        string image = "PortraitWaveHD.png";
        return new PetIdleClip(new[] {
            Rest(rest, 60), Pose(image, screen, 180, new PetPoseMotion(), null, false),
            Pose(image, screen, 550, new PetPoseMotion { Wave = 11, Hair = -3, Y = -3 }, null, false),
            Pose(image, screen, 850, new PetPoseMotion { Wave = -10, Hair = 4, Y = -1 }, null, false),
            Pose(image, screen, 1150, new PetPoseMotion { Wave = 11, Hair = -4, Y = -3 }, null, false),
            Pose(image, screen, 1450, new PetPoseMotion { Wave = -10, Hair = 4, Y = -1 }, null, false),
            Pose(image, screen, 1760, new PetPoseMotion { Wave = 7, Hair = -3 }, null, false),
            Pose(image, screen, 2040, new PetPoseMotion(), null, false), Rest(rest, 2160), Rest(rest, 2400) });
    }
    internal static PetIdleClip CreateAngryStomp()
    {
        var rest = PetAppearance.Find("portrait-angry");
        string image = rest.ResourceName;
        return new PetIdleClip(new[] {
            Rest(rest, 60), Pose(image, rest.Screen, 270, new PetPoseMotion { Y = 10, Hair = -2 }, null, true),
            Pose(image, rest.Screen, 470, new PetPoseMotion { Y = -5, Foot = 80, X = 5, Hair = -5 }, null, true),
            Pose(image, rest.Screen, 610, new PetPoseMotion { Y = 13, Hair = 5 }, null, true),
            Pose(image, rest.Screen, 810, new PetPoseMotion { Y = -3, Hair = -3 }, null, true),
            Pose(image, rest.Screen, 1040, new PetPoseMotion { Y = 8 }, null, true),
            Pose(image, rest.Screen, 1250, new PetPoseMotion { Y = -5, Foot = 85, X = 5, Hair = -5 }, null, true),
            Pose(image, rest.Screen, 1390, new PetPoseMotion { Y = 14, Hair = 6 }, null, true),
            Pose(image, rest.Screen, 1600, new PetPoseMotion { Y = -3, Hair = -4 }, null, true),
            Pose(image, rest.Screen, 1870, new PetPoseMotion { Y = 2, Hair = 2 }, null, true),
            Pose(image, rest.Screen, 2260, new PetPoseMotion(), null, true), Rest(rest, 2580) });
    }
    internal static PetIdleClip CreateAngryPoint()
    {
        var rest = PetAppearance.Find("portrait-angry");
        string image = "AngryPointHD.png", caption = "你怎么还在摸鱼？";
        Rect screen = Screen(389, 466, 247, 77);
        return new PetIdleClip(new[] {
            Rest(rest, 60), Pose(image, screen, 180, new PetPoseMotion(), caption, false),
            Pose(image, screen, 600, new PetPoseMotion { X = -4, Y = 5, Emphasis = 12, Hair = 3 }, caption, false),
            Pose(image, screen, 980, new PetPoseMotion { X = -2, Y = 2, Emphasis = 3 }, caption, false),
            Pose(image, screen, 1380, new PetPoseMotion { X = -4, Y = 5, Emphasis = 12, Hair = -2 }, caption, false),
            Pose(image, screen, 1900, new PetPoseMotion { X = -2, Y = 2, Emphasis = 3, Hair = 2 }, caption, false),
            Pose(image, screen, 2520, new PetPoseMotion { X = -3, Y = 4, Emphasis = 8, Hair = -2 }, caption, false),
            Pose(image, screen, 3200, new PetPoseMotion(), caption, false), Rest(rest, 3320), Rest(rest, 3810) });
    }
    internal static PetIdleClip CreateAngryEncourage()
    {
        var rest = PetAppearance.Find("portrait-angry");
        string image = "AngryEncourageHD.png", caption = "快点打起精神啊！";
        Rect screen = Screen(382, 544, 257, 77);
        return new PetIdleClip(new[] {
            Rest(rest, 60), Pose(image, screen, 180, new PetPoseMotion(), caption, false),
            Pose(image, screen, 650, new PetPoseMotion { Y = 12, Emphasis = 16, Hair = 4 }, caption, false),
            Pose(image, screen, 1050, new PetPoseMotion { Y = -4, Emphasis = 2, Hair = -3 }, caption, false),
            Pose(image, screen, 1500, new PetPoseMotion { Y = 12, Emphasis = 16, Hair = 4 }, caption, false),
            Pose(image, screen, 1950, new PetPoseMotion { Y = -3, Emphasis = 2, Hair = -3 }, caption, false),
            Pose(image, screen, 2500, new PetPoseMotion { Y = 6, Emphasis = 8, Hair = 2 }, caption, false),
            Pose(image, screen, 3200, new PetPoseMotion(), caption, false), Rest(rest, 3320), Rest(rest, 3870) });
    }
}
