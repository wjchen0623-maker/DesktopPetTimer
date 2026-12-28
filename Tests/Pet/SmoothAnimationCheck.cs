using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        foreach (var appearance in new[] { PetAppearance.All[0], PetAppearance.Find("portrait-angry"), PetAppearance.Find("archivist") })
        {
            Call(pet, "SetAppearance", appearance);
            foreach (var action in appearance.IdleActions)
            {
                PetIdleClip clip = action.Clip;
                if (clip.Sample(300).Layers != null) CheckLayers(pet, sprite, appearance, clip);
                CheckTexture(pet, sprite, clip.Frames[1]);
                CheckTransition(pet, sprite, clip, appearance);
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
                Require(animator.PlayNow(clip), "Play matching action"); CheckRunner.Until(() => !animator.IsPlaying, "Playback did not finish", clip.Duration + 2000);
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
    static void CheckLayers(PetWindow pet, Image sprite, PetAppearance appearance, PetIdleClip clip)
    {
        Call(pet, "ShowIdleFrame", clip.Sample(0));
        var standing = Pixels(RenderCharacter(sprite));
        foreach (int time in new[] { 290, 600, 750, 930, clip.Duration - 240 })
        {
            var frame = clip.Sample(time);
            Require(frame.Screen == appearance.Screen, "The timer has a fixed grip during the action");
            Call(pet, "ShowIdleFrame", frame);
            var pixels = Pixels(RenderCharacter(sprite));
            for (int i = 0; i < 5; i++)
            {
                int x = (int)((frame.Screen.X + frame.Screen.Width * (.15 + .17 * i)) * 512);
                int y = (int)((frame.Screen.Y + frame.Screen.Height * .5) * 768);
                int p = (y * 512 + x) * 4;
                Require(pixels[p] < 50 && pixels[p+1] < 50 && pixels[p+2] < 50 && pixels[p+3] > 220,
                    "Live layered drawing keeps digits on the opaque display");
            }
            if (time == 600) Require(!pixels.SequenceEqual(standing), "The layered action changes the rendered artwork");
        }
        Call(pet, "ShowIdleFrame", clip.Sample(clip.Duration));
        Require(Pixels(RenderCharacter(sprite)).SequenceEqual(standing), "Exact standing pixels after layered action");
    }
    static void CheckTransition(PetWindow pet, Image sprite, PetIdleClip clip, PetAppearance appearance)
    {
        Call(pet, "ShowIdleFrame", clip.Sample(0));
        Require(ReferenceEquals(sprite.Source, appearance.Image), "Starts on the exact standing image");
        Call(pet, "ShowIdleFrame", clip.Sample(clip.Duration));
        Require(ReferenceEquals(sprite.Source, appearance.Image), "Reaches the exact standing image before cleanup");
        var rest = clip.Frames[0]; var action = clip.Frames[1];
        if (rest.Image == action.Image) return;
        byte[] standing = Pixels(RenderCharacter(sprite));

        var entry = clip.Sample((rest.UntilMilliseconds + action.UntilMilliseconds) / 2);
        var exitFrom = clip.Frames[clip.Frames.Length - 3];
        var exitTo = clip.Frames[clip.Frames.Length - 2];
        var exit = clip.Sample((exitFrom.UntilMilliseconds + exitTo.UntilMilliseconds) / 2);
        foreach (var frame in new[] { entry, exit })
        {
            Require(frame.Alignment != null && frame.Blend > 0 && frame.Blend < 1, "Both entry and exit align the two drawings");
            Call(pet, "ShowIdleFrame", frame);
            Require(((PetCrossFadeEffect)sprite.Effect).Amount == frame.Blend, "The renderer receives the transition weight");
            double towardAction = frame.ImageIsRest ? 1 - frame.PoseProgress : frame.PoseProgress;
            foreach (bool isRest in new[] { true, false })
            {
                var source = isRest ? rest : action;
                double weight = isRest ? towardAction : 1 - towardAction;
                Require((frame.Alignment.Map(source.Screen.TopLeft, isRest, weight) - frame.Screen.TopLeft).Length < 1e-9 &&
                    (frame.Alignment.Map(source.Screen.BottomRight, isRest, weight) - frame.Screen.BottomRight).Length < 1e-9,
                    "Both drawings map to the same timer rectangle");
                Require((frame.Alignment.Map(source.Head.Value, isRest, weight) - frame.Head.Value).Length < 1e-9,
                    "Both drawings map to the same face anchor");
                var foot = new Point(.4, .99);
                Require((frame.Alignment.Map(foot, isRest, weight) - foot).Length < 1e-9, "The morph keeps the floor contact stable");
            }
        }
        Call(pet, "ShowIdleFrame", clip.Sample(clip.Duration));
        Require(standing.SequenceEqual(Pixels(RenderCharacter(sprite))), "Standing pixels match after the shader transition");
    }
    static BitmapSource RenderCharacter(Image sprite)
    {
        var visual = new Image { Source = sprite.Source, Effect = sprite.Effect, Stretch = Stretch.Fill };
        visual.Measure(new Size(512, 768)); visual.Arrange(new Rect(0, 0, 512, 768)); visual.UpdateLayout();
        var bitmap = new RenderTargetBitmap(512, 768, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        return bitmap;
    }
    static byte[] Pixels(BitmapSource image)
    {
        int stride = image.PixelWidth * 4;
        var pixels = new byte[stride * image.PixelHeight]; image.CopyPixels(pixels, stride, 0);
        return pixels;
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
