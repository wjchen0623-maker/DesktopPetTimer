using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class TimerInputCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "timer-input-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string prefs = Path.Combine(root, "prefs.txt");
            // Existing six-line preferences must not silently restore the old three-hour default.
            string[] legacy = { "True", "False", "portrait-original", "0", "100", "False" };
            File.WriteAllLines(prefs, legacy);
            var pet = new PetWindow(prefs); pet.Show(); Pump();
            var dialog = Open(pet);
            var fields = new[] { Input(dialog, "hours"), Input(dialog, "minutes"), Input(dialog, "seconds") };
            Require(fields.All(f => f.Text == ""), "No default: all fields are empty with zero watermarks");
            fields[0].Focus();
            CheckRunner.Wheel(fields[1], 60);
            Require(fields[1].Text == "", "Wait for a complete notch");
            CheckRunner.Wheel(fields[1], 60);
            Require(fields[1].Text == "1" && fields[0].IsKeyboardFocused, "Hover changes only the target");
            CheckRunner.Wheel(fields[1], 240);
            Require(fields[1].Text == "3", "Fast wheel uses every notch");
            CheckRunner.Wheel(fields[1], -480);
            Require(fields[1].Text == "0", "Wheel respects minimum");
            CheckRunner.Wheel(fields[1], 60);
            fields[1].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
            CheckRunner.Wheel(fields[1], 60);
            Require(fields[1].Text == "0", "Partial turn cleared on leave");
            CheckRunner.Wheel(fields[1], -60);
            CheckRunner.Wheel(fields[1], 60);
            Require(fields[1].Text == "0", "Partial turn cleared on reversal");
            KeyPress(fields[0], Key.Right); Require(fields[1].IsKeyboardFocused, "Right moves from hours to minutes");
            fields[2].Text = "12";
            KeyPress(fields[1], Key.Right); Require(fields[2].IsKeyboardFocused && fields[2].SelectionLength == 2, "Right selects seconds for replacement");
            KeyPress(fields[2], Key.Right); Require(fields[2].IsKeyboardFocused, "Right boundary stays in seconds");
            KeyPress(fields[2], Key.Left); Require(fields[1].IsKeyboardFocused, "Left moves back to minutes");
            KeyPress(fields[1], Key.Left); Require(fields[0].IsKeyboardFocused, "Left moves back to hours");
            KeyPress(fields[0], Key.Left); Require(fields[0].IsKeyboardFocused, "Left boundary stays in hours");
            for (int index = 0; index < fields.Length; index++)
            {
                TextBox field = fields[index]; field.Focus(); field.Text = "";
                KeyPress(field, Key.Up); Require(field.Text == "1", "Empty field increases from zero by one");
                KeyPress(field, Key.Up); Require(field.Text == "2", "Repeated up steps by one");
                KeyPress(field, Key.Down); Require(field.Text == "1", "Down steps by one");
                field.Text = "0"; KeyPress(field, Key.Down); Require(field.Text == "0", "Lower bound is zero");
                string maximum = index == 0 ? "99" : "59";
                field.Text = maximum; KeyPress(field, Key.Up); Require(field.Text == maximum, "Upper bound does not overflow or carry");
                CheckRunner.Wheel(field, 120); Require(field.Text == maximum, "Wheel respects maximum");
                CheckRunner.Wheel(field, -120); Require(field.Text == (index == 0 ? "98" : "58"), "Reverse at maximum");
                field.Text = "xx"; KeyPress(field, Key.Up); Require(field.Text == "1", "Invalid intermediate text can be corrected by an arrow");
                field.Text = "59"; KeyPress(field, Key.Up);
                var host = (ScrollViewer)field.Template.FindName("PART_ContentHost", field);
                Require(host.VerticalOffset == 0 && host.ScrollableHeight == 0, "Arrow input does not scroll or clip the digit box");
            }
            Console.WriteLine("PASS left/right field navigation, replacement selection, one-unit steps, limits and unclipped digits");

            Fill(dialog, "4", "30", ""); Click(dialog, "设为默认");
            Require(dialog.IsVisible && !dialog.Accepted && Get(pet, "deadline") == null &&
                (TimeSpan)Get(pet, "defaultDuration") == TimeSpan.FromMinutes(270), "Saving a default neither starts a timer nor submits the dialog");
            Render(dialog, "timer-keyboard-default.png");
            dialog.Close(); dialog = Open(pet);
            Require(Input(dialog, "hours").Text == "4" && Input(dialog, "minutes").Text == "30", "Reopening loads the chosen default");
            Fill(dialog, "", "", ""); Click(dialog, "设为默认");
            Require(((TextBlock)Get(dialog, "error")).Visibility == Visibility.Visible &&
                (TimeSpan)Get(pet, "defaultDuration") == TimeSpan.FromMinutes(270), "Invalid/all-zero defaults do not overwrite a saved choice");
            Fill(dialog, "", "2", "3"); Click(dialog, "开始计时");
            object deadline = Get(pet, "deadline"); Require(deadline != null, "One-off duration starts normally");
            dialog = Open(pet);
            Require(Input(dialog, "minutes").Text == "2" && Input(dialog, "seconds").Text == "3", "Running timer opens with its own duration");
            Fill(dialog, "1", "15", ""); Click(dialog, "设为默认");
            Require(deadline.Equals(Get(pet, "deadline")), "Saving another default preserves the active deadline");
            Click(dialog, "停止计时"); pet.Close();

            pet = new PetWindow(prefs); pet.Show(); dialog = Open(pet);
            Require(Input(dialog, "hours").Text == "1" && Input(dialog, "minutes").Text == "15", "Custom default survives process/window recreation");
            Click(dialog, "清除默认");
            Require(!Find(dialog).OfType<Button>().Single(b => Equals(b.Content, "清除默认")).IsEnabled, "Clear button reflects unset default");
            dialog.Close(); pet.Close();
            pet = new PetWindow(prefs); pet.Show(); dialog = Open(pet);
            Require(new[] { "hours", "minutes", "seconds" }.All(f => Input(dialog, f).Text == ""), "Cleared default survives restart and returns to zero");
            dialog.Close(); pet.Close();
            foreach (string invalid in new[] { "-1", "360000", "invalid" })
            {
                File.WriteAllLines(prefs, legacy.Concat(new[] { invalid }));
                pet = new PetWindow(prefs);
                Require((TimeSpan)Get(pet, "defaultDuration") == TimeSpan.Zero, "Corrupt/out-of-range stored default falls back to zero");
                pet.Close();
            }
            Console.WriteLine("PASS default save/clear/restart, legacy/invalid preferences and unchanged running countdown");

            // A failed write must not falsely advertise a persisted preset.
            string blocked = Path.Combine(root, "not-a-directory"); File.WriteAllText(blocked, "test");
            pet = new PetWindow(Path.Combine(blocked, "prefs.txt")); pet.Show(); dialog = Open(pet);
            Fill(dialog, "2", "", ""); Click(dialog, "设为默认");
            Require((TimeSpan)Get(pet, "defaultDuration") == TimeSpan.Zero &&
                ((TextBlock)Get(dialog, "error")).Text.Contains("未能保存"), "Failed saving reports the error and restores the prior default");
            dialog.Close(); pet.Close(); app.Shutdown();
            Console.WriteLine("PASS failed-save feedback and preference rollback");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    static TimerDialog Open(PetWindow pet)
    {
        typeof(PetWindow).GetMethod("OpenSettings", Flags, null, Type.EmptyTypes, null).Invoke(pet, null);
        Pump(); var dialog = (TimerDialog)Get(pet, "settingsDialog");
        return dialog;
    }
    static void KeyPress(TextBox field, Key key)
    {
        var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(field), Environment.TickCount, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        field.RaiseEvent(input); Pump(); Require(input.Handled, "Duration arrows are handled before text scrolling");
    }
    static void Fill(TimerDialog dialog, string hours, string minutes, string seconds)
    { Input(dialog, "hours").Text = hours; Input(dialog, "minutes").Text = minutes; Input(dialog, "seconds").Text = seconds; }
    static TextBox Input(TimerDialog dialog, string field) { return (TextBox)Get(dialog, field); }
    static object Get(object instance, string name) { return instance.GetType().GetField(name, Flags).GetValue(instance); }
    static void Click(Window window, string label)
    { Find(window).OfType<Button>().Single(b => Equals(b.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    static IEnumerable<DependencyObject> Find(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var nested in Find(child)) yield return nested; }
    }
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    static void Pump()
    {
        var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
            new Action(delegate { frame.Continue = false; })); Dispatcher.PushFrame(frame);
    }
    static void Render(Window window, string name)
    {
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth * 2, (int)window.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name))) encoder.Save(file);
    }
}
