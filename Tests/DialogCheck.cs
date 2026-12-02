using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class DialogCheck
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static TextBox Input(object dialog, string field)
    {
        return (TextBox)dialog.GetType().GetField(field, Private).GetValue(dialog);
    }
    private static void Check(bool result, string label)
    {
        if (!result) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    [STAThread]
    private static int Main()
    {
        try { Run(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    private static TimerDialog MakeDialog()
    {
        return new TimerDialog(TimeSpan.FromHours(3), false, true, true, delegate { }, delegate { },
            delegate { }, PetAppearance.All[0].Character.AlertEffects[2], delegate { }, delegate { });
    }
    private static void Run()
    {
        TimeSpan duration;
        Check(TimerDialog.TryParseDuration("", "5", "", out duration) && duration == TimeSpan.FromMinutes(5), "blank hours and seconds count as zero");
        Check(TimerDialog.TryParseDuration("3", "", "", out duration) && duration == TimeSpan.FromHours(3), "blank minutes and seconds count as zero");
        Check(TimerDialog.TryParseDuration(null, "  ", "2", out duration) && duration == TimeSpan.FromSeconds(2), "null and whitespace count as zero");
        Check(!TimerDialog.TryParseDuration("", "", "", out duration), "all empty still requires positive duration");
        Check(!TimerDialog.TryParseDuration("-1", "", "", out duration) && !TimerDialog.TryParseDuration("", "60", "", out duration), "invalid ranges rejected");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var dialog = MakeDialog();
        dialog.Show();
        Check(!Descendants(dialog).OfType<TextBlock>().Any(text => text.Text == "快捷时长") &&
            !Descendants(dialog).OfType<Button>().Any(button => (string)button.Content == "3 小时"), "preset section hidden without reserving layout space");
        Input(dialog, "minutes").Text = "";
        Input(dialog, "seconds").Text = "";
        Pump(200);
        var zero = (TextBlock)Input(dialog, "minutes").Template.FindName("Zero", Input(dialog, "minutes"));
        Check(zero.Visibility == Visibility.Visible, "empty input displays zero watermark");
        Check(dialog.ActualHeight < SystemParameters.WorkArea.Height, "dialog fits work area");
        Render(dialog, "themed-settings.png");
        var advanced = (Expander)typeof(TimerDialog).GetField("advanced", Private).GetValue(dialog);
        Check(!advanced.IsExpanded && dialog.ActualWidth <= 360 && dialog.ActualHeight <= 360, "compact timer with always-visible layer selector fits 360 x 360");
        Console.WriteLine("Compact dialog: {0} x {1} DIPs", dialog.ActualWidth, dialog.ActualHeight);
        double compactHeight = dialog.ActualHeight;
        advanced.IsExpanded = true; Pump(100);
        Check(dialog.ActualHeight > compactHeight && Input(dialog, "hours").Text == "3", "expanding settings preserves entered duration");
        var effects = Descendants(dialog).OfType<ComboBox>().Last();
        Check(Descendants(dialog).OfType<ComboBox>().All(c => HasIndicator(c, false)), "timer selectors show the shared closed indicator");
        effects.IsDropDownOpen = true;
        Pump(100);
        Check(effects.IsDropDownOpen && effects.Items.Count == PetAppearance.All[0].Character.AlertEffects.Length && HasIndicator(effects, true), "themed effect picker opens and turns the indicator upward");
        effects.IsDropDownOpen = false;
        dialog.Close();

        var submit = MakeDialog();
        submit.Dispatcher.BeginInvoke(new Action(delegate
        {
            Input(submit, "hours").Text = "";
            Input(submit, "minutes").Text = "";
            Input(submit, "seconds").Text = "2";
            Descendants(submit).OfType<Button>().Single(button => (string)button.Content == "开始计时")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }), DispatcherPriority.ApplicationIdle);
        Check(submit.ShowDialog() == true && submit.Duration == TimeSpan.FromSeconds(2), "normal start button accepts blank fields");
        var invalid = MakeDialog();
        invalid.Show();
        Input(invalid, "hours").Text = "";
        Input(invalid, "minutes").Text = "";
        Input(invalid, "seconds").Text = "";
        Descendants(invalid).OfType<Button>().Single(button => (string)button.Content == "开始计时")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(100);
        var error = (TextBlock)typeof(TimerDialog).GetField("error", Private).GetValue(invalid);
        Check(error.Visibility == Visibility.Visible && invalid.IsVisible, "all-empty validation stays in dialog");
        Render(invalid, "themed-validation.png");
        invalid.Close();
        var appearance = new AppearanceDialog(PetAppearance.Find("chibi-original"), delegate { });
        appearance.Show();
        Pump(100);
        Check(Descendants(appearance).OfType<TextBlock>().Any(text => text.Text == "原始表情 · 双手捧着"), "themed appearance picker displays human-readable label");
        Check(Descendants(appearance).OfType<ComboBox>().All(c => HasIndicator(c, false)), "character, style and expression selectors share the indicator");
        Render(appearance, "themed-appearance.png");
        appearance.Close();
        app.Shutdown();
    }
    private static bool HasIndicator(ComboBox selector, bool open)
    {
        var arrow = Descendants(selector).OfType<System.Windows.Shapes.Path>().Single(p => p.Name == "Arrow");
        return arrow.IsVisible && arrow.Fill == selector.FindResource(open ? "Accent" : "DisclosureTint") &&
            (arrow.RenderTransform.Value.M22 < 0) == open;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) yield return descendant;
        }
    }
    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
    private static void Render(Window window, string name)
    {
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth * 2, (int)window.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name))) encoder.Save(file);
    }
}
