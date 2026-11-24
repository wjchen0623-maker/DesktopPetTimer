using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class SmoothAnimationCheck
{
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
    [STAThread] static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try {
            if (args.Length > 0 && args[0] == "--preview")
            {
                var pet = new PetWindow(Path.Combine(output, "smooth-preferences.txt")); pet.Title = "动画画质验收";
                pet.Show(); Call(pet, "SetAppearance", PetAppearance.Find("portrait-angry"));
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(4300) };
                timer.Tick += delegate { ((PetIdleAnimator)Get(pet, "idleAnimator")).PlayNow(PetAppearance.Find("portrait-angry").IdleActions[1].Clip); };
                timer.Start(); pet.Closed += delegate { timer.Stop(); app.Shutdown(); }; app.Run(); return 0;
            }
            Run(); app.Shutdown(); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(); return 1; }
    }
    static void Run()
    {
        string prefs = Path.Combine(output, "smooth-preferences.txt");
        File.WriteAllLines(prefs, new[] { "True", "False", "portrait-angry", "0", "120", "False", "0", "False" });
        var pet = new PetWindow(prefs); pet.Show(); Pump(80);
        var animator = (PetIdleAnimator)Get(pet, "idleAnimator");
        var sprite = (Image)Get(pet, "sprite");
        foreach (var appearance in new[] { PetAppearance.All[0], PetAppearance.Find("portrait-angry") })
        {
            Call(pet, "SetAppearance", appearance);
            foreach (var action in appearance.IdleActions)
            {
                PetIdleClip clip = action.Clip;
                CheckTexture(pet, sprite, clip.Frames[1]);
                Point? last = null;
                for (int t = 0; t <= clip.Duration; t += 16)
                {
                    PetAnimationFrame sample = clip.Sample(t);
                    Require(sample.Image.PixelHeight >= 1536, "HD texture throughout timeline");
                    Require(sample.Screen.Width > 0 && sample.Screen.Height > 0, "Valid timer rectangle");
                    if (last.HasValue) Require((sample.Head.Value - last.Value).Length < .02, "No discontinuous head jumps");
                    last = sample.Head;
                }
                foreach (int t in new[] { 0, 170, 480, 750, 1200, clip.Duration - 1 })
                {
                    Call(pet, "ShowIdleFrame", clip.Sample(t)); pet.UpdateLayout(); Pump(80);
                    Save(pet, action.Id + "-" + t + ".png");
                }
                Call(pet, "RestoreIdlePose");
                int frames = 0; long previous = -1, maximumGap = 0;
                PetAnimationFrame lastSample = null; var playbackClock = Stopwatch.StartNew();
                EventHandler count = delegate {
                    var sample = (PetAnimationFrame)Get(pet, "idleFrame");
                    long now = playbackClock.ElapsedMilliseconds;
                    if (sample != null && sample != lastSample) { if (previous >= 0) maximumGap = Math.Max(maximumGap, now - previous); previous = now; frames++; lastSample = sample; }
                };
                CompositionTarget.Rendering += count;
                var process = Process.GetCurrentProcess(); TimeSpan cpu = process.TotalProcessorTime;
                Require(animator.PlayNow(clip), "Play matching action"); Pump(clip.Duration + 100);
                CompositionTarget.Rendering -= count; process.Refresh();
                Console.WriteLine("{0}: {1} frames, {2:F1} fps, max gap {3} ms, CPU {4:F0} ms", action.Id,
                    frames, frames * 1000.0 / clip.Duration, maximumGap, (process.TotalProcessorTime - cpu).TotalMilliseconds);
                Require(frames >= clip.Duration / 60, "Continuous playback delivers more than 16 samples per second");
                Require(!animator.IsPlaying && sprite.Opacity == 1 && ReferenceEquals(sprite.Source, appearance.Image), "Exact static image restored");
                Require(!((PetPoseRenderer)Get(pet, "poseRenderer")).IsVisible, "Renderer stops between actions");
            }
        }
        pet.Close(); Require(Application.Current.Windows.Count == 0, "All windows released");
        Console.WriteLine("PASS HD resolution, continuous anchors, live rendering cadence, exact restoration and cleanup");
    }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static void CheckTexture(PetWindow pet, Image sprite, PetAnimationFrame key)
    {
        var sample = new PetAnimationFrame { Image = key.Image, Screen = key.Screen, Head = key.Head };
        Call(pet, "ShowIdleFrame", sample); pet.UpdateLayout(); Pump(30);
        int w = (int)sprite.Width * 2, h = (int)sprite.Height * 2;
        var actualVisual = new DrawingVisual();
        using (var context = actualVisual.RenderOpen()) context.DrawImage(sprite.Source, new Rect(0, 0, sprite.Width, sprite.Height));
        var actual = new RenderTargetBitmap(w, h, 192, 192, PixelFormats.Pbgra32); actual.Render(actualVisual);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) context.DrawImage(key.Image, new Rect(0, 0, sprite.Width, sprite.Height));
        var expected = new RenderTargetBitmap(w, h, 192, 192, PixelFormats.Pbgra32); expected.Render(visual);
        int stride = w * 4; var a = new byte[stride * h]; var b = new byte[a.Length];
        actual.CopyPixels(a, stride, 0); expected.CopyPixels(b, stride, 0);
        long error = 0, count = 0;
        for (int i = 0; i < a.Length; i += 4)
            if (b[i + 3] > 240) for (int c = 0; c < 4; c++) { error += Math.Abs(a[i + c] - b[i + c]); count++; }
        Require(count > 10000 && (double)error / count < 4, "Mesh renders the correct sharp texture, without stale images or seams: " + (double)error / count);
        Call(pet, "RestoreIdlePose");
    }
    static void Call(object target, string name, params object[] args) { target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Require(bool value, string text) { if (!value) throw new InvalidOperationException(text); }
    static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        do { var f = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(delegate { f.Continue = false; })); Dispatcher.PushFrame(f); Thread.Sleep(2); } while (clock.ElapsedMilliseconds < ms);
    }
    static void Save(Window window, string name)
    {
        var v = new DrawingVisual();
        using (var d = v.RenderOpen())
        {
            d.DrawRectangle(new SolidColorBrush(Color.FromRgb(28, 25, 35)), null, new Rect(0, 0, window.Width, window.Height));
            d.DrawRectangle(new VisualBrush(window), null, new Rect(0, 0, window.Width, window.Height));
        }
        var bmp = new RenderTargetBitmap((int)window.Width * 2, (int)window.Height * 2, 192, 192, PixelFormats.Pbgra32);
        bmp.Render(v); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bmp));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
}
