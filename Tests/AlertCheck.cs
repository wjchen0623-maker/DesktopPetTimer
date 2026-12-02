using System;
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
using System.Windows.Threading;

internal static class AlertCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [STAThread] static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "alert-check-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string prefs = Path.Combine(folder, "prefs.txt");
            File.WriteAllLines(prefs, new[] { "False", "False", "portrait-original", "1", "100", "False" });
            var pet = new PetWindow(prefs); pet.Show(); Pump(50);
            var cover = new Window { Title = "Alert regression cover", Width = pet.Width + 40, Height = pet.Height + 40,
                Left = pet.Left - 20, Top = pet.Top - 20, Background = Brushes.DarkSlateGray, ShowInTaskbar = false };
            cover.Show(); cover.Activate(); Pump(40);
            var sprite = (Image)Get(pet, "sprite");

            var roleEffects = PetAppearance.All[0].Character.AlertEffects;
            foreach (var effect in roleEffects)
            {
                Call(pet, "SetEffect", effect);
                Call(pet, "StartCountdown", TimeSpan.FromHours(4));
                ShowWindow(Handle(pet), 0);
                Require(pet.IsVisible && !IsWindowVisible(Handle(pet)), "Reproduce native-hidden window with stale WPF visibility");
                IntPtr foreground = GetForegroundWindow();
                Expire(pet); Console.WriteLine("Checking " + effect + " expiry"); CheckRaised(pet, cover, effect);
                Require(GetForegroundWindow() == foreground, "Alarm must not steal keyboard focus");
                // Reproduce a later window-manager reorder, after the effect window has appeared.
                SetWindowPos(Handle(pet), new IntPtr(1), 0, 0, 0, 0, 0x13); Pump(40);
                Console.WriteLine("Checking " + effect + " delayed reorder");
                CheckRaised(pet, cover, effect);
                SetWindowPos(Handle(pet), new IntPtr(1), 0, 0, 0, 0, 0x13);
                Click(sprite); Pump(250); CheckAcknowledged(pet, cover);
            }
            Console.WriteLine("PASS all role alerts restore a native-hidden character, keep character/effects above the cover, and consume acknowledgement clicks");

            foreach (string state in new[] { "minimized", "hidden", "offscreen" })
            {
                Call(pet, "StartCountdown", TimeSpan.FromHours(3));
                if (state == "minimized") ShowWindow(Handle(pet), 6);
                else if (state == "hidden") pet.Hide();
                else { pet.Left = -10000; pet.Top = -10000; }
                Pump(30); Expire(pet); CheckRaised(pet, cover, roleEffects[roleEffects.Length - 1]);
                Rect work = ((PetChatAnchor)Call(pet, "ChatAnchor")).WorkArea;
                Require(pet.Left >= work.Left && pet.Top >= work.Top && pet.Left + pet.Width <= work.Right + 1 &&
                    pet.Top + pet.Height <= work.Bottom + 1, "Expired character stays within a connected monitor: " + state);
                Click(sprite); Pump(250); CheckAcknowledged(pet, cover);
            }
            Console.WriteLine("PASS minimize/hide/offscreen recovery and three/four-hour deadline transitions");

            // An acknowledgement must not become the first click of a subsequent double click.
            Click(sprite); Pump(230);
            var settings = Get(pet, "settingsDialog") as TimerDialog;
            Require(settings != null && settings.IsVisible && Get(pet, "chat") == null, "Next deliberate click opens settings normally");
            settings.Close(); Pump(30);
            Call(pet, "PreviewEffect"); Press(sprite);
            Call(pet, "StopAlert"); Release(sprite); Pump(230);
            Require(Get(pet, "settingsDialog") == null, "Press begun during preview stays acknowledgement-only after preview expires");

            Call(pet, "StartCountdown", TimeSpan.FromHours(4));
            Click(sprite); // A pending single click must not open settings over a newly started alarm.
            Expire(pet); Pump(230);
            Require(Get(pet, "settingsDialog") == null && (bool)Get(pet, "alerting"), "Timer expiry cancels a queued settings click");
            Press(sprite); sprite.ReleaseMouseCapture();
            // Synthetic input on a noninteractive test desktop may not acquire native
            // mouse capture. Deliver the same cancellation event a real drag produces.
            sprite.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.LostMouseCaptureEvent });
            Release(sprite); Pump(230);
            Require((bool)Get(pet, "alerting") && Get(pet, "settingsDialog") == null, "Cancelled/dragged press neither acknowledges nor opens settings: alert=" + Get(pet, "alerting") + " settings=" + Get(pet, "settingsDialog"));
            Click(sprite); Pump(230); CheckAcknowledged(pet, cover);
            Console.WriteLine("PASS acknowledgement/preview expiry, queued-click and drag-cancellation boundaries");

            if (args.Length > 0)
            {
                int seconds = int.Parse(args[0]);
                Require(seconds >= 65 && seconds <= 600, "Long check duration is 65-600 seconds");
                cover.Activate(); Call(pet, "StartCountdown", TimeSpan.FromSeconds(seconds));
                ShowWindow(Handle(pet), 0);
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < seconds - 1)
                {
                    Pump(1000);
                    Require(!(bool)Get(pet, "alerting"), "Long timer must not finish early");
                    if ((int)clock.Elapsed.TotalSeconds % 20 == 0) Console.WriteLine("Long countdown: " + (int)clock.Elapsed.TotalSeconds + "s elapsed");
                }
                while (!(bool)Get(pet, "alerting") && clock.Elapsed.TotalSeconds < seconds + 5) Pump(50);
                CheckRaised(pet, cover, roleEffects[roleEffects.Length - 1]);
                Click(sprite); Pump(250); CheckAcknowledged(pet, cover);
                Console.WriteLine("PASS actual " + seconds + "-second background countdown and acknowledgement");
            }
            cover.Close(); pet.Close(); app.Shutdown(); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static void Expire(PetWindow pet)
    {
        typeof(PetWindow).GetField("deadline", Flags).SetValue(pet, DateTimeOffset.UtcNow.AddSeconds(-1));
        Call(pet, "UpdateCountdown"); Pump(100);
    }
    static void CheckRaised(PetWindow pet, Window cover, PetAlertEffect effect)
    {
        Require((bool)Get(pet, "alerting"), "Countdown completed");
        Require(IsWindowVisible(Handle(pet)) && !IsIconic(Handle(pet)), "Character must actually be visible, not only marked Topmost");
        Require(pet.Topmost && (GetWindowLong(Handle(pet), -20) & 8) != 0 && Above(pet, cover),
            "Character is natively topmost above the covering window: managed=" + pet.Topmost +
            " native=" + ((GetWindowLong(Handle(pet), -20) & 8) != 0) + " above=" + Above(pet, cover));
        Require(!pet.ShowInTaskbar, "Character stays absent from taskbar");
        var effects = Get(pet, "effectsWindow") as Window;
        if (effect.motion == "glow") Require(effects == null, "Glow requires no extra window");
        else Require(effects != null && IsWindowVisible(Handle(effects)) && (GetWindowLong(Handle(effects), -20) & 8) != 0 &&
            Above(effects, pet), "Effect window remains visible above the character: visible=" + (effects != null && IsWindowVisible(Handle(effects))) +
            " topmost=" + (effects != null && (GetWindowLong(Handle(effects), -20) & 8) != 0) + " above=" + (effects != null && Above(effects, pet)));
    }
    static void CheckAcknowledged(PetWindow pet, Window cover)
    {
        Require(!(bool)Get(pet, "alerting") && !(bool)Get(pet, "previewing") && Get(pet, "effectsWindow") == null, "Click stops all alert visuals");
        Require(!pet.Topmost && (GetWindowLong(Handle(pet), -20) & 8) == 0 && !Above(pet, cover), "Acknowledgement restores bottom layer");
        Require(Get(pet, "settingsDialog") == null && Get(pet, "chat") == null &&
            !((DispatcherTimer)Get(pet, "singleClick")).IsEnabled, "Acknowledgement opens no timer or chat window");
    }
    static bool Above(Window candidate, Window reference)
    {
        for (IntPtr cursor = GetWindow(Handle(reference), 3); cursor != IntPtr.Zero; cursor = GetWindow(cursor, 3))
            if (cursor == Handle(candidate)) return true;
        return false;
    }
    static IntPtr Handle(Window window) { return new WindowInteropHelper(window).Handle; }
    static object Get(object instance, string name) { return instance.GetType().GetField(name, Flags).GetValue(instance); }
    static object Call(object instance, string name, params object[] args) { return instance.GetType().GetMethod(name, Flags).Invoke(instance, args); }
    static void Press(Image sprite) { sprite.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent }); }
    static void Release(Image sprite) { sprite.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent }); }
    static void Click(Image sprite) { Press(sprite); Release(sprite); }
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    static void Pump(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        do { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(delegate { frame.Continue = false; })); Dispatcher.PushFrame(frame); Thread.Sleep(5); } while (clock.ElapsedMilliseconds < milliseconds);
    }
}
