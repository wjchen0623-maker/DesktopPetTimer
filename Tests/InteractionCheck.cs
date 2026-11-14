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
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class InteractionCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Application app;
    static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [STAThread] static int Main()
    {
        app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { Run(); app.Shutdown(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static void Run()
    {
        string folder = Path.Combine(output, "interaction-check-" + DateTime.Now.ToString("yyyyMMddHHmmssfff"));
        Directory.CreateDirectory(folder);
        string prefs = Path.Combine(folder, "prefs.txt");
        File.WriteAllLines(prefs, new[] { "True", "False", "portrait-original", "0", "100", "False" });
        var pet = new PetWindow(prefs); pet.Show(); Pump(30);
        var sprite = (Image)Get(pet, "sprite");
        int wait = (int)((DispatcherTimer)Get(pet, "singleClick")).Interval.TotalMilliseconds;
        Require(wait > 0 && wait <= 180, "Single-click arbitration is capped at 180 ms");
        bool unexpectedSettings = false;
        var modalGuard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        modalGuard.Tick += delegate
        {
            var dialog = Get(pet, "settingsDialog") as TimerDialog;
            if (dialog != null && dialog.IsVisible) { unexpectedSettings = true; dialog.Close(); }
        };
        modalGuard.Start();
        Click(sprite, 1);
        Require(Get(pet, "settingsDialog") == null && ((DispatcherTimer)Get(pet, "singleClick")).IsEnabled, "Single click waits for double-click decision");
        Pump(Math.Min(80, wait / 3)); Click(sprite, 2); Pump(wait + 80);
        var controller = (ChatController)Get(pet, "chat");
        Require(!unexpectedSettings && controller != null && ((ChatBubbleWindow)Get(controller, "bubble")).IsVisible && Get(pet, "settingsDialog") == null, "Double click opens chat without a timer dialog");
        Call(controller, "Dismiss");

        // Capture loss is the path used when dragging releases the image's capture.
        Press(sprite, 1); sprite.ReleaseMouseCapture(); Release(sprite); Pump(wait + 50);
        Require(!((DispatcherTimer)Get(pet, "singleClick")).IsEnabled && Get(pet, "settingsDialog") == null, "A cancelled/dragged press does not trigger a click action");
        Console.WriteLine("PASS single/double click discrimination and capture-loss cancellation");
        modalGuard.Stop();

        int doubleTime = System.Windows.Forms.SystemInformation.DoubleClickTime;
        foreach (int interval in new[] { 300, doubleTime - 50 }.Distinct().Where(ms => ms > wait && ms < doubleTime))
        {
            Click(sprite, 1); Pump(interval);
            var displayed = Get(pet, "settingsDialog") as TimerDialog;
            Require(displayed != null && displayed.IsVisible && IsWindowEnabled(new WindowInteropHelper(pet).Handle), "Early settings remain modeless and the pet accepts a second click");
            Click(sprite, 1); Pump(40); // Window focus changes need not preserve WPF's native ClickCount.
            Require(Get(pet, "settingsDialog") == null && ((ChatBubbleWindow)Get(controller, "bubble")).IsVisible,
                "Normal double click at " + interval + " ms replaces settings with chat");
            Call(controller, "Dismiss");
            Console.WriteLine("PASS normal double click at " + interval + " ms after quick settings display");
        }

        // Reproduce the second click being delivered to the settings window at the same screen point.
        Click(sprite, 1); Pump(wait + 65);
        var overlap = (TimerDialog)Get(pet, "settingsDialog");
        var down = Args(1, UIElement.PreviewMouseDownEvent);
        overlap.RaiseEvent(down);
        Require(down.Handled, "Overlapping settings intercept the continuation before controls receive it");
        var up = Args(1, UIElement.PreviewMouseUpEvent); overlap.RaiseEvent(up); Pump(30);
        Require(up.Handled && !overlap.Accepted && Get(pet, "settingsDialog") == null && ((ChatBubbleWindow)Get(controller, "bubble")).IsVisible,
            "Second click on overlapping settings switches to chat without submitting a timer");
        Call(controller, "Dismiss");

        var gesture = new PetClickGesture();
        Point origin = new Point(100, 100);
        Require(!gesture.Begin(1000, origin) && gesture.Begin(1000 + doubleTime, origin), "System double-click time inclusive boundary");
        gesture.Begin(2000, origin);
        Require(!gesture.IsContinuation(2000 + doubleTime + 1, origin), "Late second click rejected");
        Require(!gesture.IsContinuation(2001, new Point(130, 100)), "Distant second click rejected");
        gesture.Cancel(); Require(!gesture.IsContinuation(2002, origin), "Cancelled gesture rejected");
        gesture.Begin(int.MaxValue - 50, origin);
        Require(gesture.IsContinuation(unchecked(int.MaxValue + 50), origin), "Timestamp wrap remains correct");
        Console.WriteLine("PASS popup overlap interception, system timing/distance limits and cancelled gestures");

        bool opened = false, presetHidden = false;
        var clickLatency = new Stopwatch();
        double visibleAfter = 0;
        var observer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        observer.Tick += delegate
        {
            var dialog = Get(pet, "settingsDialog") as TimerDialog;
            if (dialog == null || !dialog.IsVisible) return;
            opened = true;
            visibleAfter = clickLatency.Elapsed.TotalMilliseconds;
            presetHidden = !Descendants(dialog).OfType<TextBlock>().Any(t => t.Text == "快捷时长");
            SaveImage(dialog, "interaction-timer.png");
            dialog.Close(); observer.Stop();
        };
        observer.Start(); clickLatency.Start(); Click(sprite, 1); Pump(wait + 150); observer.Stop();
        Require(opened && presetHidden, "Single click still opens the custom-duration settings after the wait");
        Console.WriteLine("PASS delayed single-click settings and hidden presets");
        Console.WriteLine("Single-click dialog visible after " + Math.Round(visibleAfter) + " ms (arbitration " + wait + " ms)");

        Call(pet, "OpenSettings"); Pump(30);
        var startDialog = (TimerDialog)Get(pet, "settingsDialog");
        ((TextBox)Get(startDialog, "hours")).Text = "0";
        ((TextBox)Get(startDialog, "minutes")).Text = "2";
        ((TextBox)Get(startDialog, "seconds")).Text = "3";
        Descendants(startDialog).OfType<Button>().Single(b => (string)b.Content == "开始计时").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(startDialog.Accepted && Get(pet, "deadline") != null && Get(pet, "settingsDialog") == null, "Modeless Start submits countdown and closes settings");
        object deadline = Get(pet, "deadline");
        Click(sprite, 1); Pump(wait + 65); Click(sprite, 1); Pump(30);
        Require(deadline.Equals(Get(pet, "deadline")) && Get(pet, "settingsDialog") == null, "Double-click conversion preserves active countdown");
        Call(controller, "Dismiss");
        Call(pet, "OpenSettings"); Pump(30);
        var stopDialog = (TimerDialog)Get(pet, "settingsDialog");
        Descendants(stopDialog).OfType<Button>().Single(b => (string)b.Content == "停止计时").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(stopDialog.Accepted && Get(pet, "deadline") == null && Get(pet, "settingsDialog") == null, "Modeless Stop stops countdown and closes settings");
        Console.WriteLine("PASS modeless Start/Stop and unchanged countdown while converting a second click to chat");

        var menu = sprite.ContextMenu;
        Click(sprite, 1); menu.PlacementTarget = sprite; menu.IsOpen = true; Pump(50);
        Require(!((DispatcherTimer)Get(pet, "singleClick")).IsEnabled, "Right menu cancels a pending single click");
        Require(menu.Style != null && menu.Template != null, "Themed WPF context menu loaded");
        SaveImage(menu, "interaction-menu.png");
        var bottom = (MenuItem)Get(pet, "bottomItem");
        bottom.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(20);
        Require(bottom.IsChecked && !pet.Topmost, "Themed menu retains layer command and selection check");
        menu.IsOpen = false;
        var talk = menu.Items.OfType<MenuItem>().Single(item => (string)item.Header == "对话…");
        talk.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(40);
        Require(((ChatBubbleWindow)Get(controller, "bubble")).IsVisible, "Themed menu retains chat command");
        var tray = (System.Windows.Forms.NotifyIcon)Get(pet, "tray");
        Require(tray.ContextMenuStrip.Renderer.GetType() == typeof(System.Windows.Forms.ToolStripProfessionalRenderer) &&
            tray.ContextMenuStrip.Items[0].Text == "火花 · 甜梦电波", "Tray menu uses matching theme");
        Console.WriteLine("PASS rendered menu, right-click cancellation, layer check and chat command");
        pet.Close(); Pump(30);
        Require(app.Windows.Count == 0, "Cleanup");
    }
    static MouseButtonEventArgs Args(int count, RoutedEvent routed)
    {
        var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = routed };
        // WPF supplies ClickCount from native input; reproduce that value for in-process routed-event tests.
        FieldInfo field = typeof(MouseButtonEventArgs).GetFields(Flags).Single(f => f.FieldType == typeof(int) && f.Name.IndexOf("count", StringComparison.OrdinalIgnoreCase) >= 0);
        field.SetValue(e, count); Require(e.ClickCount == count, "WPF test click count"); return e;
    }
    static void Press(Image sprite, int count) { sprite.RaiseEvent(Args(count, UIElement.MouseLeftButtonDownEvent)); }
    static void Release(Image sprite) { sprite.RaiseEvent(Args(1, UIElement.MouseLeftButtonUpEvent)); }
    static void Click(Image sprite, int count) { Press(sprite, count); Release(sprite); }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static void Call(object target, string name) { target.GetType().GetMethod(name, Flags, null, Type.EmptyTypes, null).Invoke(target, null); }
    static void Require(bool yes, string message) { if (!yes) throw new InvalidOperationException(message); }
    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var next in Descendants(child)) yield return next; }
    }
    static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        do { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; })); Dispatcher.PushFrame(frame); Thread.Sleep(5); } while (clock.ElapsedMilliseconds < ms);
    }
    static void SaveImage(FrameworkElement element, string name)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * 2), (int)Math.Ceiling(element.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(element); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
}
