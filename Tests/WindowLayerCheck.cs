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

internal static class WindowLayerCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static string stage;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            CheckOpening();
            CheckActionCue();
            CheckAgentCue();
            foreach (bool top in new[] { false, true })
                foreach (string kind in new[] { "timer", "appearance", "bubble", "full", "chat-settings", "nested-chat-settings" }) Run(kind, top);
            app.Shutdown(); return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static void CheckOpening()
    {
        stage = "Proactive chat";
        var pet = new PetWindow(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "opening-prefs.txt"));
        pet.Show();
        Call(pet, "SetLayer", false);
        Call(pet, "EnsureChatController");
        var controller = (ChatController)Get(pet, "chat");
        Call(controller, "EnsureBubble");
        var bubble = (ChatBubbleWindow)Get(controller, "bubble");
        var cover = new Window { Title = "Opening cover", Width = 560, Height = 400, ShowInTaskbar = false };
        cover.Show();
        OwnedWindowLayers.ActivateOwned(cover);
        var foreground = GetForegroundWindow();
        const string message = "今天过得怎么样？";
        typeof(ChatController).GetField("opening", Flags).SetValue(controller, message);
        bubble.DisplayOpening(message, delegate { });
        OwnedWindowLayers.SyncChildren(pet, false);
        CheckGroup(pet, cover, false);
        Require(GetForegroundWindow() == foreground && !bubble.IsActive, "Do not interrupt on arrival");
        var body = (TextBox)Get(bubble, "reply");
        for (int i = 0; i < 2; ++i)
        {
            if (i == 0)
            {
                var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = Mouse.PreviewMouseDownEvent };
                body.RaiseEvent(press);
                Require(!press.Handled, "Click must reach text and buttons");
            }
            else Call(pet, "OpenSettings", true);
            CheckRunner.Until(() => Above(bubble, cover), "Click did not bring the opening forward, pass " + i);
            Require(!Above(pet, cover) && !NativeTop(bubble) && !NativeTop(pet), "Only the bubble comes forward");
            Require(Get(pet, "settingsDialog") == null && (string)Get(controller, "opening") == message,
                "Recovering an opening must not dismiss or accept it");
            OwnedWindowLayers.ActivateOwned(cover);
            CheckRunner.Until(() => Above(cover, bubble), "Another app must be able to cover the opening");
            Require(bubble.IsVisible && body.Text == message, "Opening survives switching away");
        }
        Call(controller, "Dismiss");
        Require(!bubble.IsVisible, "Snooze still closes the opening");
        pet.Close(); cover.Close();
        Console.WriteLine("PASS passive arrival, click to foreground, cover again, recover via pet and snooze");
    }
    static void CheckActionCue()
    {
        var pet = new PetWindow(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cue-prefs.txt"));
        pet.Show();
        Call(pet, "SetLayer", false);
        var cover = new Window { Title = "Action cover", ShowInTaskbar = false };
        cover.Show(); cover.Activate(); Pump(60);
        var foreground = GetForegroundWindow();
        foreach (string caption in new[] { "你怎么还在摸鱼？", "快点打起精神啊！" })
        {
            stage = caption;
            Call(pet, "ShowIdleFrame", new PetAnimationFrame { IsRest = true, Caption = caption, Anger = true });
            var cue = (PetActionCueWindow)Get(pet, "actionCue");
            Require(cue.IsVisible && cue.HasCaption && cue.HasAnger, "Cue visible");
            CheckGroup(pet, cover, false);
            Require(SetWindowPos(Handle(cue), IntPtr.Zero, 0, 0, 0, 0, 0x213), "Simulate late HWND_TOP request");
            CheckGroup(pet, cover, false);
            Pump(100); CheckGroup(pet, cover, false);
            Call(pet, "SetLayer", true); Pump(50); CheckGroup(pet, cover, true);
            Call(pet, "SetLayer", false); Pump(50); CheckGroup(pet, cover, false);
            Require(GetForegroundWindow() == foreground, "Cue preserves foreground");
            Call(pet, "RestoreIdlePose");
        }
        pet.Close(); cover.Close(); Pump(30);
        Console.WriteLine("PASS passive action captions and anger marks follow native pet order");
    }
    static void CheckAgentCue()
    {
        stage = "Agent reminder layer";
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "agent-layers");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "prefs.txt");
        var pet = new PetWindow(path);
        pet.Show();
        Call(pet, "SetLayer", false);
        var cover = new Window { Title = "Agent cover", ShowInTaskbar = false, WindowState = WindowState.Maximized };
        cover.Show();
        cover.Activate();
        CheckRunner.Until(() => cover.IsVisible && pet.IsLoaded, "Cover not visible");
        var toggle = (MenuItem)Get(pet, "agentRaiseToggle");
        var working = new AgentSignal("Codex", "job", AgentPhase.Working);
        var permission = new AgentSignal("Codex", "job", AgentPhase.Permission);
        Require(!toggle.IsChecked, "Opt-in default");
        Call(pet, "QueueAgentCue", working, true);
        CheckRunner.Until(() => Get(pet, "agentCue") != null, "Default cue missing");
        CheckGroup(pet, cover, false);
        Call(pet, "ClearAgentCue");
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(toggle.IsChecked && !(bool)Get(pet, "alwaysOnTop"), "Temporary switch separate from pin");
        pet.Close();
        pet = new PetWindow(path);
        pet.Show();
        CheckRunner.Until(() => pet.IsLoaded, "Pet did not restart");
        Require(((MenuItem)Get(pet, "agentRaiseToggle")).IsChecked && !pet.Topmost, "Independent switch persisted");
        cover.Activate();
        IntPtr foreground = GetForegroundWindow();
        Call(pet, "QueueAgentCue", working, false);
        CheckRunner.Until(() => Get(pet, "agentCue") != null && NativeTop(pet), "Agent did not raise");
        CheckGroup(pet, cover, true);
        Require(GetForegroundWindow() == foreground && !(bool)Get(pet, "alwaysOnTop"), "Focus and user layer preserved");
        var originalCue = Get(pet, "agentCue");
        Call(pet, "QueueAgentCue", new AgentSignal("Codex", "job", AgentPhase.Finished), false);
        CheckRunner.Until(() => Get(pet, "agentPending") == null, "Next status not shown");
        Require(Get(pet, "agentCue") == originalCue && NativeTop(pet), "No layer drop on consecutive events");
        CheckRunner.Until(() => Get(pet, "agentCue") == null && !NativeTop(pet), "Auto-restore failed", 5500);
        CheckGroup(pet, cover, false);
        Require(GetForegroundWindow() == foreground, "Restore preserves foreground");
        Call(pet, "QueueAgentCue", permission, false);
        CheckRunner.Until(() => Get(pet, "agentCue") != null, "Permission cue missing");
        CheckGroup(pet, cover, true);
        Call(pet, "PreviewEffect");
        Require(Get(pet, "agentCue") == null && NativeTop(pet), "Timer owns the layer after preemption");
        Call(pet, "StopAlert");
        CheckGroup(pet, cover, false);
        Call(pet, "QueueAgentCue", working, true);
        CheckGroup(pet, cover, true);
        Call(pet, "SetLayer", true);
        Call(pet, "ClearAgentCue");
        CheckGroup(pet, cover, true);
        Call(pet, "SetLayer", false);
        Call(pet, "QueueAgentCue", permission, true);
        Call(pet, "ClearAgentCue");
        CheckGroup(pet, cover, false);
        toggle = (MenuItem)Get(pet, "agentRaiseToggle");
        toggle.IsChecked = false;
        toggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Call(pet, "QueueAgentCue", working, true);
        CheckGroup(pet, cover, false);
        Require(!File.Exists(Path.Combine(folder, "AgentRaise.enabled")), "Disabled state saved");
        pet.Close(); cover.Close();
        Console.WriteLine("PASS Agent pet and cue above cover, focus, dismissal, alert takeover, manual pin and restart");
    }
    static void Run(string kind, bool top)
    {
        stage = kind + "/" + top + ": open";
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layers-" + kind + "-" + top);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "prefs.txt");
        File.WriteAllLines(path, new[] { top.ToString(), "False", "portrait-original", "1", "100", "False", "0", "False" });
        var pet = new PetWindow(path); pet.Show(); Pump(60);
        Call(pet, "StartCountdown", TimeSpan.FromHours(4));
        Window dialog;
        if (kind == "timer" || kind == "appearance")
        {
            Call(pet, "OpenSettings"); dialog = (Window)Get(pet, "settingsDialog");
            if (kind == "appearance")
            {
                Call(pet, "OpenAppearance");
                dialog = (Window)Get(pet, "appearanceDialog");
            }
        }
        else
        {
            Call(pet, "OpenChat", false);
            var controller = Get(pet, "chat");
            if (kind == "full" || kind == "nested-chat-settings") Call(controller, "SwitchToFull");
            if (kind.EndsWith("chat-settings")) Call(controller, "OpenSettings");
            dialog = (Window)Get(controller, kind.EndsWith("chat-settings") ? "settings" : kind);
        }
        string field = kind == "timer" ? "hours" : kind.EndsWith("chat-settings") ? "persona" : "input";
        string text = kind == "timer" ? "3" : "层级回归测试：保留尚未提交的编辑内容。";
        if (kind != "appearance") ((TextBox)Get(dialog, field)).Text = text;
        Pump(60);
        var cover = new Window { Title = "Window layer regression cover", Width = 700, Height = 500,
            ShowInTaskbar = false, Background = Brushes.SlateGray };
        cover.Show(); cover.Activate(); Pump(60);
        // Explicit layer changes must include the entire owned tree, including a
        // sibling appearance window or a second-level model-settings window.
        stage = kind + "/" + top + ": toggle away";
        Call(pet, "SetLayer", !top); Pump(40); CheckGroup(pet, cover, !top);
        stage = kind + "/" + top + ": toggle back";
        Call(pet, "SetLayer", top); Pump(40); CheckGroup(pet, cover, top);
        IntPtr foreground = GetForegroundWindow();
        for (int round = 0; round < 2; round++)
        {
            stage = kind + "/" + top + ": expiry " + round;
            if (kind == "timer" && round == 0)
            { Call(pet, "StartCountdown", TimeSpan.FromSeconds(2)); CheckRunner.Until(() => (bool)Get(pet, "alerting"), "Countdown did not expire", 4000); }
            else
            {
                // Exercise the same deadline path for a multi-hour countdown.
                Call(pet, "StartCountdown", TimeSpan.FromHours(4));
                typeof(PetWindow).GetField("deadline", Flags).SetValue(pet, DateTimeOffset.UtcNow.AddSeconds(-1));
                Call(pet, "UpdateCountdown"); Pump(70);
            }
            Require((bool)Get(pet, "alerting"), "Timer expired");
            CheckGroup(pet, cover, true);
            Require(GetForegroundWindow() == foreground, "Alert does not steal focus");
            stage = kind + "/" + top + ": acknowledge " + round;
            Acknowledge(pet); Pump(250);
            Require(!(bool)Get(pet, "alerting") && Get(pet, "effectsWindow") == null, "Acknowledgement consumes click and stops effects");
            CheckGroup(pet, cover, top);
            Require(dialog.IsVisible && IsWindowVisible(Handle(dialog)), "Existing dialog restored visibly");
            Require(GetForegroundWindow() == foreground, "Restored dialog does not steal focus");
            if (kind != "appearance") Require(((TextBox)Get(dialog, field)).Text == text, "Unsubmitted edits survive the alert");
        }
        stage = kind + "/" + top + ": preview";
        Call(pet, "PreviewEffect"); Pump(70); CheckGroup(pet, cover, true);
        stage = kind + "/" + top + ": dismiss preview";
        Acknowledge(pet); Pump(250); CheckGroup(pet, cover, top);
        Require(!(bool)Get(pet, "previewing") && GetForegroundWindow() == foreground, "Preview acknowledgement also restores layer without activation");
        Console.WriteLine("PASS {0}, {1}: real/native layer order, repeated expiry, preview, nested windows, focus and draft preservation", kind, top ? "top" : "bottom");
        pet.Close(); cover.Close(); Pump(30);
    }
    static void Acknowledge(PetWindow pet)
    {
        var sprite = (Image)Get(pet, "sprite");
        sprite.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        sprite.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
    }
    static void CheckGroup(Window window, Window cover, bool raised)
    {
        Require(window.Topmost == raised && NativeTop(window) == raised, window.Title + " managed/native topmost follows pet");
        if (IsWindowVisible(Handle(window)))
        {
            Require(Above(window, cover) == raised, window.Title + " actually follows pet relative to another application");
            if (window.Owner != null) Require(Above(window, window.Owner), window.Title + " stays above its own parent");
        }
        foreach (Window child in window.OwnedWindows) CheckGroup(child, cover, raised);
    }
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(stage + ": " + message); }
    static bool NativeTop(Window window) { return (GetWindowLong(Handle(window), -20) & 8) != 0; }
    static bool Above(Window candidate, Window reference)
    {
        for (IntPtr cursor = GetWindow(Handle(reference), 3); cursor != IntPtr.Zero; cursor = GetWindow(cursor, 3))
            if (cursor == Handle(candidate)) return true;
        return false;
    }
    static IntPtr Handle(Window window) { return new WindowInteropHelper(window).Handle; }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static void Call(object target, string name, params object[] args)
    { target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static void Pump(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        do { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(delegate { frame.Continue = false; })); Dispatcher.PushFrame(frame); Thread.Sleep(5); } while (clock.ElapsedMilliseconds < milliseconds);
    }
}
