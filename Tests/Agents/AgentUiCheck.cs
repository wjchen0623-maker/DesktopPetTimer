using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    static void DrainSignals()
    {
        // A negative assertion must run after the previously queued background callback.
        var marker = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {}));
        CheckRunner.Until(() => marker.Status == DispatcherOperationStatus.Completed, "Signal queue did not drain");
    }
    static bool Matches(PetWindow pet, string field, string source, AgentPhase phase)
    {
        var signal = Get(pet, field) as AgentSignal;
        return signal != null && signal.Source == source && signal.Phase == phase;
    }
    static void WaitCue(PetWindow pet, AgentPhase phase)
    {
        CheckRunner.Until(() => Matches(pet, "agentShowing", "Codex", phase) &&
            Get(pet,"agentCue") != null && ((Window)Get(pet,"agentCue")).IsVisible,
            "Missing visible Codex cue: " + phase, 5000);
    }
    static void Toggle(PetWindow pet, bool enabled)
    {
        var toggle = (MenuItem)Get(pet, "agentToggle");
        toggle.IsChecked = enabled;
        toggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(toggle.IsChecked == enabled, "Reception = " + enabled + " / " + ((MenuItem)Get(pet,"agentStatus")).Header);
    }
    static void Send(PetWindow pet, string source, AgentPhase phase)
    {
        var listener = Get(pet,"agentListener");
        Task.Run(delegate { Call(pet,"DispatchAgentSignal",listener,new AgentSignal(source,"private-session",phase)); }).Wait();
    }
    static string VisibleText(DependencyObject element)
    {
        var text = element as TextBlock;
        if (text != null) return text.Text;
        return string.Join(" ", LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().Select(VisibleText));
    }
    static void CheckHelp(PetWindow pet, MenuItem entry, bool listening)
    {
        var help = entry.Items.OfType<MenuItem>().Single(x => (string)x.Header == "Codex 自动通知帮助…");
        var listener = Get(pet, "agentListener");
        var status = (MenuItem)Get(pet, "agentStatus");
        var before = status.Header;
        string text = "";
        // The shared dialog runs a nested dispatcher. Inspect and close it there.
        pet.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
        {
            var window = pet.OwnedWindows.Cast<Window>().FirstOrDefault(w => w.Title == "Codex 自动通知");
            if (window == null) return;
            try { text = VisibleText(window); }
            finally { window.Close(); }
        }));
        help.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(new[] { listening ? "接收已开启" : "接收已关闭", "本地演示", "手动命令", "MCP",
            "/hooks", "已启用", "untrusted", "desktop-pet@sweet-dream-pet", "--agent-hook Codex",
            "不手动上报", "近期通知", "最近收到" }.All(text.Contains) && Get(pet,"agentListener") == listener &&
            status.Header == before, "Codex help distinguishes trust from reception without changing state");
    }
    static Rect ScreenBounds(FrameworkElement element)
    {
        return new Rect(element.PointToScreen(new Point()), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
    }
    static void CheckRecentLayout(PetWindow pet, ContextMenu menu, MenuItem entry, MenuItem recent)
    {
        const string source = "测试_中文长名称工作助手多任务并行测试用工作助手";
        var start = DateTime.Now;
        Send(pet, source, AgentPhase.Permission);
        DrainSignals();
        var row = (MenuItem)recent.Items[0];
        var header = (DockPanel)row.Header;
        var stamp = (TextBlock)header.Children[0];
        var name = (TextBlock)header.Children[1];
        CheckRunner.Until(() => row.IsVisible && row.IsArrangeValid && row.ActualWidth > 0, "Live receipt not laid out");
        var panel = (FrameworkElement)((Popup)recent.Template.FindName("PART_Popup", recent)).Child;
        var border = (Border)row.Template.FindName("Row", row);
        var work = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(pet).Handle).WorkingArea;
        var screen = new Rect(work.X - 1, work.Y - 1, work.Width + 2, work.Height + 2);
        Require(recent.IsSubmenuOpen && (string)row.ToolTip == source && recent.Items.Count == 8 &&
            (stamp.Text.StartsWith(start.ToString("HH:mm:ss")) || stamp.Text.StartsWith(DateTime.Now.ToString("HH:mm:ss"))),
            "Open history updates with full source and local time");
        foreach (int width in new[] { 500, 240 })
        {
            panel.MaxWidth = width;
            panel.UpdateLayout();
            DrainSignals();
            var bounds = ScreenBounds(panel);
            Console.WriteLine("Panel {0}, work area {1}, opacity {2}, header {3}", bounds, work, border.Opacity, VisibleText(header));
            Require(screen.Contains(bounds) && bounds.Contains(ScreenBounds(row)), "History and latest row inside work area");
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth), (int)Math.Ceiling(panel.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(panel);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "history-" + width + ".png"))) encoder.Save(file);
            Require(stamp.Text.EndsWith("等待授权") && stamp.TranslatePoint(new Point(stamp.ActualWidth, 0), panel).X < panel.ActualWidth &&
                name.Text == source && name.ActualWidth > 0 && name.TextTrimming == TextTrimming.CharacterEllipsis,
                "Time and phase fit, literal source trims independently");
        }
        Require(border.Opacity == 1, "History readable at full opacity");
        CheckRunner.ClickMenu(row);
        Require(menu.IsOpen && recent.IsSubmenuOpen, "Reading a receipt leaves history open");
        menu.IsOpen = false;
        panel.ClearValue(FrameworkElement.MaxWidthProperty);
        var area = SystemParameters.WorkArea;
        foreach (var x in new[] { area.Left, area.Right - pet.Width })
        foreach (var y in new[] { area.Top, area.Bottom - pet.Height })
        {
            pet.Left = x;
            pet.Top = y;
            DrainSignals();
            menu.IsOpen = true;
            CheckRunner.Until(() => entry.IsVisible, "Missing Agent menu at screen edge");
            entry.IsSubmenuOpen = true;
            CheckRunner.Until(() => recent.IsVisible, "Missing history at screen edge");
            recent.BringIntoView();
            recent.IsSubmenuOpen = true;
            CheckRunner.Until(() => row.IsVisible && panel.IsArrangeValid, "History not open at screen edge");
            DrainSignals();
            var bounds = ScreenBounds(panel);
            Require(screen.Contains(bounds) && !bounds.IntersectsWith(ScreenBounds(pet)) &&
                bounds.Contains(ScreenBounds(stamp)), "History clears pet at " + x + "," + y + " / " + bounds);
            menu.IsOpen = false;
            DrainSignals();
        }
    }
    [STAThread] static int Main()
    {
        Environment.SetEnvironmentVariable("PET_AGENT_TEST_CHANNEL", Guid.NewGuid().ToString("N"));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Require(AgentListener.PipeName.EndsWith(".test." + Environment.GetEnvironmentVariable("PET_AGENT_TEST_CHANNEL"),
                StringComparison.Ordinal), "Isolated test pipe");
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "agent-ui");
            Directory.CreateDirectory(root);
            string prefs = Path.Combine(root,"prefs.txt");
            File.WriteAllLines(prefs, new[] { "True", "False", "portrait-original", "0", "100", "False", "0", "False" });
            string before = File.ReadAllText(prefs);
            var pet = new PetWindow(prefs);
            pet.Show();
            CheckRunner.Until(() => pet.IsLoaded && pet.IsVisible, "Pet did not load");
            var menu = ((Image)Get(pet,"sprite")).ContextMenu;
            menu.IsOpen = true;
            CheckRunner.Until(() => menu.IsVisible && menu.IsLoaded, "Menu did not open");
            var entry = menu.Items.OfType<MenuItem>().Single(x => (string)x.Header == "Agent 联动");
            entry.IsSubmenuOpen = true;
            CheckRunner.Until(() => entry.IsSubmenuOpen && ((MenuItem)Get(pet,"agentToggle")).IsVisible, "Agent menu unavailable");
            Require(entry.IsSubmenuOpen && Get(pet,"agentListener") == null, "Menu accessible, off by default");
            var status = (MenuItem)Get(pet,"agentStatus");
            var recent = entry.Items.OfType<MenuItem>().Last();
            Require((string)recent.Header == "近期通知" && !recent.IsEnabled, "Empty history at bottom of Agent menu");
            CheckHelp(pet,entry,false);
            var demo = entry.Items.OfType<MenuItem>().Single(x => (string)x.Header == "本地演示");
            var phases = (AgentPhase[])Enum.GetValues(typeof(AgentPhase));
            Require(demo.Items.Count == phases.Length, "Every phase has a demo");
            for (int i = 0; i < phases.Length; i++)
            {
                var item = (MenuItem)demo.Items[i];
                CheckRunner.ClickMenu(item);
                WaitCue(pet, phases[i]);
                var cue = (Window)Get(pet,"agentCue");
                Require(cue != null && cue.IsVisible && !cue.ShowActivated && !cue.IsHitTestVisible &&
                    cue.Topmost == pet.Topmost && Get(pet,"agentListener") == null, "Offline " + item.Header);
            }
            CheckRunner.Until(() => Get(pet,"agentCue") == null, "Cue did not expire", 7000);
            Require(Get(pet,"agentShowing") == null && !((DispatcherTimer)Get(pet,"agentTimer")).IsEnabled, "Auto dismissal");
            Toggle(pet,true);
            CheckHelp(pet,entry,true);
            CheckRunner.ClickMenu((MenuItem)demo.Items[0]);
            WaitCue(pet,AgentPhase.Working);
            Require((bool)Get(pet,"agentDemo") && status.Header.ToString().Contains("暂未收到状态") &&
                !recent.IsEnabled && recent.Items.Count == 0,
                "Demo cannot claim receipt even while listening");
            Call(pet,"ClearAgentCue");
            Require(before == File.ReadAllText(prefs), "Existing preferences unchanged");
            Send(pet,"Codex",AgentPhase.Working);
            WaitCue(pet,AgentPhase.Working);
            Require(status.Header.ToString().StartsWith("最近收到 ") && status.Header.ToString().EndsWith("Codex · 开始工作"),
                "Incoming signal shows receipt without claiming automatic trigger or trust");
            var first = Get(pet,"agentCue");
            Send(pet,"Codex",AgentPhase.Working);
            DrainSignals();
            Require(first != null && Get(pet,"agentCue") == first && Get(pet,"agentPending") == null, "Duplicate coalesced");
            Send(pet,"Codex",AgentPhase.Permission);
            WaitCue(pet,AgentPhase.Permission);
            Send(pet,"Qoder",AgentPhase.Finished);
            CheckRunner.Until(() => Matches(pet,"agentPending","Qoder",AgentPhase.Finished), "Qoder event not queued");
            Require(Matches(pet,"agentShowing","Codex",AgentPhase.Permission) &&
                ((MenuItem)Get(pet,"agentSummary")).Header.ToString().Contains("待授权 1"), "Other session preserves authorization");
            Call(pet,"SetLayer",false);
            CheckRunner.Until(() => Get(pet,"agentCue") != null && !((Window)Get(pet,"agentCue")).Topmost, "Layer not updated");
            Require(!pet.Topmost && Matches(pet,"agentShowing","Codex",AgentPhase.Permission), "Follows layer change");
            Call(pet,"PreviewEffect");
            CheckRunner.Until(() => Get(pet,"agentCue") == null, "Timer did not dismiss cue");
            Require((bool)Get(pet,"previewing") && Get(pet,"agentPending") == null, "Timer preview takes priority");
            Call(pet,"StopAlert");
            Call(pet,"OpenReminderPreview");
            Send(pet,"Codex",AgentPhase.Interrupted);
            CheckRunner.Until(() => Matches(pet,"agentPending","Codex",AgentPhase.Interrupted), "Reminder did not defer cue");
            Require(Get(pet,"agentCue") == null && Get(pet,"reminderPreview") != null, "Reminder takes priority");
            Send(pet,"Codex",AgentPhase.Finished);
            DrainSignals();
            Call(pet,"CloseReminderPreview");
            menu.IsOpen = true;
            CheckRunner.Until(() => menu.IsVisible, "Cannot reopen menu");
            entry.IsSubmenuOpen = true;
            CheckRunner.Until(() => recent.IsVisible && recent.IsEnabled, "Recent notifications unavailable");
            recent.IsSubmenuOpen = true;
            var rows = recent.Items.Cast<MenuItem>().ToArray();
            CheckRunner.Until(() => rows.Length > 0 && rows.All(x => x.IsVisible), "History submenu not visible");
            var expected = new[] { "本轮中断 Codex", "本轮结束 Qoder", "等待授权 Codex", "开始工作 Codex" };
            Require(rows.Length == expected.Length && rows.Select((row, i) =>
                row.StaysOpenOnClick && !row.Focusable && row.Tag == null &&
                (string)row.ToolTip == expected[i].Split(' ')[1] &&
                System.Text.RegularExpressions.Regex.IsMatch(VisibleText((DependencyObject)row.Header), @"^\d{2}:\d{2}:\d{2}  " + expected[i] + "$")).All(x => x),
                "Newest first, includes deferred events, excludes duplicates, late Stop and session IDs");
            for (int i = 0; i < 9; i++) Send(pet, "Agent" + i, AgentPhase.Working);
            DrainSignals();
            Require(recent.Items.Count == 8 && recent.Items.Cast<MenuItem>().Select(x => (string)x.ToolTip)
                .SequenceEqual(Enumerable.Range(1,8).Reverse().Select(i => "Agent" + i)), "Only latest eight receipts retained");
            CheckRecentLayout(pet, menu, entry, recent);
            menu.IsOpen = false;
            pet.Close();
            CheckRunner.Until(() => Get(pet,"agentListener") == null && !pet.IsVisible, "Listener not released");
            pet = new PetWindow(prefs); pet.Show();
            CheckRunner.Until(() => pet.IsLoaded && Get(pet,"agentListener") != null, "Listener did not restart");
            Require(Get(pet,"agentListener") != null, "Reception restored");
            recent = (MenuItem)Get(pet,"agentRecent");
            Require(!recent.IsEnabled && recent.Items.Count == 0, "History does not survive restart");
            const string json = @"{""hook_event_name"":""Interrupt"",""session_id"":""ui-pipe-check""}";
            using (var input = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                AgentHook.Forward("Codex", input);
            WaitCue(pet,AgentPhase.Interrupted);
            Require(recent.Items.Count == 1 && VisibleText((DependencyObject)((MenuItem)recent.Items[0]).Header).EndsWith("本轮中断 Codex") &&
                !(bool)Get(pet,"agentDemo") && ((MenuItem)Get(pet,"agentStatus")).Header.ToString().StartsWith("最近收到 ") &&
                ((MenuItem)Get(pet,"agentStatus")).Header.ToString().Contains("Codex · 本轮中断"),
                "Codex Interrupt JSON through named pipe to visible cue");
            Call(pet,"SetAppearance",PetAppearance.All.First(a => a.Character != ((PetAppearance)Get(pet,"appearance")).Character));
            Require(Get(pet,"agentCue") == null, "Role change dismisses cue");
            Call(pet,"OpenChat",false);
            CheckRunner.Until(() => pet.OwnedWindows.Cast<Window>().Any(w => w.IsVisible), "Chat did not open");
            Send(pet,"Codex",AgentPhase.Permission);
            CheckRunner.Until(() => Matches(pet,"agentPending","Codex",AgentPhase.Permission), "Chat did not defer cue");
            Require(Get(pet,"agentCue") == null && pet.OwnedWindows.Cast<Window>().Any(w => w.IsVisible), "Chat takes priority");
            Send(pet,"Codex",AgentPhase.Finished);
            Toggle(pet,false);
            DrainSignals();
            Require(recent.Items.Count == 0 && !recent.IsEnabled, "Disabling reception clears history despite late callback");
            Require(Get(pet,"agentListener") == null && Get(pet,"agentPending") == null &&
                Get(pet,"agentCue") == null && !File.Exists(Path.Combine(root,"AgentReception.enabled")), "Late callback ignored");
            pet.Close();
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { app.Shutdown(); }
    }
}
