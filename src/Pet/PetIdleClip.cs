using System;
using System.Windows;
using System.Windows.Media.Imaging;

internal sealed class PetAnimationFrame
{
    internal BitmapSource Image, PreviousImage;
    internal Rect Screen;
    internal int UntilMilliseconds;
    internal Point? Head;
    internal string Caption;
    internal bool Anger, IsRest, ImageIsRest;
    internal double Blend = 1, PoseProgress;
    internal PetPoseAlignment Alignment;
    internal PetLayeredMotion Layers;
    internal long LayerTime;
    internal Vector? EntryOffset;
    internal PetPoseMotion Motion = PetPoseMotion.Rest;
}

// Key times describe targets, not images to hard-cut between. Each sample derives
// its geometry and anchors from absolute elapsed time, independent of frame rate.
internal sealed class PetIdleClip
{
    internal readonly PetAnimationFrame[] Frames;
    private readonly PetPoseAlignment alignment;
    private readonly PetLayeredMotion layers;
    private readonly PetEntryMotion entry;
    private readonly PetPoseMotion[] tangents;
    internal int Duration { get { return Frames[Frames.Length - 1].UntilMilliseconds; } }
    private PetIdleClip(PetAnimationFrame[] frames, PetPoseAlignment alignment = null, PetLayeredMotion layers = null, PetEntryMotion entry = null)
    {
        Frames = frames;
        this.alignment = alignment;
        this.layers = layers;
        this.entry = entry;
        tangents = new PetPoseMotion[frames.Length];
        tangents[0] = tangents[frames.Length - 1] = PetPoseMotion.Rest;
        for (int i = 1; i < frames.Length - 1; i++)
        {
            var a = frames[i - 1]; var b = frames[i]; var c = frames[i + 1];
            tangents[i] = PetPoseMotion.Tangent(a.Motion, b.Motion, c.Motion,
                b.UntilMilliseconds - a.UntilMilliseconds, c.UntilMilliseconds - b.UntilMilliseconds);
        }
    }
    internal static PetIdleClip Wave { get { return PetAppearance.Find("portrait-original").IdleActions[0].Clip; } }

    internal PetAnimationFrame Sample(long elapsed)
    {
        if (entry != null)
        {
            var home = Frames[0];
            if (elapsed >= Duration) return home;
            return new PetAnimationFrame { Image = home.Image, Screen = home.Screen, Head = home.Head, EntryOffset = entry.At(elapsed) };
        }
        if (layers != null)
        {
            var home = Frames[0];
            if (elapsed <= 0 || elapsed >= Duration) return home;
            return new PetAnimationFrame { Image = home.Image, Screen = home.Screen,
                Head = layers.HeadAt(home.Head.Value, elapsed), Layers = layers, LayerTime = elapsed };
        }
        int index = 0;
        while (index < Frames.Length - 1 && elapsed >= Frames[index].UntilMilliseconds) index++;
        int previous = Math.Max(0, index - 1);
        PetAnimationFrame b = Frames[index], a = Frames[previous];
        int duration = b.UntilMilliseconds - a.UntilMilliseconds;
        double phase = index == 0 ? 1 : Math.Min(1, (double)(elapsed - a.UntilMilliseconds) / duration);
        double t = PetPoseMotion.Smooth(phase);
        PetPoseMotion motion = PetPoseMotion.Interpolate(a.Motion, b.Motion, tangents[previous], tangents[index], duration, phase);
        Point headA = a.Head ?? new Point(.5, .15), headB = b.Head ?? new Point(.5, .15);
        var screen = new Rect(Mix(a.Screen.X, b.Screen.X, t), Mix(a.Screen.Y, b.Screen.Y, t),
            Mix(a.Screen.Width, b.Screen.Width, t), Mix(a.Screen.Height, b.Screen.Height, t));
        bool changesImage = a.Image != b.Image;
        return new PetAnimationFrame { Image = b.Image, PreviousImage = a.Image,
            // Give the geometry a head start and limit how long both outlines are visible.
            Blend = changesImage ? PetPoseMotion.Smooth((phase - .16) / .68) : 1,
            PoseProgress = t, Alignment = changesImage ? alignment : null, ImageIsRest = b.IsRest,
            IsRest = (a.IsRest || phase == 1) && (b.IsRest || phase == 0),
            Screen = motion.Map(screen), Head = motion.Map(new Point(Mix(headA.X, headB.X, t), Mix(headA.Y, headB.Y, t))),
            Motion = motion, Caption = elapsed >= 320 && elapsed < Duration - 300 ? b.Caption ?? a.Caption : null,
            Anger = elapsed >= 320 && elapsed < Duration - 300 && (a.Anger || b.Anger) };
    }
    private static double Mix(double a, double b, double t) { return PetPoseMotion.Lerp(a, b, t); }
    private static PetAnimationFrame Rest(PetAppearance rest, int time)
    { return new PetAnimationFrame { Image = rest.Image, Screen = rest.Screen, Head = rest.Head, UntilMilliseconds = time, IsRest = true }; }
    private static PetAnimationFrame Pose(string resource, Rect screen, int time, PetPoseMotion motion, string caption, bool anger,
        double face = .15)
    {
        return new PetAnimationFrame { Image = AppResources.Image(resource), Screen = screen, Head = new Point(.5, face),
            UntilMilliseconds = time, Motion = motion, Caption = caption, Anger = anger };
    }
    private static Rect Screen(double x, double y, double width, double height)
    { return new Rect(x / 1024, y / 1536, width / 1024, height / 1536); }

