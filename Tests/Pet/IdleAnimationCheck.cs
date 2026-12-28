using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class IdleAnimationCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { Run(); app.Shutdown(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }

    static void CheckTranslucentOutline()
    {
        const int side = 32;
        var pixels = new byte[side * side * 4];
        for (int y = 6; y < 26; y++)
            for (int x = 6; x < 26; x++)
                pixels[(y * side + x) * 4 + 3] = 80;
        var image = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, 4 * side);
        var outline = new PetOutline(image);
        for (int i = 0; i < 72; i++)
        {
            Vector normal;
            Point point = outline.Sample(i / 72.0, out normal);
            Require(point.X >= 6.0 / side && point.X <= 25.0 / side && point.Y >= 6.0 / side && point.Y <= 25.0 / side &&
                Vector.Multiply(point - new Point(.5, .5), normal) > 0, "Custom translucent art emits from its own silhouette");
        }
        Array.Clear(pixels, 0, pixels.Length);
        image = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, pixels, 4 * side);
        outline = new PetOutline(image);
        Vector direction;
        Point origin = outline.Sample(.375, out direction);
        Require(Math.Abs(direction.Length - 1) < 1e-6 && Vector.Multiply(origin - new Point(.5, .5), direction) > 0,
            "Transparent placeholder has a usable perimeter");
        try { new PetOutline(image, true); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Explicit import validation must reject a missing silhouette");
    }

    static void Run()
    {
        CheckActionSelection();
        CheckTranslucentOutline();
        PetAppearance original = PetAppearance.All[0];
        PetOutline outline = original.AlertOutline;
        Require(ReferenceEquals(outline, original.AlertOutline), "Outline must be cached");
        double minX = 1, maxX = 0, minY = 1, maxY = 0;
        for (int i = 0; i < 128; i++)
        {
            Vector normal;
            Point p = outline.Sample(i / 128.0, out normal);
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
            minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            Require(Math.Abs(normal.Length - 1) < 0.0001, "Unit outline normals");
        }
        Require(minX < .15 && maxX > .85 && minY < .03 && maxY > .97,
            "Outline must cover both hair edges, head and feet");
        foreach (var look in original.Character.Appearances)
            if (look != original)
                Require(look.Id == "portrait-angry" || !look.SupportsIdleAnimation,
                    "Sparxie's other poses keep their own idle action settings");

        string prefs = Path.Combine(output, "idle-preferences.txt");
        File.WriteAllLines(prefs, new[] { "False", "False", "portrait-original", "1", "100", "False", "0" });
        var pet = new PetWindow(prefs); pet.Show(); Pump(40);
        pet.Left = SystemParameters.WorkArea.Left + 350; pet.Top = SystemParameters.WorkArea.Top + 100;
        var animator = (PetIdleAnimator)Get(pet, "idleAnimator");
        var timer = (DispatcherTimer)Get(animator, "timer");
        var sprite = (Image)Get(pet, "sprite");
        var screen = (Grid)Get(pet, "screen");
        Require(animator.Enabled && timer.IsEnabled && timer.Interval.TotalMinutes >= 10 && timer.Interval.TotalMinutes <= 60,
            "Legacy prefs use the new 10-60 minute idle interval");
        CheckActionMenus(pet, animator, sprite, original);
        Call(pet, "StartCountdown", TimeSpan.FromHours(3));
        object deadline = Get(pet, "deadline");
        timer.Interval = TimeSpan.FromMilliseconds(25);
        var firstFrame = Stopwatch.StartNew();
        while (firstFrame.ElapsedMilliseconds < 1200 && !(animator.IsPlaying && ((PetPoseRenderer)Get(pet, "poseRenderer")).IsVisible)) Pump(10);
        Require(animator.IsPlaying && ((PetPoseRenderer)Get(pet, "poseRenderer")).IsVisible, "Automatic idle trigger plays continuous clip");
        Save(pet, null, "wave-lift.png");
        CheckRunner.Until(() => Get(pet, "idleFrame") != null && ((PetAnimationFrame)Get(pet, "idleFrame")).LayerTime > 180, "Wave did not advance");
        var lift = (PetAnimationFrame)Get(pet, "idleFrame");
        Require(animator.IsPlaying && lift.Layers != null && lift.LayerTime > 180, "Wave advances into its articulated lift");
        Save(pet, null, "wave-out.png");
        Pump(320); Save(pet, null, "wave-in.png");
        foreach (int percent in new[] { 20, 70, 120 })
        {
            Call(pet, "SetScalePercent", percent); Pump(15);
            Rect bounds = screen.TransformToAncestor(pet).TransformBounds(new Rect(0, 0, screen.ActualWidth, screen.ActualHeight));
            Require(Math.Abs(bounds.Width - screen.Width * percent / 100.0) < 1, "Animated timer scales with artwork");
            Require(deadline.Equals(Get(pet, "deadline")), "Animation and resize preserve countdown");
        }
        CheckRunner.Until(() => !animator.IsPlaying, "Wave did not finish", 4000);
        Require(!animator.IsPlaying && ReferenceEquals(sprite.Source, original.Image), "Wave returns to original portrait");
        Call(pet, "SetScalePercent", 100);
        foreach (PetAnimationFrame frame in PetIdleClip.Wave.Frames)
        {
            var bitmap = new FormatConvertedBitmap(frame.Image, PixelFormats.Bgra32, null, 0);
            int stride = bitmap.PixelWidth * 4;
            var pixels = new byte[stride * bitmap.PixelHeight]; bitmap.CopyPixels(pixels, stride, 0);
            for (int y = 0; y < 3; y++) for (int x = 0; x < 5; x++)
            {
                int px = (int)((frame.Screen.X + frame.Screen.Width * (.12 + x * .19)) * bitmap.PixelWidth);
                int py = (int)((frame.Screen.Y + frame.Screen.Height * (.2 + y * .3)) * bitmap.PixelHeight);
                int n = py * stride + px * 4;
                Require(pixels[n] < 50 && pixels[n + 1] < 50 && pixels[n + 2] < 50 && pixels[n + 3] > 220,
                    "Every animation frame keeps digits inside the opaque black timer screen");
            }
        }
        Console.WriteLine("PASS cached outline covers head/hair/feet; timed wave sequence, screen anchors, all sampled scales and countdown preservation");

        Require(animator.PlayNow(), "Manual preview");
        sprite.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Require(!animator.IsPlaying && ReferenceEquals(sprite.Source, original.Image), "Mouse press interrupts wave before click/drag");
        sprite.ReleaseMouseCapture();
        sprite.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.LostMouseCaptureEvent });
        Require(animator.PlayNow(), "Replay after interaction");
        Call(pet, "SetAppearance", PetAppearance.All[4]);
        Require(!animator.IsPlaying && ReferenceEquals(sprite.Source, PetAppearance.All[4].Image) && !animator.PlayNow(),
            "Appearance switch cancels wave and unsupported pose cannot play");
        Call(pet, "SetAppearance", original);
        Call(pet, "OpenSettings", false);
        Require(!animator.PlayNow(), "Settings prevent idle animation");
        var settings = (TimerDialog)Get(pet, "settingsDialog");
        var minutes = (TextBox)Get(settings, "minutes"); minutes.Text = "17";
        CheckPreviewWithWindow(pet, animator, settings);
        Require(minutes.Text == "17" && deadline.Equals(Get(pet, "deadline")), "Preview preserves timer input and deadline");
        settings.Close();
        Call(pet, "OpenChat", false); Pump(40);
        var chat = (ChatController)Get(pet, "chat");
        var bubble = (ChatBubbleWindow)Get(chat, "bubble");
        ((TextBox)Get(bubble, "input")).Text = "预览时保留草稿";
        CheckPreviewWithWindow(pet, animator, bubble);
        Call(chat, "SwitchToFull"); Pump(40);
        CheckPreviewWithWindow(pet, animator, (Window)Get(chat, "full"));
        chat.OpenSettings(); Pump(40);
        var chatSettings = (Window)Get(chat, "settings");
        CheckPreviewWithWindow(pet, animator, chatSettings);
        chatSettings.Close();
        Require(((ChatSession)Get(chat, "session")).Draft == "预览时保留草稿", "Preview preserves chat draft in both modes");
        Call(chat, "Dismiss"); Pump(20);
        Call(pet, "SetIdleAnimationEnabled", false);
        Require(!timer.IsEnabled && animator.PlayNow(), "Manual preview still works with automatic animation disabled");
        animator.Cancel();

        Call(pet, "StartCountdown", TimeSpan.FromSeconds(1));
        Require(animator.PlayNow(), "Wave during countdown");
        CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000);
        Require((bool)Get(pet, "alerting") && pet.Topmost && !animator.IsPlaying && ReferenceEquals(sprite.Source, original.Image),
            "Expiry interrupts wave and raises original portrait with effect");
        var effects = (AlertEffectsWindow)Get(pet, "effectsWindow");
        var particles = (IList)Get(effects, "particles");
        Rect anchor = (Rect)Get(effects, "anchor");
        Save(pet, effects, "outline-cards.png");
        Require(particles.Count == 18, "Outline burst has 18 cards");
        double top = double.MaxValue, bottom = double.MinValue, left = double.MaxValue, right = double.MinValue;
        foreach (object particle in particles)
        {
            double x = (double)Get(particle, "X") + 15, y = (double)Get(particle, "Y") + 21.5;
            top = Math.Min(top, y); bottom = Math.Max(bottom, y); left = Math.Min(left, x); right = Math.Max(right, x);
            Require(Math.Abs(x - (anchor.X + anchor.Width / 2)) > anchor.Width * .10 ||
                Math.Abs(y - (anchor.Y + anchor.Height * .40)) > anchor.Height * .12,
                "Cards must not originate in the central torso: " + ((x - anchor.X) / anchor.Width) + ", " + ((y - anchor.Y) / anchor.Height));
        }
        Require(top < anchor.Top + 30 && bottom > anchor.Bottom - 30 &&
            left < anchor.Left + 30 && right > anchor.Right - 30, "Actual card burst surrounds whole silhouette");
        Call(pet, "StopAlert");
        Require(!pet.Topmost && !timer.IsEnabled, "Acknowledgement restores bottom layer and disabled idle mode");
        pet.Close();
        Require(!timer.IsEnabled && !animator.PlayNow(), "Closed pet disposes pending animation");
        var restored = new PetWindow(prefs);
        Require(!(bool)Get(restored, "idleAnimationEnabled"), "Automatic animation switch persists");
        restored.Close();
        Console.WriteLine("PASS click/drag cancellation, appearance/settings guards, manual preview, expiry priority, full silhouette card burst, cleanup and persisted switch");
    }

    static void CheckActionSelection()
    {
        int loads = 0;
        var actions = new[]
        {
            new PetIdleAction("a", "A", delegate { loads++; return PetIdleClip.Wave; }),
            new PetIdleAction("b", "B", delegate { loads++; return PetIdleClip.Wave; }),
            new PetIdleAction("c", "C", delegate { loads++; return PetIdleClip.Wave; })
        };
        var random = new Random(17);
        PetIdleAction previous = null;
        var seen = new HashSet<string>();
        for (int i = 0; i < 120; i++)
        {
            PetIdleAction next = PetIdleAction.Pick(actions, random, previous);
            Require(Array.IndexOf(actions, next) >= 0 && next != previous, "Selection stays in pose and avoids immediate repeats");
            seen.Add(next.Id); previous = next;
        }
        Require(seen.Count == 3 && loads == 0, "All registered actions are reachable without eagerly decoding assets");
        Require(PetIdleAction.Pick(new PetIdleAction[0], random, previous) == null, "Empty group has no cross-pose fallback");
        Require(PetIdleAction.Pick(new[] { actions[0] }, random, actions[0]) == actions[0], "Single-action group can repeat");
        Require(PetAppearance.Find("portrait-angry").IdleActions.Count == 3 &&
            PetAppearance.Find("chibi-original").IdleActions.Count == 0, "Angry has its own three actions; chibi does not inherit the standing wave");
    }

    static void CheckActionMenus(PetWindow pet, PetIdleAnimator animator, Image sprite, PetAppearance original)
    {
        var actions = (MenuItem)Get(pet, "actionsItem");
        Require(actions.IsEnabled && actions.Items.Count == 1, "Menu reflects the current pose's registered actions");
        var wave = (MenuItem)actions.Items[0];
        var menu = sprite.ContextMenu;
        menu.PlacementTarget = sprite; menu.IsOpen = true; Pump(50);
        var development = (MenuItem)actions.Parent;
        development.IsSubmenuOpen = true; Pump(50);
        actions.IsSubmenuOpen = true; Pump(50);
        var popup = (Popup)actions.Template.FindName("PART_Popup", actions);
        Require(popup != null && popup.IsOpen && wave.IsVisible && wave.ActualWidth > 50,
            "Themed action submenu actually opens and lays out its entries");
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(Render((FrameworkElement)popup.Child)));
        using (var file = File.Create(Path.Combine(output, "idle-action-menu.png"))) encoder.Save(file);
        Require(!animator.PlayNow(), "An open menu blocks automatic idle playback");
        CheckRunner.ClickMenu(wave);
        CheckRunner.Until(() => Get(pet, "idleFrame") != null && ((PetAnimationFrame)Get(pet, "idleFrame")).LayerTime >= 200, "Initial preview did not advance");
        Require(animator.IsPlaying && menu.IsOpen && development.IsSubmenuOpen && actions.IsSubmenuOpen,
            "A wave advances while its action list stays open");
        CheckRunner.ClickMenu(wave);
        Require(animator.IsPlaying && ((PetAnimationFrame)Get(pet, "idleFrame")).LayerTime < 200,
            "Clicking the same action again restarts it");
        Call(pet, "SetAppearance", PetAppearance.Find("archivist"));
        actions.IsSubmenuOpen = false;
        var entrance = (MenuItem)Get(pet, "entryItem");
        CheckRunner.ClickMenu(entrance);
        CheckRunner.Until(() => Get(pet, "idleFrame") != null && ((PetAnimationFrame)Get(pet, "idleFrame")).EntryOffset.HasValue, "Entrance did not start");
        Require(menu.IsOpen && development.IsSubmenuOpen && animator.IsPlaying &&
            ((PetAnimationFrame)Get(pet, "idleFrame")).EntryOffset.HasValue, "Entrance plays in the same open menu");
        Call(pet, "SetAppearance", original);
        menu.IsOpen = false;
        wave.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Call(pet, "SetAppearance", PetAppearance.Find("portrait-angry"));
        Pump(40);
        Require(!animator.IsPlaying && actions.IsEnabled && actions.Items.Count == 3,
            "Switching pose replaces previews and stops the previous pose's action");
        wave.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(20);
        Require(!animator.IsPlaying, "Stale action item cannot inject a wave into an angry pose");
        Call(pet, "SetAppearance", original);
        ((MenuItem)actions.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(25);
        Require(animator.IsPlaying, "WPF menu previews selected matching action"); animator.Cancel();
        Console.WriteLine("PASS multi-action selection, pose isolation, lazy loading, themed submenus and stale preview rejection");
    }

    static void CheckPreviewWithWindow(PetWindow pet, PetIdleAnimator animator, Window editor)
    {
        Pump(100);
        var anchor = (PetChatAnchor)typeof(PetWindow).GetMethod("ChatAnchor", Flags).Invoke(pet, null);
        Require(!anchor.Body.IntersectsWith(new Rect(editor.Left, editor.Top, editor.ActualWidth, editor.ActualHeight)),
            editor.Title + " initially leaves the artwork visible");
        var menu = ((Image)Get(pet, "sprite")).ContextMenu;
        var actions = (MenuItem)Get(pet, "actionsItem");
        menu.IsOpen = true; Pump(30);
        ((MenuItem)actions.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        CheckRunner.Until(() => Get(pet, "idleFrame") != null && ((PetAnimationFrame)Get(pet, "idleFrame")).LayerTime > 0 && ((PetPoseRenderer)Get(pet, "poseRenderer")).IsVisible, "Preview did not advance");
        var frame = (PetAnimationFrame)Get(pet, "idleFrame");
        Require(animator.IsPlaying && frame != null && frame.LayerTime > 0 && ((PetPoseRenderer)Get(pet, "poseRenderer")).IsVisible,
            string.Format("Preview in {0}: playing={1}, frame time={2}", editor.Title, animator.IsPlaying, frame == null ? -1 : frame.LayerTime));
        Require(editor.IsVisible, "Preview leaves " + editor.Title + " open");
        menu.IsOpen = false; Pump(30);
        animator.Cancel();
        Require(!animator.PlayNow(), "Automatic idle playback still waits while " + editor.Title + " is open");
    }

    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static void Call(object target, string name, params object[] args) { target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame); Thread.Sleep(5);
        } while (clock.ElapsedMilliseconds < ms);
    }
    static RenderTargetBitmap Render(FrameworkElement window)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2), (int)Math.Ceiling(window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window); return bitmap;
    }
    static void Save(Window pet, Window effects, string name)
    {
        double width = effects == null ? pet.Width : effects.Width, height = effects == null ? pet.Height : effects.Height;
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(28, 25, 35)), null, new Rect(0, 0, width, height));
            drawing.DrawImage(Render(pet), new Rect(effects == null ? 0 : pet.Left - effects.Left,
                effects == null ? 0 : pet.Top - effects.Top, pet.Width, pet.Height));
            if (effects != null) drawing.DrawImage(Render(effects), new Rect(0, 0, width, height));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * 2), (int)Math.Ceiling(height * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
}
