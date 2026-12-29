using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class AngryAnimationCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { Run(); app.Shutdown(); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(); return 1; }
    }

    static void Run()
    {
        var pose = PetAppearance.Find("portrait-angry");
        Require(pose.IdleActions.Count == 3, "Three angry actions registered");
        foreach (var action in pose.IdleActions) CheckClip(action, pose);
        string folder = Path.Combine(output, "angry-check"); Directory.CreateDirectory(folder);
        string prefs = Path.Combine(folder, "preferences.txt");
        File.WriteAllLines(prefs, new[] { "False", "False", pose.Id, "1", "100", "False", "0", "False" });
        var pet = new PetWindow(prefs); pet.Show(); Pump(50);
        Rect work = SystemParameters.WorkArea;
        pet.Left = work.Left + work.Width * .55; pet.Top = work.Top + 100;
        var animator = (PetIdleAnimator)Get(pet, "idleAnimator");
        var sprite = (Image)Get(pet, "sprite");
        Call(pet, "StartCountdown", TimeSpan.FromHours(3));
        object deadline = Get(pet, "deadline");
        var cover = new Window { Width = 220, Height = 90, Left = work.Left + 20, Top = work.Top + 20,
            Title = "Action focus check", ShowInTaskbar = false };
        cover.Show(); cover.Activate(); Pump(30);
        IntPtr foreground = GetForegroundWindow();
        foreach (var action in pose.IdleActions)
        {
            Call(pet, "PreviewIdleAction", action); CheckRunner.Until(() => Get(pet, "actionCue") != null, "Missing preview cue");
            var cue = (PetActionCueWindow)Get(pet, "actionCue");
            Require(animator.IsPlaying && cue != null && cue.IsVisible, "Action cues appear during authored frame: " + action.Id);
            Require(!cue.ShowInTaskbar && !cue.ShowActivated && !cue.IsHitTestVisible, "Decorations are noninteractive and absent from taskbar");
            Require(GetForegroundWindow() == foreground && !cue.Topmost && !pet.Topmost, "Idle cues preserve focus and bottom-layer preference");
            Require(IsAbove(cover, pet) && IsAbove(cover, cue), "Bottom pet and cues remain behind another application");
            int styles = GetWindowLong(new WindowInteropHelper(cue).Handle, -20);
            Require((styles & 0x08000020) == 0x08000020, "Native click-through and no-activate decoration");
            if (action.Id.EndsWith("stomp")) Require(cue.HasAnger && !cue.HasCaption, "Stomp shows anger mark");
            else Require(cue.HasCaption && !cue.HasAnger && ((TextBlock)Get(cue, "words")).Text ==
                (action.Id.EndsWith("point") ? "你怎么还在摸鱼？" : "快点打起精神啊！"), "Matching authored dialogue");
            SavePreview(pet, cue, action.Id + ".png");
            CheckRunner.Until(() => !animator.IsPlaying, "Action did not finish", action.Clip.Duration + 2000);
            Require(!animator.IsPlaying && Get(pet, "actionCue") == null && ReferenceEquals(sprite.Source, pose.Image),
                "Action and cue finish together and return to angry standing image");
            Require(deadline.Equals(Get(pet, "deadline")), "Idle action preserves countdown");
        }
        Console.WriteLine("PASS three authored actions, matching dialogue/anger, start-to-finish playback, timer anchors, focus and bottom-layer isolation");

        Call(pet, "PreviewIdleAction", pose.IdleActions[1]); CheckRunner.Until(() => Get(pet, "actionCue") != null, "Missing preview cue");
        var speech = (PetActionCueWindow)Get(pet, "actionCue");
        foreach (int size in new[] { 20, 60, 120, 100 })
        {
            Call(pet, "SetScalePercent", size); Pump(25);
            Require(Get(pet, "actionCue") == speech && speech.IsVisible, "Live scaling retains the current speech cue");
            Require(speech.Left >= work.Left && speech.Top >= work.Top && speech.Left + speech.Width <= work.Right + 1 &&
                speech.Top + speech.Height <= work.Bottom + 1, "Scaled dialogue remains on screen");
        }
        pet.Left = work.Left; pet.Top = work.Top; Pump(25);
        Require(speech.Left >= work.Left && speech.Top >= work.Top, "Bubble flips at left/top monitor edges");
        pet.Left = work.Right - pet.Width; pet.Top = work.Bottom - pet.Height; Pump(25);
        Require(speech.Left + speech.Width <= work.Right + 1 && speech.Top + speech.Height <= work.Bottom + 1, "Bubble clamps at right/bottom edges");
        Call(pet, "SetLayer", true); Pump(15);
        Require(speech.Topmost, "Cue follows topmost preference change");
        Call(pet, "SetLayer", false); Pump(15);
        Require(!speech.Topmost && IsAbove(cover, speech), "Cue returns to bottom layer");
        sprite.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Require(!animator.IsPlaying && !speech.IsVisible && Get(pet, "actionCue") == null, "Click/drag onset dismisses action and dialogue immediately");
        sprite.ReleaseMouseCapture();
        sprite.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.LostMouseCaptureEvent });

        Call(pet, "PreviewIdleAction", pose.IdleActions[0]); CheckRunner.Until(() => Get(pet, "actionCue") != null, "Missing preview cue");
        var anger = (PetActionCueWindow)Get(pet, "actionCue");
        foreach (int size in new[] { 20, 120, 100 })
        {
            Call(pet, "SetScalePercent", size); Pump(20);
            Require(Math.Abs(((Viewbox)Get(anger, "anger")).Width - 46 * size / 100.0) < .01, "Anger mark scales exactly with pet");
        }
        Call(pet, "SetAppearance", PetAppearance.All[0]);
        Require(!animator.IsPlaying && Get(pet, "actionCue") == null && ReferenceEquals(sprite.Source, PetAppearance.All[0].Image), "Appearance switch cancels frame and cue");
        foreach (var action in pose.IdleActions)
            Require(Get(action, "clip") == null, "Previous pose released its cached clip: " + action.Id);
        Call(pet, "SetAppearance", pose);
        Call(pet, "PreviewIdleAction", pose.IdleActions[1]); CheckRunner.Until(() => Get(pet, "actionCue") != null, "Missing preview cue");
        pet.WindowState = WindowState.Minimized; Pump(20);
        Require(!animator.IsPlaying && Get(pet, "actionCue") == null, "Minimizing cancels cues immediately");
        pet.WindowState = WindowState.Normal; Pump(20);

        Call(pet, "StartCountdown", TimeSpan.FromMinutes(1));
        Call(pet, "PreviewIdleAction", pose.IdleActions[2]); CheckRunner.Until(() => Get(pet, "actionCue") != null, "Missing preview cue");
        Require(Get(pet, "actionCue") != null, "Dialogue active before expiry");
        typeof(PetWindow).GetField("deadline", Flags).SetValue(pet, DateTimeOffset.UtcNow.AddSeconds(-1));
        CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000);
        Require((bool)Get(pet, "alerting") && pet.Topmost && !animator.IsPlaying && Get(pet, "actionCue") == null &&
            ReferenceEquals(sprite.Source, pose.Image), "Expiry interrupts dialogue and brings resting character/effect to top");
        Call(pet, "StopAlert");
        Require(Get(pet, "chat") == null && !Directory.Exists(Path.Combine(folder, "Chat")), "Authored cues neither call chat nor create chat history");
        pet.Close(); cover.Close();
        Require(Application.Current.Windows.Count == 0, "Owned cues and timers clean up on close");
        Console.WriteLine("PASS live scaling, edge placement, layer switches, click/drag, pose switch, minimize, expiry priority and cleanup without chat side effects");
    }

    static void CheckClip(PetIdleAction action, PetAppearance pose)
    {
        var clip = action.Clip;
        Require(ReferenceEquals(clip, action.Clip) && ReferenceEquals(clip.Frames[0].Image, pose.Image) &&
            ReferenceEquals(clip.Frames[clip.Frames.Length - 1].Image, pose.Image), "Cached clip starts and ends at its own standing pose");
        int until = 0;
        var images = new HashSet<BitmapSource>();
        foreach (var frame in clip.Frames)
        {
            Require(frame.UntilMilliseconds > until, "Monotonic action timeline"); until = frame.UntilMilliseconds;
            images.Add(frame.Image);
            Require(frame.Image.PixelHeight >= 1536 && frame.Image.PixelWidth >= 1024, "Motion retains static portrait resolution");
            var bitmap = new FormatConvertedBitmap(frame.Image, PixelFormats.Bgra32, null, 0);
            int stride = bitmap.PixelWidth * 4; var bytes = new byte[stride * bitmap.PixelHeight]; bitmap.CopyPixels(bytes, stride, 0);
            for (int y = 0; y < 3; y++) for (int x = 0; x < 7; x++)
            {
                int px = (int)((frame.Screen.X + frame.Screen.Width * (.1 + x * .13)) * bitmap.PixelWidth);
                int py = (int)((frame.Screen.Y + frame.Screen.Height * (.2 + y * .3)) * bitmap.PixelHeight);
                int index = py * stride + px * 4;
                Require(bytes[index] < 65 && bytes[index + 1] < 65 && bytes[index + 2] < 65 && bytes[index + 3] > 220,
                    "Timer anchor remains inside opaque black screen: " + action.Id);
            }
        }
        Require(images.Count <= 2 && clip.Frames.Length >= 9, "Continuous motion uses cached HD textures and authored targets");
    }

    static bool IsAbove(Window higher, Window lower)
    {
        IntPtr expected = new WindowInteropHelper(higher).Handle;
        for (IntPtr h = GetWindow(new WindowInteropHelper(lower).Handle, 3); h != IntPtr.Zero; h = GetWindow(h, 3))
            if (h == expected) return true;
        return false;
    }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static void Call(object target, string name, params object[] args) { target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        do { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(delegate { frame.Continue = false; })); Dispatcher.PushFrame(frame); Thread.Sleep(5); }
        while (clock.ElapsedMilliseconds < ms);
    }
    static RenderTargetBitmap Render(Window window)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2), (int)Math.Ceiling(window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window); return bitmap;
    }
    static void SavePreview(Window pet, Window cue, string name)
    {
        Rect bounds = new Rect(pet.Left, pet.Top, pet.Width, pet.Height);
        bounds.Union(new Rect(cue.Left, cue.Top, cue.Width, cue.Height)); bounds.Inflate(16, 16);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(28, 25, 35)), null, new Rect(0, 0, bounds.Width, bounds.Height));
            drawing.DrawImage(Render(pet), new Rect(pet.Left - bounds.Left, pet.Top - bounds.Top, pet.Width, pet.Height));
            drawing.DrawImage(Render(cue), new Rect(cue.Left - bounds.Left, cue.Top - bounds.Top, cue.Width, cue.Height));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * 2), (int)Math.Ceiling(bounds.Height * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(visual); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
}