    internal static PetIdleClip Entrance(PetAppearance rest)
    {
        var track = rest.Character.Entry;
        return new PetIdleClip(new[] { Rest(rest,0),Rest(rest,track.Duration) },entry:track);
    }
    internal static PetIdleClip Layered(PetAppearance rest, PetLayeredMotion rig)
    {
        return new PetIdleClip(new[] { Rest(rest, 0), Rest(rest, rig.duration) }, null, rig);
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
            Rest(rest, 1), Pose(image, screen, 175, new PetPoseMotion(), caption, false),
            Pose(image, screen, 600, new PetPoseMotion { X = -4, Y = 5, Emphasis = 12, Hair = 3 }, caption, false),
            Pose(image, screen, 980, new PetPoseMotion { X = -2, Y = 2, Emphasis = 3 }, caption, false),
            Pose(image, screen, 1380, new PetPoseMotion { X = -4, Y = 5, Emphasis = 12, Hair = -2 }, caption, false),
            Pose(image, screen, 1900, new PetPoseMotion { X = -2, Y = 2, Emphasis = 3, Hair = 2 }, caption, false),
            Pose(image, screen, 2520, new PetPoseMotion { X = -3, Y = 4, Emphasis = 8, Hair = -2 }, caption, false),
            Pose(image, screen, 3150, new PetPoseMotion(), caption, false), Rest(rest, 3350), Rest(rest, 3810) },
            new PetPoseAlignment(rest.Screen, screen, rest.Head.Y, .15, 794, 794, 990, 990));
    }
    internal static PetIdleClip CreateAngryEncourage()
    {
        var rest = PetAppearance.Find("portrait-angry");
        string image = "AngryEncourageHD.png", caption = "快点打起精神啊！";
        Rect screen = Screen(382, 544, 257, 77);
        const double face = 285 / 1536.0;
        return new PetIdleClip(new[] {
            Rest(rest, 1), Pose(image, screen, 235, new PetPoseMotion(), caption, false, face),
            Pose(image, screen, 650, new PetPoseMotion { Y = 12, Emphasis = 16, Hair = 4 }, caption, false, face),
            Pose(image, screen, 1050, new PetPoseMotion { Y = -4, Emphasis = 2, Hair = -3 }, caption, false, face),
            Pose(image, screen, 1500, new PetPoseMotion { Y = 12, Emphasis = 16, Hair = 4 }, caption, false, face),
            Pose(image, screen, 1950, new PetPoseMotion { Y = -3, Emphasis = 2, Hair = -3 }, caption, false, face),
            Pose(image, screen, 2500, new PetPoseMotion { Y = 6, Emphasis = 8, Hair = 2 }, caption, false, face),
            Pose(image, screen, 3120, new PetPoseMotion(), caption, false, face), Rest(rest, 3360), Rest(rest, 3870) },
            new PetPoseAlignment(rest.Screen, screen, rest.Head.Y, face, 794, 831, 990, 1029));
    }
}
