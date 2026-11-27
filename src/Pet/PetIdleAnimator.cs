using System;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;

// The timer only sleeps between actions. Rendering is subscribed while playing;
// absolute elapsed time skips missed frames instead of building a stale queue.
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
    private long lastPresentationFrame;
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
        clock.Restart();
        lastPresentationFrame = -1;
        show(clip.Sample(0));
        CompositionTarget.Rendering += Render;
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
        CompositionTarget.Rendering -= Render;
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
    }

    private void Render(object sender, EventArgs args)
    {
        if (!IsPlaying || disposed) return;
        long elapsed = clock.ElapsedMilliseconds;
        if (!canPlay() || elapsed >= clip.Duration) { Cancel(); return; }
        // Sample at most 60 times per second on the presentation timeline;
        // callback jitter does not accumulate and missed frames are never queued.
        TimeSpan presentation = ((RenderingEventArgs)args).RenderingTime;
        long presentationFrame = presentation.Ticks * 60 / TimeSpan.TicksPerSecond;
        if (presentationFrame == lastPresentationFrame) return;
        lastPresentationFrame = presentationFrame;
        show(clip.Sample(elapsed));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        StopPlayback();
        timer.Tick -= Tick;
    }
}
