using System;
using System.Diagnostics;
using System.Windows.Threading;

// One timer sleeps between actions and wakes only at frame boundaries while playing.
// Elapsed time prevents a suspended computer from replaying stale queued frames.
internal sealed class PetIdleAnimator : IDisposable
{
    internal const int DefaultMinimumMinutes = 10, DefaultMaximumMinutes = 60, MaximumMinutes = 1440;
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
    private int minimumMinutes = DefaultMinimumMinutes, maximumMinutes = DefaultMaximumMinutes;
    internal bool IsPlaying { get; private set; }
    internal bool Enabled
    {
        get { return enabled; }
        set { Configure(value, minimumMinutes, maximumMinutes); }
    }

    internal static bool IsValidInterval(int minimum, int maximum)
    {
        return minimum >= 1 && minimum <= maximum && maximum <= MaximumMinutes;
    }

    internal void Configure(bool enabled, int minimum, int maximum)
    {
        if (!IsValidInterval(minimum, maximum)) throw new ArgumentOutOfRangeException("minimum");
        if (disposed || (this.enabled == enabled && minimumMinutes == minimum && maximumMinutes == maximum)) return;
        this.enabled = enabled;
        minimumMinutes = minimum; maximumMinutes = maximum;
        StopPlayback();
        Schedule();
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
        // Routine interaction must not repeatedly redraw an already pending idle delay.
        if (!IsPlaying) return;
        StopPlayback();
        Schedule();
    }

    private void StopPlayback()
    {
        timer.Stop();
        clock.Reset();
        if (IsPlaying) { IsPlaying = false; restore(); }
        clip = null;
    }

    private void Schedule()
    {
        if (disposed || !enabled) return;
        timer.Interval = TimeSpan.FromSeconds(random.Next(minimumMinutes * 60, maximumMinutes * 60 + 1));
        timer.Start();
    }

    private void Tick(object sender, EventArgs args)
    {
        if (!IsPlaying)
        {
            timer.Stop();
            if (disposed || !enabled) return;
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
        StopPlayback();
        timer.Tick -= Tick;
    }
}
