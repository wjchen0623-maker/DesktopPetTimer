using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class PetDisplayCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    [StructLayout(LayoutKind.Sequential)] struct Position { public IntPtr Window, After; public int X, Y, Width, Height; public uint Flags; }
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int length);

    // Focusing the first numeric input can insert Windows' invisible IME helper.
    // This changes the preceding handle without moving, hiding or covering the pet.
    static bool IsHiddenIme(Position position)
    {
        if ((position.Flags & 3) != 3 || IsWindowVisible(position.After)) return false;
        var name = new System.Text.StringBuilder(32);
        return GetClassName(position.After, name, name.Capacity) > 0 && name.ToString() == "IME";
    }

    static string stage;
    static int hides, shows, reorders;
    static IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (stage == null) return IntPtr.Zero;
        if (msg == 0x18) { if (wp == IntPtr.Zero) hides++; else shows++; }
        // Observe completed changes, after the production hook has rejected a
        // redundant owner reorder. Pending WINDOWPOSCHANGING messages are mutable.
        if (msg == 0x47)
        {
            Position p = (Position)Marshal.PtrToStructure(lp, typeof(Position));
            if ((p.Flags & 0x80) != 0) hides++;
            if ((p.Flags & 0x40) != 0) shows++;
            if ((p.Flags & 4) == 0 && !IsHiddenIme(p)) reorders++;
        }
        return IntPtr.Zero;
    }
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Run();
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            Run();
            app.Shutdown(); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static void Run()
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "display-prefs.txt");
        File.WriteAllLines(path, new[] { "True", "False", "portrait-original", "0", "100", "False", "0", "False" });
        var pet = new PetWindow(path); pet.Show(); Pump(150);
        var handle = new WindowInteropHelper(pet).Handle;
        var source = HwndSource.FromHwnd(handle); source.AddHook(Hook);
        var sprite = (Image)Get(pet, "sprite");
        var pipeline = sprite.Effect;
        byte[] standing = RenderCharacter(sprite);
        int observedFrames = 0;
        EventHandler observe = delegate
        {
            if (stage == null) return;
            Require(IsWindowVisible(handle) && !IsIconic(handle) && sprite.Source != null && sprite.Opacity == 1,
                "Character stays visible during " + stage);
            observedFrames++;
        };
        CompositionTarget.Rendering += observe;
        foreach (bool top in new[] { true, false })
        {
            Call(pet, "SetLayer", top); Pump(50);
            for (int i = 0; i < 3; i++)
            {
                Begin("open " + top); Call(pet, "OpenSettings"); Pump(90); End();
                var dialog = (TimerDialog)Get(pet, "settingsDialog");
                ((TextBox)Get(dialog, "hours")).Text = "3";
                Begin((i == 2 ? "stop " : "start/restart ") + top);
                Find(dialog).OfType<Button>().Single(b => (b.Content as string) == (i == 2 ? "停止计时" : Get(pet, "deadline") == null ? "开始计时" : "重新开始"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(100); End();
                Require(IsWindowVisible(handle) && !IsIconic(handle) && sprite.Opacity == 1, "Visible after start");
                Require(ReferenceEquals(pipeline, sprite.Effect) && standing.SequenceEqual(RenderCharacter(sprite)),
                    "Starting/stopping a timer does not alter the character's rendered pixels or pipeline");
            }
            Call(pet, "OpenSettings"); Pump(50);
            Begin("dismiss " + top); ((Window)Get(pet, "settingsDialog")).Close(); Pump(70); End();
        }
        CompositionTarget.Rendering -= observe;
        Require(observedFrames > 0, "Observed actual WPF rendering during window operations");
        Console.WriteLine("PASS timer open/start/restart/stop/dismiss at both layers: no native hide/show/reorder or pixel change");

        // Identical poses must remain identical through every blend fraction.
        // The old two-opacity composition fell to 75% coverage at the midpoint.
        BitmapSource original = PetAppearance.All[0].Image;
        BitmapSource copy = original.Clone(); copy.Freeze();
        var testFrame = new PetAnimationFrame { Image = original, PreviousImage = copy, Screen = PetAppearance.All[0].Screen };
        byte[] reference = null;
        for (int i = 0; i <= 8; i++)
        {
            testFrame.Blend = i / 8.0;
            Call(pet, "ShowIdleFrame", testFrame); pet.UpdateLayout();
            byte[] pixels = RenderCharacter(sprite);
            if (reference == null) reference = pixels;
            long error = 0; int count = 0;
            for (int p = 0; p < pixels.Length; p += 4)
            {
                if (reference[p + 3] < 245) continue;
                Require(pixels[p + 3] >= reference[p + 3] - 2, "Crossfade must not fade the opaque body");
                for (int c = 0; c < 3; c++) { error += Math.Abs(pixels[p + c] - reference[p + c]); count++; }
            }
            Require(count > 1000 && (double)error / count < 3, "Crossfade preserves body brightness");
        }
        var clip = PetIdleClip.Wave;
        double minimum = 255, maximum = 0;
        foreach (int ms in new[] { 0, 60, 90, 120, 150, 180 })
        {
            Call(pet, "ShowIdleFrame", clip.Sample(ms)); pet.UpdateLayout();
            double alpha = LowerBodyAlpha(RenderCharacter(sprite));
            minimum = Math.Min(minimum, alpha); maximum = Math.Max(maximum, alpha);
            Require(alpha > 210 && ReferenceEquals(sprite.Effect, pipeline), "Actual wave does not flash or replace the effect pipeline");
        }
        Call(pet, "RestoreIdlePose");
        Require(standing.SequenceEqual(RenderCharacter(sprite)), "Returning from animation restores the exact standing pixels");
        Call(pet, "PreviewEffect"); Pump(50);
        Require(((Image)Get(pet, "glowSprite")).IsVisible && standing.SequenceEqual(RenderCharacter(sprite)) &&
            ReferenceEquals(sprite.Effect, pipeline), "Reminder glows on a separate layer without changing character brightness");
        Call(pet, "StopAlert");
        Require(!((Image)Get(pet, "glowSprite")).IsVisible && standing.SequenceEqual(RenderCharacter(sprite)), "Acknowledgement leaves the character intact");
        Console.WriteLine("PASS alpha/brightness continuity, fixed pipeline and separate glow ({0}, wave alpha {1:F1}-{2:F1})",
            RenderOptions.ProcessRenderMode, minimum, maximum);
        source.RemoveHook(Hook); pet.Close();
    }
    static byte[] RenderCharacter(Image sprite)
    {
        var visual = new Image { Source = sprite.Source, Effect = sprite.Effect, Width = 256, Height = 384, Stretch = Stretch.Fill };
        visual.Measure(new Size(256, 384)); visual.Arrange(new Rect(0, 0, 256, 384)); visual.UpdateLayout();
        var bitmap = new RenderTargetBitmap(256, 384, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        var pixels = new byte[256 * 384 * 4]; bitmap.CopyPixels(pixels, 256 * 4, 0);
        return pixels;
    }
    static double LowerBodyAlpha(byte[] pixels)
    {
        long sum = 0; int count = 0;
        for (int y = 240; y < 360; y++) for (int x = 90; x < 110; x++) { sum += pixels[(y * 256 + x) * 4 + 3]; count++; }
        return (double)sum / count;
    }
    static void Begin(string name) { stage = name; hides = shows = reorders = 0; }
    static void End()
    {
        Require(hides == 0 && shows == 0 && reorders == 0, stage + " changed native presentation: hide=" + hides + " show=" + shows + " reorder=" + reorders);
        stage = null;
    }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static void Call(object target, string name, params object[] args)
    { target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static IEnumerable<DependencyObject> Find(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var nested in Find(child)) yield return nested; }
    }
    static void Require(bool value, string text) { if (!value) throw new InvalidOperationException(text); }
    static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        do { var f = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { f.Continue = false; }));
            Dispatcher.PushFrame(f); Thread.Sleep(2); } while (clock.ElapsedMilliseconds < ms);
    }
}
