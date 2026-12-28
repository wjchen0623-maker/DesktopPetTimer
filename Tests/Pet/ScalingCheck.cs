using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class ScalingCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static string output = AppDomain.CurrentDomain.BaseDirectory;

    [STAThread]
    static int Main()
    {
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string preferences = Path.Combine(output, "scaling-preferences.txt");
            File.WriteAllLines(preferences, new[] { "False", "False", "portrait-original", "0" });
            var pet = new PetWindow(preferences);
            Require((int)Get(pet, "scalePercent") == 100, "Legacy preferences must default to 100%");
            pet.Show();
            Pump(40);
            Rect work = SystemParameters.WorkArea;
            pet.Left = work.Left + work.Width / 2 - pet.Width / 2;
            pet.Top = work.Bottom - pet.Height - 30;
            double center = pet.Left + pet.Width / 2;
            double bottom = pet.Top + pet.Height;
            Call(pet, "StartCountdown", TimeSpan.FromMinutes(5));
            object deadline = Get(pet, "deadline");
            CheckAlignedStanding(pet);
            foreach (PetAppearance appearance in PetAppearance.All)
            {
                Call(pet, "SetAppearance", appearance);
                for (int percent = 20; percent <= 240; percent += 10)
                {
                    Call(pet, "SetScalePercent", percent);
                    Pump(15);
                    double factor = percent / 100.0;
                    Near(pet.ActualWidth, 300 * factor, "Window width");
                    Near(pet.ActualHeight, 440 * factor, "Window height");
                    Near(pet.Left, Math.Max(work.Left, Math.Min(center - pet.Width / 2, work.Right - pet.Width)), "Horizontal anchor or work area edge");
                    Near(pet.Top, Math.Max(work.Top, bottom - pet.Height), "Feet anchor or work area edge");
                    var sprite = (Image)Get(pet, "sprite");
                    var screen = (Grid)Get(pet, "screen");
                    var transform = sprite.TransformToAncestor(pet);
                    Rect bounds = transform.TransformBounds(new Rect(0, 0, sprite.ActualWidth, sprite.ActualHeight));
                    Near(bounds.Width, sprite.ActualWidth * factor, "Sprite width");
                    Near(bounds.Height, sprite.ActualHeight * factor, "Sprite height");
                    Rect display = screen.TransformToAncestor(pet).TransformBounds(new Rect(0, 0, screen.ActualWidth, screen.ActualHeight));
                    Near(display.Width, screen.ActualWidth * factor, "Timer width");
                    Require(pet.InputHitTest(transform.Transform(new Point(sprite.ActualWidth / 2, sprite.ActualHeight / 2))) == sprite,
                        "Scaled character must remain clickable and draggable");
                    Require(deadline.Equals(Get(pet, "deadline")), "Scaling must preserve active deadline");
                }
            }
            Console.WriteLine("PASS all {0} appearances at all 23 sizes: uniform artwork/timer scaling, hit testing, anchors and active countdown", PetAppearance.All.Length);

            Call(pet, "SetScalePercent", 100);
            Call(pet, "OpenAppearance");
            var dialog = (AppearanceDialog)Get(pet, "appearanceDialog");
            Pump(30);
            Slider slider = Find<Slider>(dialog);
            Require(slider != null && slider.IsSnapToTickEnabled && slider.TickFrequency == 10, "Snapping slider");
            Track track = (Track)slider.Template.FindName("PART_Track", slider);
            slider.Value = 20;
            Pump(15);
            double stepDistance = (track.ActualWidth - track.Thumb.ActualWidth) * slider.TickFrequency / (slider.Maximum - slider.Minimum);
            Require(stepDistance > 0, "Slider layout");
            for (int percent = 30; percent <= 240; percent += 10)
            {
                track.Thumb.RaiseEvent(new DragDeltaEventArgs(stepDistance, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                Pump(15);
                Near(slider.Value, percent, "Thumb drag snap");
                Require((int)Get(pet, "scalePercent") == percent, "Live slider callback");
            }
            for (int percent = 230; percent >= 20; percent -= 10)
            {
                track.Thumb.RaiseEvent(new DragDeltaEventArgs(-stepDistance, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                Pump(15);
                Near(slider.Value, percent, "Reverse drag snap");
            }
            Slider.IncreaseSmall.Execute(null, slider);
            Near(slider.Value, 30, "Keyboard command increment");
            slider.Value = 240;
            Slider.IncreaseSmall.Execute(null, slider);
            Near(slider.Value, 240, "Upper limit");
            slider.Value = 20;
            Slider.DecreaseSmall.Execute(null, slider);
            Near(slider.Value, 20, "Lower limit");
            slider.Value = 80;
            Pump(20);
            SaveImage(dialog, "scaling-settings.png");
            dialog.Close();
            Console.WriteLine("PASS themed slider thumb drag in both directions, 10% snapping, keyboard control and 20%-240% limits");

            Call(pet, "SetAppearance", PetAppearance.All[0]);
            foreach (var effect in PetAppearance.All[0].Character.AlertEffects)
            {
                Call(pet, "SetScalePercent", 100);
                Call(pet, "SetEffect", effect);
                Call(pet, "StartCountdown", TimeSpan.Zero);
                Require(!((System.Windows.Threading.DispatcherTimer)Get(pet, "refresh")).IsEnabled,
                    "An already expired countdown must not restart the refresh timer");
                Pump(80);
                var effects = (AlertEffectsWindow)Get(pet, "effectsWindow");
                var clock = (Stopwatch)Get(effects, "clock");
                var canvas = (Canvas)Get(effects, "canvas");
                var particles = (IList)Get(effects, "particles");
                Require(particles.Count > 0, "Alert emitted particles");
                for (int percent = 20; percent <= 240; percent += 10)
                {
                    var previous = particles.Cast<object>().ToArray();
                    Call(pet, "SetScalePercent", percent);
                    Pump(20);
                    Require(ReferenceEquals(effects, Get(pet, "effectsWindow")), "Live resize must not restart effect");
                    // Particles may expire naturally while WPF renders a large frame.
                    foreach (var particle in previous)
                        if (clock.Elapsed.TotalSeconds < (double)Get(particle, "Born") + (double)Get(particle, "Lifetime"))
                            Require(particles.Contains(particle), "Live resize must retain unexpired particles");
                    double factor = percent / 100.0;
                    var scale = (ScaleTransform)canvas.RenderTransform;
                    Require(Math.Abs(scale.ScaleX - factor) < 0.000001, "Effect X scale");
                    Require(Math.Abs(scale.ScaleY - factor) < 0.000001, "Effect Y scale");
                    Near(effects.Width, Math.Min(708 * factor, work.Width), "Effect travel area width");
                    Near(effects.Height, Math.Min(848 * factor, work.Height), "Effect travel area height");
                    foreach (FrameworkElement visual in canvas.Children)
                    {
                        Matrix matrix = visual.TransformToAncestor(effects).ValueOrMatrix();
                        double length = Math.Sqrt(matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12);
                        Require(Math.Abs(length - factor) < 0.000001, "Particle visual size including rotation");
                        Require(Canvas.GetLeft(visual) >= 0 && Canvas.GetTop(visual) >= 0, "Particle canvas bounds");
                    }
                    if (effect.motion == "cards" && (percent == 20 || percent == 100 || percent == 240))
                        SaveComposite(pet, effects, "scaling-" + percent + "-cards.png");
                }
                Require(clock.IsRunning, "Effect clock survives resize");
                Call(pet, "StopAlert");
                Require((bool)Get(effects, "stopped"), "Effect cleanup");
            }
            Console.WriteLine("PASS all particle effects at all 23 sizes: scaled particles/travel area and continuous live animation");

            Call(pet, "SetScalePercent", 20);
            pet.Left = work.Right - pet.Width;
            pet.Top = work.Bottom - pet.Height;
            Call(pet, "SetScalePercent", 240);
            Pump(20);
            Require(pet.Left >= work.Left && pet.Top >= work.Top && pet.Left + Math.Min(work.Width, pet.Width) <= work.Right + 1 && pet.Top + Math.Min(work.Height, pet.Height) <= work.Bottom + 1,
                "Enlarging at screen edge must remain on screen");
            Call(pet, "SetScalePercent", 20);
            Call(pet, "SetEffect", PetAppearance.All[0].Character.AlertEffects[0]);
            Call(pet, "SetLayer", false);
            Call(pet, "StartCountdown", TimeSpan.FromSeconds(2));
            CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000);
            Require((bool)Get(pet, "alerting") && pet.Topmost, "Small pet timer must alert above applications");
            Call(pet, "SetScalePercent", 240);
            Require((bool)Get(pet, "alerting") && pet.Topmost, "Resizing during alert must preserve alert");
            Call(pet, "StopAlert");
            Require(!pet.Topmost, "Acknowledgement restores bottom layer");
            pet.Close();
            var restored = new PetWindow(preferences);
            Require((int)Get(restored, "scalePercent") == 240 && restored.Width == 720 && restored.Height == 1056,
                "Size must persist and be applied before startup");
            restored.Close();
            foreach (string bad in new[] { "nonsense", "999", "-5", "55" })
            {
                File.WriteAllLines(preferences, new[] { "False", "False", "portrait-original", "0", bad });
                var loaded = new PetWindow(preferences);
                int expected = bad == "nonsense" ? 100 : bad == "999" ? 240 : bad == "-5" ? 20 : 60;
                Require((int)Get(loaded, "scalePercent") == expected, "Stored scale normalization");
                loaded.Close();
            }
            Console.WriteLine("PASS monitor edge clamp, 2-second timer at 20%, glow alert resize, persistence and legacy/invalid preferences");
            app.Shutdown();
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    static void CheckAlignedStanding(PetWindow pet)
    {
        var sprite = (Image)Get(pet, "sprite");
        var spark = PetAppearance.Find("portrait-original");
        Call(pet, "SetAppearance", spark);
        pet.UpdateLayout();
        var transform = sprite.TransformToAncestor(pet);
        double crown = transform.Transform(new Point(0, 9d / 1536 * sprite.ActualHeight)).Y;
        double sole = transform.Transform(new Point(0, 1528d / 1536 * sprite.ActualHeight)).Y;
        Near(sole - crown, 1519d / 1536 * 420, "Sparxie keeps its original visible height");

        var sparkle = PetAppearance.Find("sparkle-standing-timer");
        Call(pet, "SetAppearance", sparkle);
        pet.UpdateLayout();
        transform = sprite.TransformToAncestor(pet);
        Near(transform.Transform(new Point(0, 77d / 1536 * sprite.ActualHeight)).Y, crown, "Aligned hair crowns");
        Near(transform.Transform(new Point(0, 1513d / 1536 * sprite.ActualHeight)).Y, sole, "Aligned soles");
        double maskTop = transform.Transform(new Point(0, 21d / 1536 * sprite.ActualHeight)).Y;
        Require(maskTop > 0 && maskTop < crown, "The fox mask above the hair stays inside the window");
        Console.WriteLine("PASS default Sparkle and Sparxie have aligned crowns and soles, with the fox mask inside the live window");
    }

    static object Get(object instance, string field) { return instance.GetType().GetField(field, Flags).GetValue(instance); }
    static void Call(object instance, string method, params object[] args) { instance.GetType().GetMethod(method, Flags).Invoke(instance, args); }
    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    static void Near(double value, double expected, string label) { Require(Math.Abs(value - expected) < 1.1, label + ": " + value + " != " + expected); }
    static T Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T) return (T)root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        { var found = Find<T>(VisualTreeHelper.GetChild(root, i)); if (found != null) return found; }
        return null;
    }
    static void Pump(int ms)
    {
        var time = Stopwatch.StartNew();
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        } while (time.ElapsedMilliseconds < ms);
    }
    static RenderTargetBitmap Render(Window window)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2), (int)Math.Ceiling(window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window);
        return bitmap;
    }
    static void SaveImage(Window window, string name) { Save(Render(window), name); }
    static void SaveComposite(Window pet, Window effects, string name)
    {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(28, 25, 35)), null, new Rect(0, 0, effects.Width, effects.Height));
            drawing.DrawImage(Render(pet), new Rect(pet.Left - effects.Left, pet.Top - effects.Top, pet.Width, pet.Height));
            drawing.DrawImage(Render(effects), new Rect(0, 0, effects.Width, effects.Height));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(effects.Width * 2), (int)Math.Ceiling(effects.Height * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        Save(bitmap, name);
    }
    static void Save(BitmapSource bitmap, string name)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
    static Matrix ValueOrMatrix(this GeneralTransform transform)
    {
        Point origin = transform.Transform(new Point());
        Point x = transform.Transform(new Point(1, 0));
        Point y = transform.Transform(new Point(0, 1));
        return new Matrix(x.X - origin.X, x.Y - origin.Y, y.X - origin.X, y.Y - origin.Y, origin.X, origin.Y);
    }
}
