using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

internal static class RuntimeBench
{
    [STAThread] static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        double construction = 0, display = 0;
        for (int i = 0; i < 13; i++)
        {
            var clock = Stopwatch.StartNew();
            var dialog = new TimerDialog(TimeSpan.FromHours(3), false, true, false, delegate { }, delegate { });
            double built = clock.Elapsed.TotalMilliseconds;
            dialog.Show();
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            if (i > 0) { construction += built; display += clock.Elapsed.TotalMilliseconds; }
            dialog.Close();
        }
        Console.WriteLine("BENCH 12 warm dialogs: construct_mean_ms=" + Math.Round(construction / 12, 2) + "; visible_mean_ms=" + Math.Round(display / 12, 2));
        app.Shutdown();
    }
}
