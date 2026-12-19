using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class AnimationScheduleCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly string output = AppDomain.CurrentDomain.BaseDirectory;
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { Run(); app.Shutdown(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }

    static void Run()
    {
        string folder = Path.Combine(output, "animation-schedule"); Directory.CreateDirectory(folder);
        string prefs = Path.Combine(folder, "prefs.txt");
        string[] legacy = { "True", "False", "portrait-angry", "0", "100", "False", "0", "True" };
        File.WriteAllLines(prefs, legacy);
        var pet = new PetWindow(prefs); pet.Show(); Pump(30);
        var animator = (PetIdleAnimator)Get(pet, "idleAnimator");
        var timer = (DispatcherTimer)Get(animator, "timer");
        Require(timer.IsEnabled && InRange(timer.Interval, 10, 60), "Old preferences default to 10-60 minutes");
        Call(pet, "StartCountdown", TimeSpan.FromHours(3)); object deadline = Get(pet, "deadline");
        Call(pet, "OpenAppearance"); Pump(35);
        var dialog = (AppearanceDialog)Get(pet, "appearanceDialog");
        ((RadioButton)Get(dialog, "playbackTab")).IsChecked = true; Pump(30);
        var panel = (IdleAnimationSettingsPanel)Get(pet, "animationSettingsPanel");
        var toggle = (ToggleButton)Get(panel, "enabledToggle");
        var minimum = (TextBox)Get(panel, "minimum"); var maximum = (TextBox)Get(panel, "maximum");
        var status = (TextBlock)Get(panel, "status");
        Require(toggle.IsChecked == true && minimum.Text == "10" && maximum.Text == "60", "Visible defaults and animation switch");
        CheckRunner.Wheel(minimum, 120);
        CheckRunner.Wheel(maximum, -120);
        Require(minimum.Text == "11" && maximum.Text == "59", "Wheel adjusts both animation intervals");
        CheckRunner.Wheel(minimum, -120);
        CheckRunner.Wheel(maximum, 120);
        ((Expander)Get(panel, "actionGroup")).IsExpanded = true; Pump(30);
        var choices = (StackPanel)Get(panel, "choices");
        var angry = PetAppearance.Find("portrait-angry");
        var standing = PetAppearance.Find("portrait-original");
        Require(choices.Children.OfType<CheckBox>().Select(c => (string)c.Content).SequenceEqual(angry.IdleActions.Select(a => a.Label)) &&
            !Find(panel).OfType<Button>().Any(b => Equals(b.Content, "使用此姿势")), "Only the active pose's three actions are shown");
        var pointBox = choices.Children.OfType<CheckBox>().Single(b => Equals(b.Content, angry.IdleActions[1].Label));
        typeof(ToggleButton).GetMethod("OnClick", Flags).Invoke(pointBox, null);
        var posePicker = (ComboBox)Get(dialog, "expression");
        posePicker.SelectedItem = standing; Pump(30);
        var select = typeof(PetWindow).GetMethod("SelectIdleClip",Flags);
        Require(ReferenceEquals(Get(pet, "appearance"), standing) &&
            Equals(choices.Children.OfType<CheckBox>().Single().Content, standing.IdleActions.Single().Label) &&
            ReferenceEquals(select.Invoke(pet, null), standing.IdleActions.Single().Clip),
            "Switch to standing: the list and playback both contain only its wave");
        posePicker.SelectedItem = angry; Pump(30);
        var picks = angry.IdleActions.Select(action => choices.Children.OfType<CheckBox>().Single(b => Equals(b.Content, action.Label))).ToArray();
        Require(ReferenceEquals(Get(pet, "appearance"), angry) && picks[1].IsChecked == false &&
            deadline.Equals(Get(pet, "deadline")), "Switching to the angry pose keeps the action selection and countdown");
        typeof(ToggleButton).GetMethod("OnClick", Flags).Invoke(picks[1], null);
        Require(picks.Length == 3 && picks.All(box => box.IsChecked == true), "Legacy users start with the complete action group");
        foreach (var box in picks) typeof(ToggleButton).GetMethod("OnClick",Flags).Invoke(box,null);
        Require(select.Invoke(pet,null) == null, "An empty selection cannot auto-play");
        typeof(ToggleButton).GetMethod("OnClick",Flags).Invoke(picks[1],null);
        Require(ReferenceEquals(select.Invoke(pet,null),PetAppearance.Find("portrait-angry").IdleActions[1].Clip),
            "The scheduler only uses the selected action");
        var reopened = new PetWindow(prefs);
        Require(ReferenceEquals(select.Invoke(reopened,null),PetAppearance.Find("portrait-angry").IdleActions[1].Clip),
            "Per-action selection survives restart");
        reopened.Close();
        foreach (var box in picks.Where(box => box.IsChecked == false))
            typeof(ToggleButton).GetMethod("OnClick",Flags).Invoke(box,null);
        panel.BringIntoView(); Pump(30); Save(dialog, "animation-settings.png");
        typeof(ToggleButton).GetMethod("OnClick", Flags).Invoke(toggle, null);
        Require(!timer.IsEnabled && !animator.Enabled && toggle.IsChecked == false &&
            !((MenuItem)Get(pet, "idleItem")).IsChecked, "Settings switch disables automatic scheduler and synchronizes menu");
        minimum.Text = "15"; maximum.Text = "90"; Click(panel, "保存间隔");
        Require((int)Get(pet, "idleMinimumMinutes") == 15 && (int)Get(pet, "idleMaximumMinutes") == 90 && !timer.IsEnabled,
            "Interval can be configured while disabled without starting scheduler");
        Require(dialog.Top >= SystemParameters.WorkArea.Top && dialog.Top + dialog.ActualHeight <= SystemParameters.WorkArea.Bottom + 1,
            "Growing save/error feedback keeps settings inside the screen");
        foreach (var invalid in new[] { new[] { "", "60" }, new[] { "0", "60" }, new[] { "60", "10" }, new[] { "5", "1441" }, new[] { "x", "60" } })
        {
            minimum.Text = invalid[0]; maximum.Text = invalid[1]; Click(panel, "保存间隔");
            Require(status.Visibility == Visibility.Visible && status.Text.Contains("1–1440") &&
                (int)Get(pet, "idleMinimumMinutes") == 15 && (int)Get(pet, "idleMaximumMinutes") == 90,
                "Invalid bounds leave last saved interval intact");
        }
        minimum.Text = "20"; maximum.Text = "120"; minimum.Focus();
        foreach (Key key in new[] { Key.Right, Key.Up, Key.Down, Key.Left, Key.Enter })
        {
            var field = (TextBox)Keyboard.FocusedElement;
            var press = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(field), Environment.TickCount, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            field.RaiseEvent(press); Pump(10);
            Require(press.Handled, "Animation shortcut " + key);
            if (key == Key.Right) Require(maximum.IsKeyboardFocused && maximum.SelectionLength == 3, "Select maximum");
            if (key == Key.Up) Require(maximum.Text == "121", "Step maximum");
            if (key == Key.Left) Require(minimum.IsKeyboardFocused && maximum.Text == "120", "Back to minimum");
        }
        Require(dialog.IsVisible && deadline.Equals(Get(pet, "deadline")) &&
            (int)Get(pet, "idleMinimumMinutes") == 20, "Enter saves animation bounds without submitting countdown");
        typeof(ToggleButton).GetMethod("OnClick", Flags).Invoke(toggle, null);
        Require(timer.IsEnabled && InRange(timer.Interval, 20, 120), "Enabling samples the configured interval");
        var menu = (MenuItem)Get(pet, "idleItem"); menu.IsChecked = false; menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(toggle.IsChecked == false && !timer.IsEnabled, "Menu switch updates the open settings panel");
        Call(Get(pet, "tray"), "ShowContextMenu"); Pump(30);
        typeof(MenuItem).GetMethod("OnClick", Flags).Invoke(menu, null); Pump(30);
        ((Image)Get(pet, "sprite")).ContextMenu.IsOpen = false;
        Require(toggle.IsChecked == true && timer.IsEnabled, "Tray switch updates the same state");
        minimum.Text = maximum.Text = "1440"; Click(panel, "保存间隔");
        Require(timer.Interval == TimeSpan.FromDays(1), "Equal bounds and maximum interval are supported");
        minimum.Text = "10"; maximum.Text = "60"; Click(panel, "保存间隔");
        dialog.Close(); Pump(10);
        Require(Get(pet, "animationSettingsPanel") == null, "Closed settings release panel");
        Console.WriteLine("PASS visible toggle, editable bounds, fixed interval, validation, Enter handling and settings/menu/tray synchronization");

        // Accelerate only test timers; production delay selection above remains in minutes.
        timer.Interval = TimeSpan.FromMilliseconds(280);
        Call(pet, "CancelIdleAnimation");
        Require(timer.Interval.TotalMilliseconds == 280 && timer.IsEnabled, "Routine interaction preserves pending random deadline");
        WaitForPlayback(timer, animator, "After routine interaction");
        var previous = (PetIdleAction)Get(pet, "lastIdleAction");
        animator.Cancel();
        var waits = new HashSet<double>(); var actions = new HashSet<string>();
        for (int i = 0; i < 12; i++)
        {
            Require(InRange(timer.Interval, 10, 60), "Every new automatic wait stays in configured bounds");
            waits.Add(timer.Interval.TotalSeconds);
            timer.Interval = TimeSpan.FromMilliseconds(15);
            string round = "Random action " + (i + 1);
            WaitForPlayback(timer, animator, round);
            var selected = (PetIdleAction)Get(pet, "lastIdleAction");
            Require(angry.IdleActions.Contains(selected), round + ": action does not belong to the active pose");
            Require(selected.Id != previous.Id, round + ": repeated " + previous.Id);
            actions.Add(selected.Id); previous = selected; animator.Cancel();
        }
        Require(waits.Count > 1 && actions.Count >= 2, "Both delay and action vary across successive schedules");
        Call(pet, "PreviewIdleAction", angry.IdleActions[1]);
        WaitUntil(() => Get(pet, "actionCue") != null, "Preview caption did not appear before disabling");
        Call(pet, "SetIdleAnimationEnabled", false);
        Require(!animator.IsPlaying && !timer.IsEnabled && Get(pet, "actionCue") == null, "Disabling immediately cancels animation, caption and future timer");
        typeof(PetIdleAnimator).GetMethod("Tick", Flags).Invoke(animator, new object[] { null, EventArgs.Empty });
        Require(!animator.IsPlaying && !timer.IsEnabled, "Queued automatic tick cannot play after disabling");
        Require(animator.PlayNow(), "Explicit manual preview remains available"); animator.Cancel();
        Require(!timer.IsEnabled, "Manual preview does not re-enable automatic scheduling");
        pet.Close();
        pet = new PetWindow(prefs); pet.Show(); Pump(10);
        Require(!(bool)Get(pet, "idleAnimationEnabled") && (int)Get(pet, "idleMinimumMinutes") == 10 &&
            (int)Get(pet, "idleMaximumMinutes") == 60 && !((DispatcherTimer)Get(Get(pet, "idleAnimator"), "timer")).IsEnabled,
            "Switch and interval survive restart"); pet.Close();
        var older = new PetWindow(prefs);
        var editor = new PetWindow(prefs);
        editor.Show(); Call(editor, "OpenAppearance");
        panel = (IdleAnimationSettingsPanel)Get(editor, "animationSettingsPanel");
        ((TextBox)Get(panel, "minimum")).Text = "60"; ((TextBox)Get(panel, "maximum")).Text = "120";
        Click(panel, "保存间隔");
        Require(((TextBlock)Get(panel, "status")).Text.Contains("已保存"), "Interval save acknowledged");
        editor.Close();
        Call(older, "SetDefaultDuration", TimeSpan.FromMinutes(12));
        older.Close();
        pet = new PetWindow(prefs); pet.Show(); Call(pet, "OpenAppearance");
        panel = (IdleAnimationSettingsPanel)Get(pet, "animationSettingsPanel");
        Require(((TextBox)Get(panel, "minimum")).Text == "60" && ((TextBox)Get(panel, "maximum")).Text == "120" &&
            (TimeSpan)Get(pet, "defaultDuration") == TimeSpan.FromMinutes(12), "Stale window must preserve saved range");
        pet.Close();
        Console.WriteLine("PASS saved 60-120 minutes survives unrelated edits from older instance and restart");
        foreach (var invalid in new[] { new[] { "90", "10" }, new[] { "0", "60" }, new[] { "10", "x" }, new[] { "10", "1441" }, new[] { "20" } })
        {
            File.WriteAllLines(prefs, legacy.Take(7).Concat(new[] { "False" }).Concat(invalid));
            pet = new PetWindow(prefs);
            Require(!(bool)Get(pet, "idleAnimationEnabled") && (int)Get(pet, "idleMinimumMinutes") == 10 &&
                (int)Get(pet, "idleMaximumMinutes") == 60, "Invalid/partial stored bounds fall back together and retain disabled state"); pet.Close();
        }
        Console.WriteLine("PASS randomized scheduling, pending-delay preservation, disabled ticks, action/cue cancellation and restart/legacy compatibility");

        string blocked = Path.Combine(folder, "blocked"); File.WriteAllText(blocked, "not a directory");
        pet = new PetWindow(Path.Combine(blocked, "prefs.txt")); pet.Show(); Call(pet, "OpenAppearance"); Pump(20);
        ((RadioButton)Get(Get(pet, "appearanceDialog"), "playbackTab")).IsChecked = true; Pump(20);
        panel = (IdleAnimationSettingsPanel)Get(pet, "animationSettingsPanel");
        toggle = (ToggleButton)Get(panel, "enabledToggle");
        typeof(ToggleButton).GetMethod("OnClick", Flags).Invoke(toggle, null);
        Require(toggle.IsChecked == true && (bool)Get(pet, "idleAnimationEnabled") &&
            ((TextBlock)Get(panel, "status")).Text.Contains("未能保存"), "Failed toggle save rolls back runtime and UI state");
        ((TextBox)Get(panel, "minimum")).Text = "2"; ((TextBox)Get(panel, "maximum")).Text = "5"; Click(panel, "保存间隔");
        Require((int)Get(pet, "idleMinimumMinutes") == 10 && ((TextBlock)Get(panel, "status")).Text.Contains("未能保存"),
            "Failed interval save does not alter the active schedule");
        ((Window)Get(pet, "appearanceDialog")).Close(); pet.Close();
        Console.WriteLine("PASS failed-save feedback and rollback without modifying countdown");
    }

    // The dispatcher may deliver a background tick later than the requested interval.
    // Check the first callback, never wait for a later retry to hide a skipped action.
    static void WaitForPlayback(DispatcherTimer timer, PetIdleAnimator animator, string context)
    {
        int ticks = 0;
        EventHandler observed = delegate { ticks++; };
        timer.Tick += observed;
        try
        {
            WaitUntil(() => ticks != 0, context + ": timer callback missing");
            Require(ticks == 1, context + ": unexpected callback count " + ticks);
            Require(animator.IsPlaying && !timer.IsEnabled, context + ": callback fired without active playback");
        }
        finally { timer.Tick -= observed; }
    }

    static void WaitUntil(Func<bool> ready, string message)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready() && elapsed.ElapsedMilliseconds < 2000) Pump(5);
        Require(ready(), message + " after " + elapsed.ElapsedMilliseconds + " ms");
    }

    static bool InRange(TimeSpan time, int minimum, int maximum) { return time.TotalMinutes >= minimum && time.TotalMinutes <= maximum; }
    static object Get(object target, string field) { return target.GetType().GetField(field, Flags).GetValue(target); }
    static void Call(object target, string name, params object[] args) { target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, a => a.GetType()), null).Invoke(target, args); }
    static void Click(DependencyObject root, string content) { Find(root).OfType<Button>().Single(b => Equals(b.Content, content)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(5); }
    static IEnumerable<DependencyObject> Find(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var nested in Find(child)) yield return nested; }
    }
    static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    static void Pump(int ms)
    {
        var time = Stopwatch.StartNew();
        do { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(delegate { frame.Continue = false; })); Dispatcher.PushFrame(frame); Thread.Sleep(5); } while (time.ElapsedMilliseconds < ms);
    }
    static void Save(Window window, string name)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * 2), (int)Math.Ceiling(window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
}
