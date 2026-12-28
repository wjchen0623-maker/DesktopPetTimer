using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class WheelCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    static string output = AppDomain.CurrentDomain.BaseDirectory;

    [STAThread]
    static int Main()
    {
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string preferences = Path.Combine(output, "wheel-preferences.txt");
            File.WriteAllLines(preferences, new[] { "True", "False", "portrait-original", "0", "100" });
            var pet = new PetWindow(preferences);
            pet.Left = SystemParameters.WorkArea.Left + 80;
            pet.Top = SystemParameters.WorkArea.Top + 80;
            pet.Show();
            Pump(80);
            Require(!(bool)Get(pet, "wheelScalingEnabled"), "Older preferences default to wheel off");
            Wheel(pet, 120);
            Size(pet, 100, "Wheel off must not resize");
            Call(pet, "SetWheelScalingEnabled", true);
            Call(pet, "SetScalePercent", 20);
            Pump(30);
            Call(pet, "StartCountdown", TimeSpan.FromMinutes(5));
            object deadline = Get(pet, "deadline");
            for (int percent = 30; percent <= 240; percent += 10)
            {
                Wheel(pet, 120);
                Size(pet, percent, "Native wheel up");
            }
            Wheel(pet, 120);
            Size(pet, 240, "Upper bound");
            for (int percent = 230; percent >= 20; percent -= 10)
            {
                Wheel(pet, -120);
                Size(pet, percent, "Native wheel down");
            }
            Wheel(pet, -120);
            Size(pet, 20, "Lower bound");
            Require(deadline.Equals(Get(pet, "deadline")), "Wheel preserves timer deadline");
            Console.WriteLine("PASS actual native window messages: off state, every 10% step in both directions, range limits and countdown preservation");

            Call(pet, "SetScalePercent", 100);
            Pump(30);
            Wheel(pet, 60);
            Size(pet, 100, "Half detent");
            Wheel(pet, 60);
            Size(pet, 110, "Two half detents");
            Wheel(pet, -30);
            Size(pet, 110, "Small reverse delta");
            Wheel(pet, -90);
            Size(pet, 100, "Accumulated negative delta");
            Wheel(pet, 240);
            Size(pet, 120, "Two detents");
            Wheel(pet, 3000);
            Wheel(pet, -120);
            Size(pet, 230, "No backlog at maximum");
            Wheel(pet, 60);
            Call(pet, "SetWheelScalingEnabled", false);
            Wheel(pet, -120);
            Size(pet, 230, "Disabled wheel passes through");
            Call(pet, "SetWheelScalingEnabled", true);
            Wheel(pet, 60);
            Size(pet, 230, "Toggle resets fractional detents");
            Wheel(pet, 60);
            Size(pet, 240, "Re-enabled wheel accumulates normally");
            Console.WriteLine("PASS high-resolution wheel fractions, rapid scrolling, direction reversal and toggle reset");

            Call(pet, "SetScalePercent", 100);
            Pump(30);
            var other = new Window { Title = "Wheel test other window", Width = 180, Height = 160,
                Left = SystemParameters.WorkArea.Right - 260, Top = SystemParameters.WorkArea.Top + 80,
                Background = Brushes.DarkSlateBlue, ShowInTaskbar = false, Topmost = true };
            other.Show();
            other.Activate();
            Pump(40);
            IntPtr foreground = GetForegroundWindow();
            Require(foreground != new WindowInteropHelper(pet).Handle, "Test pet must be unfocused");
            Wheel(pet, 120);
            Size(pet, 110, "Hovered inactive pet");
            Require(GetForegroundWindow() == foreground, "Wheel resize must not steal keyboard focus");
            Point elsewhere = other.PointToScreen(new Point(50, 50));
            WheelAt(pet, 120, elsewhere);
            Size(pet, 110, "Pointer over another window");
            Point body = BodyPoint(pet);
            Point onDesktop = pet.PointToScreen(new Point(1, 1));
            WheelAt(pet, 120, onDesktop);
            Size(pet, 110, "Transparent window margin");
            var sprite = (Image)Get(pet, "sprite");
            WheelAt(pet, 120, sprite.PointToScreen(new Point(1, 1)));
            Size(pet, 110, "Transparent image corner");
            other.Left = pet.Left;
            other.Top = pet.Top;
            other.Width = pet.Width;
            other.Height = pet.Height;
            other.Activate();
            Pump(50);
            WheelAt(pet, -120, body);
            Size(pet, 110, "Covered pet must not resize");
            other.Close();
            Pump(30);
            Console.WriteLine("PASS inactive pet without focus stealing; no resize outside figure or through another window");

            Call(pet, "OpenAppearance");
            var dialog = (AppearanceDialog)Get(pet, "appearanceDialog");
            Pump(30);
            ToggleButton toggle = FindToggle(dialog);
            Require(toggle != null && toggle.IsChecked == true, "Toggle restores preference");
            typeof(ToggleButton).GetMethod("OnClick", Flags).Invoke(toggle, null);
            Require(toggle.IsChecked == false && !(bool)Get(pet, "wheelScalingEnabled"), "Toggle button turns off");
            Require(((TextBlock)toggle.Template.FindName("State", toggle)).Text == "关", "Off label");
            var slider = (Slider)Get(dialog, "sizeSlider");
            double top = dialog.Top, left = dialog.Left;
            SliderWheel(slider, 60); Size(pet, 110, "Half detent");
            SliderWheel(slider, 60); Size(pet, 120, "Hover wheel is independent of pet wheel toggle");
            SliderWheel(slider, 240); Size(pet, 140, "Fast slider wheel");
            SliderWheel(slider, 2400); Size(pet, 240, "Slider upper bound");
            SliderWheel(slider, -3600); Size(pet, 20, "Slider lower bound");
            SliderWheel(slider, 1080); Size(pet, 110, "Return to original size");
            Require(Math.Abs(dialog.Top - top) < 2 && Math.Abs(dialog.Left - left) < 2, "Resizing keeps slider under pointer");
            typeof(ToggleButton).GetMethod("OnClick", Flags).Invoke(toggle, null);
            Require(toggle.IsChecked == true && (bool)Get(pet, "wheelScalingEnabled"), "Toggle button turns on");
            Require(((TextBlock)toggle.Template.FindName("State", toggle)).Text == "开", "On label");
            var scaleLabel = ((DockPanel)toggle.Parent).Children.OfType<TextBlock>().Single(t => t.Text.EndsWith("%"));
            Wheel(pet, -240);
            Size(pet, 90, "Wheel while settings are open");
            Require(slider.Value == 90 && scaleLabel.Text == "90%", "Open slider and percentage follow the wheel");
            slider.Value = 100; Pump(20);
            Size(pet, 100, "Slider after wheel resize");
            Wheel(pet, 120);
            Require(slider.Value == 110 && scaleLabel.Text == "110%" && deadline.Equals(Get(pet, "deadline")),
                "Wheel continues from the slider position without changing the countdown");
            Console.WriteLine("PASS open settings slider, percentage and pet stay in sync through alternating wheel and slider changes");
            Pump(20);
            SaveImage(dialog, "wheel-settings.png");
            dialog.Close();
            Call(pet, "SetEffect", PetAppearance.All[0].Character.AlertEffects[1]);
            Call(pet, "PreviewEffect");
            Pump(80);
            var effects = (AlertEffectsWindow)Get(pet, "effectsWindow");
            Wheel(pet, -120);
            Size(pet, 100, "Wheel with active visual effect");
            Require(ReferenceEquals(effects, Get(pet, "effectsWindow")), "Wheel must preserve running effect");
            var transform = (ScaleTransform)((Canvas)Get(effects, "canvas")).RenderTransform;
            Require(Math.Abs(transform.ScaleX - 1) < 0.00001, "Effect follows wheel scale");
            Call(pet, "StopAlert");
            pet.Close();
            var restored = new PetWindow(preferences);
            Require((bool)Get(restored, "wheelScalingEnabled") && (int)Get(restored, "scalePercent") == 100,
                "Wheel and size preferences survive restart");
            restored.Close();
            File.WriteAllLines(preferences, new[] { "True", "False", "portrait-original", "0", "60", "invalid" });
            restored = new PetWindow(preferences);
            Require(!(bool)Get(restored, "wheelScalingEnabled") && (int)Get(restored, "scalePercent") == 60,
                "Invalid wheel flag preserves size and defaults off");
            restored.Close();
            Console.WriteLine("PASS visible toggle states and callback, live effect scaling, saved preference and older/invalid preference compatibility");
            app.Shutdown();
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    static void SliderWheel(Slider slider, int delta)
    {
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        slider.RaiseEvent(wheel); Pump(30);
        Require(wheel.Handled, "Slider consumes wheel before the page scrolls");
    }

    static object Get(object target, string field) { return target.GetType().GetField(field, Flags).GetValue(target); }
    static void Call(object target, string method, params object[] args)
    { target.GetType().GetMethod(method, Flags, null, Array.ConvertAll(args, a => a.GetType()), null).Invoke(target, args); }
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    static void Size(PetWindow pet, int expected, string message) { Require((int)Get(pet, "scalePercent") == expected, message + ": " + Get(pet, "scalePercent") + " != " + expected); }
    static Point BodyPoint(PetWindow pet)
    {
        var sprite = (Image)Get(pet, "sprite");
        return sprite.PointToScreen(new Point(sprite.ActualWidth / 2, sprite.ActualHeight / 2));
    }
    static void Wheel(PetWindow pet, int delta) { WheelAt(pet, delta, BodyPoint(pet)); }
    static void WheelAt(PetWindow pet, int delta, Point point)
    {
        long coordinates = ((long)(ushort)(short)Math.Round(point.Y) << 16) | (ushort)(short)Math.Round(point.X);
        long wheel = (long)(ushort)(short)delta << 16;
        SendMessage(new WindowInteropHelper(pet).Handle, 0x020A, new IntPtr(wheel), new IntPtr(coordinates));
        Pump(20);
    }
    static ToggleButton FindToggle(DependencyObject root)
    {
        var toggle = root as ToggleButton;
        if (toggle != null && Equals(toggle.Content, "滚轮调节")) return toggle;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        { var found = FindToggle(VisualTreeHelper.GetChild(root, index)); if (found != null) return found; }
        return null;
    }
    static void Pump(int milliseconds)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        } while (timer.ElapsedMilliseconds < milliseconds);
    }
    static void SaveImage(Window window, string name)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2), (int)Math.Ceiling(window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
}
