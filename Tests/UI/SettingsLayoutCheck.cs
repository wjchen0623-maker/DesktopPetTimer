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
        var layer = Named<ComboBox>(dialog, "桌宠显示位置");
        Require(layer.IsVisible && !Find(dialog).OfType<Expander>().Any() &&
            Find(dialog).OfType<Button>().Any(b => Equals(b.Content,"设为默认") && b.IsVisible),
            "All timer settings are present without an expander");
        Require(dialog.ActualWidth == 360 && dialog.ActualHeight <= 500, "Single-page timer remains compact");
        CheckLabelFits(Named<Button>(dialog, "打开日程设置"));
        var heading = Find(dialog).OfType<TextBlock>().Single(t => t.Text == "自定义时长");
        var hint = Find(dialog).OfType<TextBlock>().Single(t => t.Text.StartsWith("留空为 0") && t.Text.Contains("方向键") && t.Text.Contains("滚轮"));
        Rect h = Bounds(heading, dialog), tipBounds = Bounds(hint, dialog);
        Require(tipBounds.Left > h.Right && Math.Abs(tipBounds.Top + tipBounds.Height / 2 - h.Top - h.Height / 2) < 3 &&
            tipBounds.Right < dialog.ActualWidth - 16, "Keyboard and wheel hint is beside the heading, fully visible");
        layer.SelectedIndex = 1; Pump();
        Require(!(bool)Get(pet, "alwaysOnTop") && deadline.Equals(Get(pet, "deadline")), "Timer changes layer without touching countdown");
        Require(Named<RadioButton>(dialog, "确认后停留 立即恢复").IsChecked == true, "Legacy settings use immediate return");
        Toggle(Named<RadioButton>(dialog, "确认后停留 2 秒"));
        Require((int)Get(pet,"alertHoldSeconds") == 2 && File.ReadAllLines(prefs)[16] == "2", "Hold choice persists");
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

        Require(Named<CheckBox>(dialog, "开机自启动").IsVisible, "Login startup is available directly");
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
        Require(deadline.Equals(Get(pet, "deadline")), "Changing preferences preserves the timer");
        dialog.Close(); pet.Close();
        pet = new PetWindow(prefs); pet.Show(); dialog = Open(pet);
        Require(Named<RadioButton>(dialog, "确认后停留 2 秒").IsChecked == true, "Restart restores the hold choice");
        dialog.Close(); pet.Close();
        foreach (string legacy in new[] { "True", "False", "not-a-bool" })
        {
            File.WriteAllLines(prefs, old.Concat(new[] { legacy, "legacy-action", "True", "3" }));
            pet = new PetWindow(prefs); pet.Show(); dialog = Open(pet);
            Require(Named<CheckBox>(dialog, "开机自启动").IsVisible && (bool)Get(pet, "startupEntrance"),
                "Retired flag cannot hide settings or shift later preferences");
            Toggle(Find(dialog).OfType<CheckBox>().Single(c => Equals(c.Content,"到时播放提示音")));
            var lines = File.ReadAllLines(prefs);
            Require(lines[11] == "legacy-action" && lines[12] == "True", "Writing preferences preserves later fields");
            dialog.Close(); pet.Close();
        }
        pet = new PetWindow(prefs); pet.Show(); dialog = Open(pet);
        CheckScaledLayout(dialog);
        dialog.Close(); pet.Close();
        Require(Application.Current.Windows.Count == 0, "Dialogs and test windows clean up");
        Console.WriteLine("PASS legacy setting compatibility and field alignment");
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
        var size = new Size(dialog.Width, 680);
        host.Measure(size);
        host.Arrange(new Rect(host.DesiredSize));
        foreach (double scale in new[] { 1.0, 1.25, 1.5, 2.0 })
        {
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
            foreach (var option in Find(host).OfType<RadioButton>()) CheckLabelFits(option);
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
        Console.WriteLine("PASS Chinese button labels at 100%, 125%, 150% and 200% in single-page layout");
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
