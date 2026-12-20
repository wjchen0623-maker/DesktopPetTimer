using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal static class AgentUiCheck
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Get(object pet, string name) { return pet.GetType().GetField(name, Flags).GetValue(pet); }
    static void Call(PetWindow pet, string name, params object[] args)
    {
        typeof(PetWindow).GetMethod(name, Flags).Invoke(pet, args);
    }
    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine(message);
    }
    static void Pump(int ms)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(4);
        } while (clock.ElapsedMilliseconds < ms);
    }
    static void Click(MenuItem item) { item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(80); }
    static void Toggle(PetWindow pet, bool enabled)
    {
        var toggle = (MenuItem)Get(pet, "agentToggle");
        toggle.IsChecked = enabled;
        Click(toggle);
        Require(toggle.IsChecked == enabled, "Reception = " + enabled + " / " + ((MenuItem)Get(pet,"agentStatus")).Header);
    }
    static void Send(PetWindow pet, string source, AgentPhase phase)
    {
        var listener = Get(pet,"agentListener");
        Task.Run(delegate { Call(pet,"DispatchAgentSignal",listener,new AgentSignal(source,"private-session",phase)); }).Wait();
    }
    [STAThread] static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "agent-ui");
            Directory.CreateDirectory(root);
            string prefs = Path.Combine(root,"prefs.txt");
            File.WriteAllLines(prefs, new[] { "True", "False", "portrait-original", "0", "100", "False", "0", "False" });
            string before = File.ReadAllText(prefs);
            var pet = new PetWindow(prefs);
            pet.Show(); Pump(180);
            var menu = ((Image)Get(pet,"sprite")).ContextMenu;
            menu.IsOpen = true; Pump(100);
            var entry = menu.Items.OfType<MenuItem>().Single(x => (string)x.Header == "Agent 联动");
            entry.IsSubmenuOpen = true; Pump(100);
            Require(entry.IsSubmenuOpen && Get(pet,"agentListener") == null, "Menu accessible, off by default");
            var demo = entry.Items.OfType<MenuItem>().Single(x => (string)x.Header == "本地演示");
            foreach (MenuItem item in demo.Items)
            {
                Click(item);
                var cue = (Window)Get(pet,"agentCue");
                Require(cue != null && cue.IsVisible && !cue.ShowActivated && !cue.IsHitTestVisible &&
                    cue.Topmost == pet.Topmost && Get(pet,"agentListener") == null, "Offline " + item.Header);
            }
            Pump(2700);
            Require(Get(pet,"agentCue") == null, "Auto dismissal");
            Toggle(pet,true);
            Require(before == File.ReadAllText(prefs), "Existing preferences unchanged");
            Send(pet,"Codex",AgentPhase.Working); Pump(120);
            var first = Get(pet,"agentCue");
            Send(pet,"Codex",AgentPhase.Working); Pump(100);
            Require(first != null && Get(pet,"agentCue") == first && Get(pet,"agentPending") == null, "Duplicate coalesced");
            Send(pet,"Codex",AgentPhase.Permission); Pump(950);
            Send(pet,"Qoder",AgentPhase.Finished); Pump(120);
            Require(((AgentSignal)Get(pet,"agentShowing")).Phase == AgentPhase.Permission &&
                ((MenuItem)Get(pet,"agentSummary")).Header.ToString().Contains("待授权 1"), "Other session preserves authorization");
            Call(pet,"SetLayer",false); Pump(50);
            Require(!((Window)Get(pet,"agentCue")).Topmost, "Follows layer change");
            Call(pet,"PreviewEffect"); Pump(150);
            Require(Get(pet,"agentCue") == null, "Timer preview takes priority");
            Call(pet,"StopAlert");
            Call(pet,"OpenReminderPreview");
            Send(pet,"Codex",AgentPhase.Interrupted); Pump(250);
            Require(Get(pet,"agentCue") == null && Get(pet,"reminderPreview") != null, "Reminder takes priority");
            Call(pet,"CloseReminderPreview");
            pet.Close(); Pump(120);
            pet = new PetWindow(prefs); pet.Show(); Pump(160);
            Require(Get(pet,"agentListener") != null, "Reception restored");
            Send(pet,"Codex",AgentPhase.Interrupted); Pump(130);
            Require(Get(pet,"agentCue") != null, "Interrupted cue");
            Call(pet,"SetAppearance",PetAppearance.All.First(a => a.Character != ((PetAppearance)Get(pet,"appearance")).Character));
            Require(Get(pet,"agentCue") == null, "Role change dismisses cue");
            Call(pet,"OpenChat",false); Pump(200);
            Send(pet,"Codex",AgentPhase.Permission); Pump(250);
            Require(Get(pet,"agentCue") == null && pet.OwnedWindows.Cast<Window>().Any(w => w.IsVisible), "Chat takes priority");
            Send(pet,"Codex",AgentPhase.Finished);
            Toggle(pet,false);
            Require(Get(pet,"agentListener") == null && Get(pet,"agentPending") == null &&
                Get(pet,"agentCue") == null && !File.Exists(Path.Combine(root,"AgentReception.enabled")), "Late callback ignored");
            pet.Close();
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { app.Shutdown(); }
    }
}
