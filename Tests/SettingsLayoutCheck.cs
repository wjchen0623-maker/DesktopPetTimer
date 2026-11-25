using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class SettingsLayoutCheck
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
        string folder = Path.Combine(output, "settings-layout"); Directory.CreateDirectory(folder);
        string prefs = Path.Combine(folder, "prefs.txt");
        string[] old = { "True", "False", "portrait-angry", "1", "100", "True", "0", "False", "10", "60" };
        File.WriteAllLines(prefs, old);
        var pet = new PetWindow(prefs); pet.Show();
        Call(pet, "StartCountdown", TimeSpan.FromHours(3)); object deadline = Get(pet, "deadline");
        var dialog = Open(pet);
        var advanced = (Expander)Get(dialog, "advanced");
        var expand = Named<Button>(dialog, "展开或收起更多设置");
        var defaults = Named<ToggleButton>(dialog, "默认展开更多设置");
        var layer = Named<ComboBox>(dialog, "桌宠显示位置");
        Require(!advanced.IsExpanded && !defaults.IsChecked.Value && layer.IsVisible, "Legacy prefs collapse extras and keep display layer visible");
        Require(dialog.ActualWidth == 360 && dialog.ActualHeight <= 360, "Compact main view remains small");
        var heading = Find(dialog).OfType<TextBlock>().Single(t => t.Text == "自定义时长");
        var hint = Find(dialog).OfType<TextBlock>().Single(t => t.Text == "留空为 0 · 方向键可调整");
        Rect h = Bounds(heading, dialog), tipBounds = Bounds(hint, dialog);
        Require(tipBounds.Left > h.Right && Math.Abs(tipBounds.Top + tipBounds.Height / 2 - h.Top - h.Height / 2) < 3 &&
            tipBounds.Right < dialog.ActualWidth - 16, "Keyboard hint is beside the heading, fully visible");
        Require(Bounds(layer, dialog).Bottom < Bounds(expand, dialog).Top && Bounds(expand, dialog).Right < Bounds(defaults, dialog).Left,
            "Layer picker is above distinct expand and default buttons");
        layer.SelectedIndex = 1; Pump();
        Require(!(bool)Get(pet, "alwaysOnTop") && deadline.Equals(Get(pet, "deadline")), "Collapsed view changes layer without touching countdown");
        Save(dialog, "settings-main.png");

        // A real WPF popup resolves the implicit ToolTip theme through its owner.
        var tip = new ToolTip { Content = hint.ToolTip, PlacementTarget = hint, StaysOpen = true };
        hint.ToolTip = tip; tip.IsOpen = true; Pump(); tip.ApplyTemplate();
        Require(tip.Template.FindName("PetTip", tip) != null && ((SolidColorBrush)tip.BorderBrush).Color == Color.FromRgb(218, 82, 116),
            "Tooltip popup uses the pet theme instead of the system template");
        Save(tip, "settings-tooltip.png"); tip.IsOpen = false;

        Click(expand); Require(advanced.IsExpanded && !defaults.IsChecked.Value, "Manual expansion leaves default unchanged");
        Require(expand.Content.ToString().Contains("收起"), "Expand button describes its next action");
        Save(dialog, "settings-expanded.png");
        Click(expand); Toggle(defaults);
        Require(!advanced.IsExpanded && defaults.IsChecked == true && (bool)Get(pet, "settingsExpandedByDefault"),
            "Default toggle saves expanded mode without expanding this window");
        Require(File.ReadAllLines(prefs)[10] == "True" && deadline.Equals(Get(pet, "deadline")), "Preference persists and timer remains unchanged");
        dialog.Close(); dialog = Open(pet);
        Require(((Expander)Get(dialog, "advanced")).IsExpanded, "Next open honors expanded default");
        dialog.Close(); pet.Close();

        pet = new PetWindow(prefs); pet.Show(); dialog = Open(pet);
        Require(((Expander)Get(dialog, "advanced")).IsExpanded && !(bool)Get(pet, "alwaysOnTop"), "Default and layer survive recreation");
        defaults = Named<ToggleButton>(dialog, "默认展开更多设置"); Toggle(defaults);
        Require(((Expander)Get(dialog, "advanced")).IsExpanded && defaults.Content.ToString() == "默认收起",
            "Choosing collapsed default leaves current expanded pane open");
        dialog.Close(); pet.Close();
        pet = new PetWindow(prefs); pet.Show(); dialog = Open(pet);
        Require(!((Expander)Get(dialog, "advanced")).IsExpanded, "Collapsed default survives recreation");
        dialog.Close(); pet.Close();
        Console.WriteLine("PASS compact layout, inline hint, persistent layer picker, themed tooltip, independent buttons and restart persistence");

        foreach (string invalid in new[] { "", "not-a-bool" })
        {
            File.WriteAllLines(prefs, old.Concat(new[] { invalid })); pet = new PetWindow(prefs);
            Require(!(bool)Get(pet, "settingsExpandedByDefault"), "Invalid stored default safely collapses"); pet.Close();
        }
        string blocked = Path.Combine(folder, "blocked"); File.WriteAllText(blocked, "not a directory");
        pet = new PetWindow(Path.Combine(blocked, "prefs.txt")); pet.Show(); dialog = Open(pet);
        defaults = Named<ToggleButton>(dialog, "默认展开更多设置"); Toggle(defaults);
        Require(defaults.IsChecked == false && !(bool)Get(pet, "settingsExpandedByDefault") &&
            ((TextBlock)Get(dialog, "error")).Text.Contains("未能保存"), "Failed save rolls back both preference and button with feedback");
        dialog.Close(); pet.Close();
        Require(Application.Current.Windows.Count == 0, "Dialogs and test windows clean up");
        Console.WriteLine("PASS old/invalid preference compatibility and failed-write rollback");
    }
    static Rect Bounds(FrameworkElement child, Visual parent) { return child.TransformToAncestor(parent).TransformBounds(new Rect(0, 0, child.ActualWidth, child.ActualHeight)); }
    static T Named<T>(DependencyObject root, string name) where T : DependencyObject
    { return Find(root).OfType<T>().Single(x => AutomationProperties.GetName(x) == name); }
    static object Get(object target, string name) { return target.GetType().GetField(name, Flags).GetValue(target); }
    static void Call(object target, string name, params object[] args)
    { target.GetType().GetMethod(name, Flags, null, Array.ConvertAll(args, x => x.GetType()), null).Invoke(target, args); }
    static TimerDialog Open(PetWindow pet) { Call(pet, "OpenSettings"); Pump(); return (TimerDialog)Get(pet, "settingsDialog"); }
    static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    static void Toggle(ToggleButton button) { typeof(ToggleButton).GetMethod("OnClick", Flags).Invoke(button, null); Pump(); }
    static void Require(bool value, string text) { if (!value) throw new InvalidOperationException(text); }
    static IEnumerable<DependencyObject> Find(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var nested in Find(child)) yield return nested; }
    }
    static void Pump()
    {
        var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
        timer.Tick += delegate { timer.Stop(); frame.Continue = false; }; timer.Start(); Dispatcher.PushFrame(frame);
    }
    static void Save(FrameworkElement element, string name)
    {
        element.UpdateLayout();
        var image = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * 2), (int)Math.Ceiling(element.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        image.Render(element); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using (var file = File.Create(Path.Combine(output, name))) encoder.Save(file);
    }
}
