using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal sealed class PetAnimationFrame
{
    internal BitmapSource Image;
    internal Rect Screen;
    internal int UntilMilliseconds;
}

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
        // The generated sheet has three square cells; trim their unused side padding.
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
}

// One timer sleeps between actions and wakes only at frame boundaries while playing.
// Elapsed time prevents a suspended computer from replaying stale queued frames.
internal sealed class PetIdleAnimator : IDisposable
{
    private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
    private readonly Stopwatch clock = new Stopwatch();
    private readonly Random random = new Random();
    private readonly Func<bool> canPlay;
    private readonly Func<PetIdleClip> selectClip;
    private readonly Action<PetAnimationFrame> show;
    private readonly Action restore;
    private PetIdleClip clip;
    private int frameIndex;
    private bool enabled, disposed;
    internal bool IsPlaying { get; private set; }
    internal bool Enabled
    {
        get { return enabled; }
        set { enabled = value; Cancel(); }
    }

    internal PetIdleAnimator(Func<bool> canPlay, Func<PetIdleClip> selectClip, Action<PetAnimationFrame> show, Action restore)
    {
        this.canPlay = canPlay; this.selectClip = selectClip;
        this.show = show; this.restore = restore;
        timer.Tick += Tick;
    }

    internal bool PlayNow(PetIdleClip requestedClip = null)
    {
        if (disposed || IsPlaying || !canPlay()) return false;
        clip = requestedClip ?? selectClip();
        if (clip == null) return false;
        timer.Stop();
        IsPlaying = true;
        frameIndex = 0;
        clock.Restart();
        show(clip.Frames[0]);
        timer.Interval = TimeSpan.FromMilliseconds(clip.Frames[0].UntilMilliseconds);
        timer.Start();
        return true;
    }

    internal void Cancel()
    {
        timer.Stop();
        clock.Reset();
        if (IsPlaying) { IsPlaying = false; restore(); }
        clip = null;
        Schedule();
    }

    private void Schedule()
    {
        if (disposed || !enabled) return;
        timer.Interval = TimeSpan.FromSeconds(random.Next(60, 151));
        timer.Start();
    }

    private void Tick(object sender, EventArgs args)
    {
        if (!IsPlaying)
        {
            timer.Stop();
            if (!PlayNow()) Schedule();
            return;
        }
        long elapsed = clock.ElapsedMilliseconds;
        if (!canPlay() || elapsed >= clip.Duration) { Cancel(); return; }
        int next = 0;
        while (elapsed >= clip.Frames[next].UntilMilliseconds) next++;
        if (next != frameIndex) { frameIndex = next; show(clip.Frames[next]); }
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, clip.Frames[next].UntilMilliseconds - elapsed));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Cancel();
        timer.Tick -= Tick;
    }
}
