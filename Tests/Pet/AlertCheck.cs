using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
            Require(PetWindow.NextCountdownTick(TimeSpan.FromHours(4)) == TimeSpan.FromSeconds(1) &&
                PetWindow.NextCountdownTick(TimeSpan.FromMilliseconds(3724)) == TimeSpan.FromMilliseconds(724) &&
                PetWindow.NextCountdownTick(TimeSpan.FromTicks(1)) == TimeSpan.FromMilliseconds(1),
                "Timer wakes at the next displayed second, rounding sub-millisecond delays up");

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
            Click(sprite); CheckRunner.Until(() => Get(pet, "settingsDialog") != null, "Timer editor did not open");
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
            CheckAlertHold(pet, sprite, cover);
            cover.Close();
            CheckRoleEffectsAcrossPoses(pet);
            pet.Close(); app.Shutdown(); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static void Expire(PetWindow pet)
    {
        typeof(PetWindow).GetField("deadline", Flags).SetValue(pet, DateTimeOffset.UtcNow.AddSeconds(-1));
        Call(pet, "UpdateCountdown"); Pump(100);
    }

    static void CheckAlertHold(PetWindow pet, Image sprite, Window cover)
    {
        foreach (int seconds in new[] { 1, 2 })
        {
            Require((bool)Call(pet, "SetAlertHoldSeconds", seconds), "Cannot save hold duration");
            Expire(pet);
            var elapsed = Stopwatch.StartNew();
            Click(sprite);
            Require((bool)Get(pet, "holdingAfterAlert"), "Acknowledgement did not enter the hold");
            CheckRunner.Until(() =>
            {
                if (!(bool)Get(pet, "holdingAfterAlert")) return true;
                Require(pet.Topmost && Above(pet, cover), "Pet left foreground during hold at " + elapsed.ElapsedMilliseconds + " ms");
                Require(!(bool)Get(pet, "alerting") && Get(pet, "effectsWindow") == null &&
                    Get(pet, "settingsDialog") == null, "Acknowledgement left effects or opened the timer");
                return false;
            }, "Post-alert hold did not end", seconds * 1000 + 1500);
            Require(elapsed.ElapsedMilliseconds >= seconds * 1000 - 40, "Hold ended early: " + elapsed.ElapsedMilliseconds);
            Console.WriteLine("PASS {0}s foreground hold: {1} ms", seconds, elapsed.ElapsedMilliseconds);
            CheckAcknowledged(pet, cover);
        }
        Call(pet, "PreviewEffect"); Click(sprite); Pump(100);
        CheckAcknowledged(pet, cover);
        Call(pet, "SetAlertHoldSeconds", 1);
        var interval = new TimeSpan(3, 12, 45);
        var preset = TimeSpan.FromMinutes(25);
        Call(pet, "SetDefaultDuration", preset);
        Call(pet, "StartCountdown", interval);
        Call(pet, "OpenSettings");
        Expire(pet); Click(sprite); CheckRunner.Until(() => !(bool)Get(pet, "holdingAfterAlert"), "Post-alert hold did not end");
        Require(!pet.Topmost, "An already open timer editor must not make the hold permanent");
        var runningEditor = (TimerDialog)Get(pet, "settingsDialog");
        Require(Equals(((Button)Get(runningEditor, "start")).Content, "开始计时") &&
            !((Button)Get(runningEditor, "stop")).IsVisible, "Expiry updates an open editor");
        runningEditor.Close();
        Click(sprite); CheckRunner.Until(() => Get(pet, "settingsDialog") != null, "Timer editor did not open");
        var ordinary = (TimerDialog)Get(pet, "settingsDialog");
        Require(((TextBox)Get(ordinary, "minutes")).Text == "25" && ((TextBox)Get(ordinary, "hours")).Text == "",
            "After hold timeout, ordinary opening still uses the saved default");
        ordinary.Close();
        Call(pet, "StartCountdown", interval);
        Expire(pet); Click(sprite); Pump(100);
        Click(sprite); Pump(1100);
        var editor = (TimerDialog)Get(pet, "settingsDialog");
        Require(editor != null && editor.IsVisible && editor.Topmost && Above(editor, cover),
            "A new timer can be edited beyond the hold interval");
        Require(((TextBox)Get(editor,"hours")).Text == "3" && ((TextBox)Get(editor,"minutes")).Text == "12" &&
            ((TextBox)Get(editor,"seconds")).Text == "45", "Repeat uses the full last duration");
        var start = (Button)Get(editor, "start");
        Require(start.IsVisible && Equals(start.Content,"开始计时"), "One-click repeat is available");
        start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(100);
        Require(interval.Equals(Get(pet,"lastDuration")) && preset.Equals(Get(pet,"defaultDuration")),
            "Repeating starts the correct duration without editing the preset");
        Require(Get(pet, "deadline") != null && !pet.Topmost && !Above(pet, cover), "Starting the next timer restores the layer");
        Expire(pet); Click(sprite); Pump(100);
        Click(sprite); CheckRunner.Until(() => Get(pet, "settingsDialog") != null, "Timer editor did not open");
        ((TimerDialog)Get(pet, "settingsDialog")).Close(); Pump(100);
        CheckAcknowledged(pet, cover);
        Expire(pet); Click(sprite);
        Call(pet, "StartCountdown", TimeSpan.FromHours(1)); Expire(pet); Pump(1100);
        Require(pet.Topmost && (bool)Get(pet, "alerting"), "A previous hold cannot demote another alarm");
        Call(pet, "SetLayer", true); Click(sprite); CheckRunner.Until(() => !(bool)Get(pet, "holdingAfterAlert"), "Post-alert hold did not end");
        Require(pet.Topmost && !(bool)Get(pet, "holdingAfterAlert"), "Always-on-top stays on");
        Call(pet, "SetAlertHoldSeconds", 2);
        Call(pet, "StartCountdown", TimeSpan.FromSeconds(2)); CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000);
        Require((bool)Get(pet, "alerting"), "Actual two-second timer expires");
        Click(sprite); Pump(150);
        Click(sprite); CheckRunner.Until(() => Get(pet, "settingsDialog") != null, "Timer editor did not open");
        var pinned = (TimerDialog)Get(pet, "settingsDialog");
        Require(((TextBox)Get(pinned, "seconds")).Text == "2" && ((TextBox)Get(pinned, "minutes")).Text == "",
            "Pinned pet also offers repeat during the configured interval");
        pinned.Close(); Pump(50);
        Require(pet.Topmost, "Dismissing repeat does not unpin");
        Call(pet, "SetLayer", false);
        Call(pet, "SetAlertHoldSeconds", 0);
        Console.WriteLine("PASS repeat after a real 2-second countdown, multi-hour repeat and default isolation");
        Console.WriteLine("PASS timed 1s/2s holds, preview exclusion, next timer, dismissal, later alarm and pinned mode");
    }

    static void CheckRoleEffectsAcrossPoses(PetWindow pet)
    {
        Call(pet, "OpenSettings");
        var settings = (TimerDialog)Get(pet, "settingsDialog");
        var picker = (ComboBox)Get(settings, "effects");
        foreach (var role in PetAppearance.All.Select(look => look.Character).Distinct())
        {
            Call(pet, "SetAppearance", role.Appearances[0]);
            foreach (var effect in role.AlertEffects)
            {
                picker.SelectedItem = effect;
                Call(pet, "PreviewEffect");
                foreach (var pose in role.Appearances)
                {
                    Call(pet, "SetAppearance", pose); Pump(35);
                    Require(ReferenceEquals(picker.ItemsSource, role.AlertEffects) && picker.SelectedItem == effect,
                        "Settings changed the role's selection on " + pose.Id);
                    CheckPoseEffect(pet, pose, effect);
                }
                Call(pet, "StopAlert");
            }
            var expiry = role.AlertEffects.FirstOrDefault(e => e.motion == "cards") ?? role.AlertEffects[0];
            picker.SelectedItem = expiry;
            Call(pet, "StartCountdown", TimeSpan.FromSeconds(1)); CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000);
            Require((bool)Get(pet, "alerting"), "Real countdown expiry for " + role.id);
            CheckPoseEffect(pet, role.Appearances.Last(), expiry);
            foreach (var pose in role.Appearances)
            {
                Call(pet, "SetAppearance", pose); Pump(35);
                CheckPoseEffect(pet, pose, expiry);
            }
            Call(pet, "StopAlert");
            Console.WriteLine("PASS {0}: {1} poses x {2} effects, preview selection and live countdown expiry", role.name, role.Appearances.Length, role.AlertEffects.Length);
        }
        settings.Close();
    }

    static void CheckPoseEffect(PetWindow pet, PetAppearance pose, PetAlertEffect effect)
    {
        var overlay = (Window)Get(pet, "effectsWindow");
        Require(ReferenceEquals(((Image)Get(pet, "glowSprite")).Source, pose.Image), "Glow must fit " + pose.Id);
        string context = pose.Id + "/" + effect.id;
        Require(overlay != null && ReferenceEquals(Get(overlay, "effect"), effect), "Selected effect: " + context);
        var outline = pose.AlertOutline;
        var particles = ((IList)Get(overlay, "particles")).Cast<object>().ToArray();
        var anchor = (Rect)Get(overlay, "anchor");
        Require(ReferenceEquals(Get(overlay, "outline"), outline) && particles.Length == 18, "Full silhouette burst: " + context);
        if (effect.id == "rabbits")
            Require(effect.Textures != null && effect.Textures.Length == 2 &&
                effect.Textures[0] == AppResources.Image("SparxieSparklyRabbit.png") &&
                effect.Textures[1] == AppResources.Image("SparxieFireShroom.png"), "Both official rabbit motifs: " + context);
        if (effect.id == "fox-mask")
            Require(effect.Textures != null && effect.Textures.Length == 1 &&
                effect.Textures[0] == AppResources.Image("SparkleFoxMask.png"), "Official fox mask: " + context);
        var edge = new Point[720];
        for (int i = 0; i < edge.Length; i++)
        {
            Vector normal;
            Point p = outline.Sample((double)i / edge.Length, out normal);
            edge[i] = new Point(anchor.X + p.X * anchor.Width, anchor.Y + p.Y * anchor.Height);
        }
        var interior = new Point(edge.Average(p => p.X), edge.Average(p => p.Y));
        var starts = particles.Select(ParticlePosition).ToArray();
        int previous = -1;
        Pump(110);
        for (int i = 0; i < particles.Length; i++)
        {
            var particle = particles[i];
            var visual = (FrameworkElement)Get(particle, "Visual");
            if (effect.Textures != null)
                Require(visual is Image && ((Image)visual).Source == effect.Textures[i % effect.Textures.Length], "Alternating role textures: " + context);
            else if (effect.Sprite != null)
                Require(visual is Image && ((Image)visual).Source == effect.Sprite, "Role motif: " + context);
            else
                Require(visual is Border && visual.Width == 30 && visual.Height == 43, "Original card face: " + context);

            var velocity = new Vector((double)Get(particle, "Vx"), (double)Get(particle, "Vy"));
            Require(velocity.Length >= 44.999 && velocity.Length <= 60.001 && (double)Get(particle, "Lifetime") == 2.4,
                "Reference speed and lifetime: " + context);
            var center = new Point((double)Get(particle, "X") + visual.Width / 2, (double)Get(particle, "Y") + visual.Height / 2);
            Point origin = center - 18 * velocity / velocity.Length;
            int nearest = 0;
            for (int j = 1; j < edge.Length; j++)
                if ((edge[j] - origin).LengthSquared < (edge[nearest] - origin).LengthSquared) nearest = j;
            Require((edge[nearest] - origin).Length < 3, "Starts just outside the current outline: " + context);
            if (previous >= 0)
                Require(Math.Abs((nearest - previous + edge.Length) % edge.Length - edge.Length / 18) <= 2,
                    "Even coverage around the entire body: " + context);
            previous = nearest;

            Point observed = ParticlePosition(particle);
            Vector travel = observed - starts[i];
            Require(visual.Opacity > 0 && Vector.Multiply(travel, velocity) > 0 &&
                Math.Abs(Vector.CrossProduct(travel, velocity)) < .01 &&
                (observed - interior).Length > (starts[i] - interior).Length,
                "Rendered particle travels outward between frames: " + context);
        }
    }

    static Point ParticlePosition(object particle)
    {
        var transform = (TranslateTransform)Get(particle, "Translation");
        var visual = (FrameworkElement)Get(particle, "Visual");
        return new Point(transform.X + visual.Width / 2, transform.Y + visual.Height / 2);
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
        Require(effects != null && IsWindowVisible(Handle(effects)) && (GetWindowLong(Handle(effects), -20) & 8) != 0 &&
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
    static object Call(object instance, string name, params object[] args) { return instance.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, arg => arg.GetType()), null).Invoke(instance, args); }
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
