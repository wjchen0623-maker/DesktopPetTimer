using System;
using System.Diagnostics;
using System.Windows.Threading;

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
