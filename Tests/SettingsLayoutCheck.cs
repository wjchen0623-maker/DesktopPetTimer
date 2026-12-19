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
        Require(dialog.ActualWidth == 360 && dialog.ActualHeight <= 410, "Compact main view remains small");
        CheckLabelFits(Named<Button>(dialog, "打开日程设置"));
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
        var roomButton = Find(dialog).OfType<Button>().Single(b => Equals(b.Content, "角色小屋"));
        Require(roomButton.IsVisible && Bounds(layer,dialog).Right <= Bounds(roomButton,dialog).Left, "Room shortcut next to layer picker stays visible");
        Click(roomButton);
        var room = (AppearanceDialog)Get(pet, "appearanceDialog");
        var done = Find(room).OfType<Button>().Single(b => Equals(b.Content, "完成"));
        var slider = Named<Slider>(room, "人物大小百分比");
        var page = Find(room).OfType<ScrollViewer>().Single(v => v.Content is StackPanel && ((StackPanel)v.Content).Children.Contains((UIElement)Get(room,"looks")));
        if (room.ActualHeight < 550) { page.ScrollToBottom(); Pump(); }
        else Require(page.ScrollableHeight < 1, "Default room fits without scrolling");
        Require(slider.IsVisible && Bounds(slider, room).Bottom <= Bounds(done, room).Top + 1,
            "Entire scale slider is reachable above the footer");
        Save(room, "room-looks.png");
        Toggle((RadioButton)Get(room, "playbackTab"));
        var animation = (IdleAnimationSettingsPanel)Get(pet, "animationSettingsPanel");
        Require(!slider.IsVisible && animation.IsVisible && deadline.Equals(Get(pet, "deadline")), "Room tab changes keep the countdown");
        Save(room, "room-actions.png");
        ((Expander)Get(animation,"actionGroup")).IsExpanded = true;
        Pump();
        Require(Bounds(done,room).Bottom <= room.ActualHeight && done.IsVisible, "Done remains available after expanding actions");
        Click(done);
        Require(Get(pet, "animationSettingsPanel") == null && dialog.IsVisible, "Room lifetime is independent of timer");
        CheckShortScreens();

        // A real WPF popup resolves the implicit ToolTip theme through its owner.
        var tip = new ToolTip { Content = hint.ToolTip, PlacementTarget = hint, StaysOpen = true };
        hint.ToolTip = tip; tip.IsOpen = true; Pump(); tip.ApplyTemplate();
        Require(tip.Template.FindName("PetTip", tip) != null && ((SolidColorBrush)tip.BorderBrush).Color == Color.FromRgb(218, 82, 116),
            "Tooltip popup uses the pet theme instead of the system template");
        Save(tip, "settings-tooltip.png"); tip.IsOpen = false;

        Click(expand); Require(advanced.IsExpanded && !defaults.IsChecked.Value, "Manual expansion leaves default unchanged");
        Require(Named<CheckBox>(dialog, "开机自启动").IsVisible, "Login startup is available in global settings");
        Require(expand.Content.ToString().Contains("收起"), "Expand button describes its next action");
        var effectTitle = Find(dialog).OfType<TextBlock>().Single(t => t.Text == "到时特效");
        var sound = Find(dialog).OfType<CheckBox>().Single(c => Equals(c.Content, "到时播放提示音"));
        var startup = Named<CheckBox>(dialog, "开机自启动");
        Require(Bounds(effectTitle, dialog).Bottom < Bounds(sound, dialog).Top &&
            Bounds(sound, dialog).Right <= Bounds(startup, dialog).Left &&
            Math.Abs(Bounds(sound, dialog).Top - Bounds(startup, dialog).Top) < 2,
            "Global toggles share a row below the role effect");
        Require(dialog.ActualHeight <= 550 && !Find(dialog).OfType<Slider>().Any() &&
            Get(pet,"animationSettingsPanel") == null, "Timer stays compact without constructing room controls");
        Toggle(sound);
        Require((bool)Get(pet, "playSound") && File.ReadAllLines(prefs)[1] == "True", "Inline sound toggle persists");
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
        Require(((Expander)Get(dialog, "advanced")).IsExpanded && defaults.IsChecked == false, "Choosing collapsed default leaves current expanded pane open");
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
        CheckScaledLayout(dialog);
        dialog.Close(); pet.Close();
        Require(Application.Current.Windows.Count == 0, "Dialogs and test windows clean up");
        Console.WriteLine("PASS old/invalid preference compatibility and failed-write rollback");
    }
    static void CheckShortScreens()
    {
        foreach (int height in new[] { 360, 480, 600, 720 })
        {
            var work = new Rect(-960, 40, 960, height);
            var anchor = new PetChatAnchor { WorkArea = work, Head = new Point(-80, work.Bottom - 70),
                Body = new Rect(-130, work.Bottom - 130, 120, 120) };
            var room = new AppearanceDialog(PetAppearance.Find("portrait-angry"), delegate { });
            room.AddScaleSettings(100, delegate { }, false, delegate { });
            PetDialogPlacement.Place(room, anchor);
            Require(room.Top >= work.Top && room.Top + Math.Min(room.MaxHeight,room.Height) <= work.Bottom &&
                room.Left >= work.Left && room.Left + room.MaxWidth <= work.Right, "First placement on a short secondary screen");
            room.Show();
            Pump();
            var slider = Named<Slider>(room, "人物大小百分比");
            slider.BringIntoView();
            Pump();
            var done = Find(room).OfType<Button>().Single(b => Equals(b.Content, "完成"));
            Require(room.ActualHeight <= work.Height && Bounds(done,room).Bottom <= room.ActualHeight && done.IsVisible &&
                Bounds(slider,room).Bottom <= Bounds(done,room).Top + 1,
                "Room footer fits at " + height + " DIP");
            room.Close();
        }
        Console.WriteLine("PASS short work areas, negative monitor origin, fixed footer and tab navigation");
    }
    static void CheckLabelFits(ButtonBase button)
    {
        var frame = (Border)button.Template.FindName("Frame", button);
        var label = new TextBlock { Text = (string)button.Content, FontFamily = button.FontFamily,
            FontSize = button.FontSize, FontWeight = button.FontWeight };
        var dpi = VisualTreeHelper.GetDpi(button);
        VisualTreeHelper.SetRootDpi(label, dpi);
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size needed = label.DesiredSize;
        var pad = frame.Padding; var edge = frame.BorderThickness;
        double width = frame.ActualWidth - pad.Left - pad.Right - edge.Left - edge.Right;
        double height = frame.ActualHeight - pad.Top - pad.Bottom - edge.Top - edge.Bottom;
        Require(width + .01 >= needed.Width && height + .01 >= needed.Height,
            string.Format("{0} at {1:P0}: label needs {2:F1} x {3:F1} DIP, available {4:F1} x {5:F1}",
                label.Text, dpi.DpiScaleY, needed.Width, needed.Height, width, height));
    }

    static void CheckScaledLayout(TimerDialog dialog)
    {
        // Lay out the actual form on independent WPF visual roots without changing the user's display.
        var form = (FrameworkElement)dialog.Content;
        dialog.Content = null;
        var host = new ContentControl { Content = form, FontFamily = dialog.FontFamily, FontSize = dialog.FontSize,
            Foreground = dialog.Foreground, Resources = dialog.Resources, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var advanced = (Expander)Get(dialog, "advanced");
        var size = new Size(dialog.Width, 680);
        host.Measure(size);
        host.Arrange(new Rect(host.DesiredSize));
        foreach (double scale in new[] { 1.0, 1.25, 1.5, 2.0 })
        {
            foreach (bool expanded in new[] { false, true })
            {
                advanced.IsExpanded = expanded;
                host.UpdateLayout();
                VisualTreeHelper.SetRootDpi(host, new DpiScale(scale, scale));
                host.InvalidateMeasure();
                host.Measure(size);
                host.Arrange(new Rect(0, 0, dialog.Width, host.DesiredSize.Height));
                host.UpdateLayout();
                var open = Named<Button>(host, "打开日程设置");
                Require(VisualTreeHelper.GetDpi(open).DpiScaleY == scale,
                    string.Format("Expected {0:P0} on the real button, got {1:P0}", scale, VisualTreeHelper.GetDpi(open).DpiScaleY));
                foreach (var button in Find(host).OfType<Button>().Where(b => b.Content is string && b.ActualWidth > 0))
                    CheckLabelFits(button);
                CheckLabelFits(Named<ToggleButton>(host, "默认展开更多设置"));
            }
        }
        var reminder = Named<Button>(host, "打开日程设置");
        double previousHeight = reminder.ActualHeight;
        reminder.FontSize = 20;
        var summary = ((DockPanel)reminder.Parent).Children.OfType<TextBlock>().Single();
        summary.Text = "明天下午三点讨论下周的实验安排，请提前准备实验材料和记录表格。";
        host.UpdateLayout();
        CheckLabelFits(reminder);
        Require(reminder.ActualHeight > previousHeight && Bounds(summary, host).Right <= Bounds(reminder, host).Left &&
            summary.ActualHeight > 2 * summary.FontSize, "Larger text grows the button and a long reminder wraps beside it");
        Console.WriteLine("PASS Chinese button labels at 100%, 125%, 150% and 200% in compact and expanded layouts");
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
