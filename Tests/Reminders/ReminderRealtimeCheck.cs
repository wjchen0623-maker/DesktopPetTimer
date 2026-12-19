using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

// Explicit ProbeSource: cross two actual minute boundaries, without changing the PC clock.
internal static class ReminderRealtimeCheck
{
    private static readonly string Folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "realtime");
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr reason, IntPtr data);

    private static void Main(string[] args)
    {
        if (args.Length != 0) { RunWindow(int.Parse(args[0])); return; }
        if (Directory.Exists(Folder)) throw new InvalidOperationException("Use a fresh test directory");
        Directory.CreateDirectory(Folder);
        Start(1);
        var saved = new ReminderStore(Folder).Load();
        Require(saved.Count == 2 && saved.Single(e => e.Title == "在线").Muted, "online response persisted before exit");
        var offline = saved.Single(e => e.Title == "离线");
        TimeSpan remaining = offline.LocalRemindAt - DateTime.Now;
        Require(remaining > TimeSpan.Zero && remaining < TimeSpan.FromMinutes(2) && !offline.Muted &&
            offline.LastFiredUtcTicks == 0 && !offline.PendingCard.HasValue, "process exited before offline deadline");
        Thread.Sleep(remaining + TimeSpan.FromSeconds(1));
        Start(2);
        Start(3);
        Console.WriteLine("PASS real elapsed deadlines, offline catch-up and acknowledged restart");
    }

    private static void Start(int phase)
    {
        var info = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--isolated-desktop " + phase)
            { UseShellExecute = false, CreateNoWindow = true };
        using (var child = Process.Start(info))
            Require(child.WaitForExit(120000) && child.ExitCode == 0, "fresh process " + phase);
    }

    private static void RunWindow(int phase)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var pet = new PetWindow(Path.Combine(Folder, "prefs.txt")) { ShowActivated = false };
        pet.Show();
        try
        {
            var timer = (DispatcherTimer)typeof(PetWindow).GetField("reminderTimer", Private).GetValue(pet);
            Require(timer.IsEnabled && timer.Interval == TimeSpan.FromSeconds(10), "production polling interval");
            if (phase == 1)
            {
                DateTime future = DateTime.Now.AddSeconds(12);
                DateTime due = future.AddTicks(-(future.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(1);
                Add(pet, "在线", due);
                Add(pet, "离线", due.AddMinutes(1));
                Require(Shown(pet) == null, "no early bubble");
                int ticks = 0;
                timer.Tick += delegate { ticks++; };
                CheckRunner.Until(() => Shown(pet) != null, "online reminder missed", 90000);
                TimeSpan delay = DateTime.Now - due;
                Console.WriteLine("Online delay {0:F2} s, {1} ticks", delay.TotalSeconds, ticks);
                Require(ticks >= 1 && delay >= TimeSpan.Zero && delay < TimeSpan.FromSeconds(15), "on-time polling");
                Acknowledge(pet, "在线");
            }
            else if (phase == 2)
            {
                CheckRunner.Until(() => Shown(pet) != null, "no startup catch-up");
                Require(Shown(pet).Event.LocalRemindAt <= DateTime.Now, "offline deadline elapsed");
                Acknowledge(pet, "离线");
                // No graceful window close. The next process must see the already committed response.
                Environment.Exit(0);
            }
            else
            {
                var saved = new ReminderStore(Folder).Load();
                Require(saved.Count == 2 && saved.All(e => e.Muted && !e.PendingCard.HasValue), "durable after abrupt exit");
                var handle = new WindowInteropHelper(pet).Handle;
                foreach (int code in new[] { 18, 7, 6, 0 })
                    SendMessage(handle, code == 0 ? 0x001e : 0x0218, new IntPtr(code), IntPtr.Zero);
                bool polled = false;
                timer.Tick += delegate { polled = true; };
                CheckRunner.Until(() => Shown(pet) != null || polled, "timer after messages", 15000);
                Require(polled && Shown(pet) == null, "no duplicate after injected notifications and polling");
            }
        }
        finally { pet.Close(); app.Shutdown(); }
    }

    private static void Add(PetWindow pet, string title, DateTime due)
    {
        string error;
        var item = new ReminderEvent { Title = title, LocalStart = due, LocalEnd = due.AddHours(1), LocalRemindAt = due };
        if (!pet.SaveReminder(item, out error)) throw new InvalidOperationException(error);
    }

    private static ReminderOccurrence Shown(PetWindow pet)
    {
        return (ReminderOccurrence)typeof(PetWindow).GetField("reminderOccurrence", Private).GetValue(pet);
    }

    private static void Acknowledge(PetWindow pet, string expected)
    {
        var bubble = (Window)typeof(PetWindow).GetField("reminderBubble", Private).GetValue(pet);
        Require(Shown(pet).Event.Title == expected && bubble != null && bubble.IsVisible, "visible bubble " + expected);
        typeof(PetWindow).GetMethod("AcknowledgeReminder", Private).Invoke(pet, null);
        Require(Shown(pet) == null, "queue cleared");
    }

    private static void Require(bool valid, string label)
    {
        if (!valid) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }
}
