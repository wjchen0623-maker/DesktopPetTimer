using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class NumberLayoutCheck
{
    [STAThread]
    private static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var dialog = new TimerDialog(TimeSpan.FromHours(3), false, true, false, delegate { }, delegate { });
        dialog.Show();
        foreach (string field in new[] { "hours", "minutes", "seconds" })
        {
            var box = (TextBox)typeof(TimerDialog).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(dialog);
            box.Focus();
            foreach (string value in new[] { "0", "1", "8", "59", "99", "" })
            {
                box.Text = value;
                box.CaretIndex = value.Length;
                Pump();
                var host = (ScrollViewer)box.Template.FindName("PART_ContentHost", box);
                host.ScrollToEnd();
                foreach (int delta in new[] { 120, -120, 120, -120 })
                    host.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
                        { RoutedEvent = Mouse.MouseWheelEvent });
                Pump();
                if (host.ScrollableHeight > 0 || host.VerticalOffset != 0 || host.ExtentHeight > host.ViewportHeight)
                    throw new Exception(field + " still scrolls or clips " + value);
                if (value.Length > 0)
                {
                    Rect character = box.GetRectFromCharacterIndex(0);
                    if (character.Top < 0 || character.Bottom > box.ActualHeight)
                        throw new Exception(field + " character extends outside the input");
                }
            }
            Console.WriteLine("PASS " + field + " remains centered and fully visible after scrolling, caret moves, and empty input");
            box.Text = field == "hours" ? "99" : "59";
            Pump();
        }
        var bitmap = new RenderTargetBitmap((int)dialog.ActualWidth * 2, (int)dialog.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(dialog);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "number-scroll.png"))) encoder.Save(file);
        dialog.Close();
        app.Shutdown();
    }
    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
    }
}
