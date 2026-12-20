using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal sealed partial class PetWindow
{
    private MenuItem agentToggle, agentStatus, agentSummary;
    private AgentListener agentListener;
    private readonly DispatcherTimer agentTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
    private PetActionCueWindow agentCue;
    private AgentSignal agentPending, agentShowing;
    private DateTime agentUntil, agentNext, agentPendingUntil;
    private bool agentDemo;
    private readonly Dictionary<string, AgentUpdate> agentUpdates = new Dictionary<string, AgentUpdate>();
    private sealed class AgentUpdate
    {
        internal AgentPhase Phase;
        internal DateTime Time;
    }

    private string AgentPreference { get { return Path.Combine(ReminderFolder, "AgentReception.enabled"); } }

    private void AttachAgentMenu(ContextMenu menu)
    {
        var group = PetMenuPlacement.Group(this, "Agent 联动");
        menu.Items.Add(group);
        agentToggle = new MenuItem { Header = "接收状态（所有角色）", IsCheckable = true, StaysOpenOnClick = true };
        agentToggle.Click += delegate { SetAgentReception(agentToggle.IsChecked); };
        group.Items.Add(agentToggle);
        agentStatus = new MenuItem { Header = "接收已关闭", IsEnabled = false };
        agentSummary = new MenuItem { IsEnabled = false, Visibility = Visibility.Collapsed };
        group.Items.Add(agentStatus);
        group.Items.Add(agentSummary);
        group.SubmenuOpened += delegate { UpdateAgentSummary(); };
        var setup = PetMenuPlacement.Group(this, "复制 Hook 配置");
        setup.Items.Add(new MenuItem { Header = "请在对应 Agent 中手动接入", IsEnabled = false });
        foreach (string name in new[] { "Codex", "Qoder" })
        {
            var copy = new MenuItem { Header = "复制 " + name, StaysOpenOnClick = true };
            copy.Click += delegate
            {
                try { Clipboard.SetText(AgentHook.Configuration(name)); copy.Header = name + " 已复制"; }
                catch (InvalidOperationException ex) { copy.Header = "请检查安装路径"; copy.ToolTip = ex.Message; }
                catch (System.Runtime.InteropServices.ExternalException) { copy.Header = "剪贴板忙，点击重试"; }
            };
            setup.SubmenuOpened += delegate { copy.Header = "复制 " + name; copy.ToolTip = null; };
            setup.Items.Add(copy);
        }
        group.Items.Add(setup);
        var demo = PetMenuPlacement.Group(this, "本地演示", "不连接 Agent，不改变接收设置");
        foreach (AgentPhase phase in Enum.GetValues(typeof(AgentPhase)))
        {
            var item = new MenuItem { Header = AgentLabel(phase) };
            item.Click += delegate
            {
                menu.IsOpen = false;
                QueueAgentCue(new AgentSignal("Codex", "demo", phase), true);
            };
            demo.Items.Add(item);
        }
        group.Items.Add(demo);
        menu.Opened += delegate { ClearAgentCue(); };
        agentTimer.Tick += delegate { RenderAgentCue(); };
    }

    private static string AgentLabel(AgentPhase phase)
    {
        switch (phase)
        {
            case AgentPhase.Working: return "开始工作";
            case AgentPhase.Permission: return "等待授权";
            case AgentPhase.Finished: return "本轮结束";
            case AgentPhase.Failed: return "执行失败";
            default: return "本轮中断";
        }
    }

    private void InitializeAgentReception()
    {
        if (agentListener != null) return;
        try
        {
            if (File.Exists(AgentPreference) && File.ReadAllText(AgentPreference) == "1") StartAgentReception();
        }
        catch (Exception) { StopAgentReception(); agentStatus.Header = "启动失败，请重新开启"; }
    }

    private void SetAgentReception(bool enabled)
    {
        StopAgentReception();
        try
        {
            if (enabled)
            {
                StartAgentReception();
                Directory.CreateDirectory(ReminderFolder);
                File.WriteAllText(AgentPreference, "1");
            }
            else if (File.Exists(AgentPreference)) File.Delete(AgentPreference);
        }
        catch (Exception)
        {
            StopAgentReception();
            agentStatus.Header = enabled ? "开启失败，请检查设置目录或监听器" : "本次已关，重启后可能恢复";
        }
    }

    private void StartAgentReception()
    {
        AgentListener listener = null;
        listener = new AgentListener(signal => DispatchAgentSignal(listener, signal));
        agentListener = listener;
        listener.Start();
        agentToggle.IsChecked = true;
        agentStatus.Header = "等待信号，请在 Agent 端接入";
    }

    private void DispatchAgentSignal(AgentListener listener, AgentSignal signal)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
        {
            if (listener != null && listener == agentListener) ReceiveAgentSignal(signal);
        }));
    }

    private void StopAgentReception()
    {
        var old = agentListener;
        agentListener = null;
        if (old != null) old.Dispose();
        ClearAgentCue();
        agentUpdates.Clear();
        agentToggle.IsChecked = false;
        agentStatus.Header = "接收已关闭";
        agentStatus.ToolTip = null;
        agentSummary.Visibility = Visibility.Collapsed;
    }

    private void UpdateAgentSummary()
    {
        var cutoff = DateTime.UtcNow.AddMinutes(-30);
        foreach (var key in agentUpdates.Where(x => x.Value.Time < cutoff).Select(x => x.Key).ToArray())
            agentUpdates.Remove(key);
        int working = agentUpdates.Values.Count(x => x.Phase == AgentPhase.Working);
        int waiting = agentUpdates.Values.Count(x => x.Phase == AgentPhase.Permission);
        agentSummary.Header = "近 30 分钟 · 工作中 " + working + " · 待授权 " + waiting;
        agentSummary.Visibility = working + waiting > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ReceiveAgentSignal(AgentSignal signal)
    {
        string key = signal.Source + "|" + signal.Session;
        DateTime now = DateTime.UtcNow;
        AgentUpdate previous;
        if (agentUpdates.TryGetValue(key, out previous) && previous.Phase == signal.Phase &&
            now - previous.Time < TimeSpan.FromSeconds(10)) return;
        agentUpdates[key] = new AgentUpdate { Phase = signal.Phase, Time = now };
        if (agentUpdates.Count > 128) agentUpdates.Remove(agentUpdates.OrderBy(x => x.Value.Time).First().Key);
        agentStatus.Header = now.ToLocalTime().ToString("HH:mm") + "  " + ShortSource(signal) + " · " + AgentLabel(signal.Phase);
        agentStatus.ToolTip = signal.Source;
        UpdateAgentSummary();
        QueueAgentCue(signal, false);
    }

    private static string ShortSource(AgentSignal signal)
    {
        return signal.Source.Length <= 10 ? signal.Source : signal.Source.Substring(0, 9) + "…";
    }

    private static bool SameAgentSession(AgentSignal a, AgentSignal b)
    {
        return a != null && a.Source == b.Source && a.Session == b.Session;
    }

    private void QueueAgentCue(AgentSignal signal, bool demo)
    {
        var now = DateTime.UtcNow;
        if (demo || agentDemo) { ClearAgentCue(); agentNext = now; }
        agentDemo = demo;
        if (SameAgentSession(agentShowing, signal)) agentUntil = now;
        if (agentPending != null && agentPending.Phase == AgentPhase.Permission &&
            !SameAgentSession(agentPending, signal)) return;
        agentPending = signal;
        agentPendingUntil = now.AddSeconds(signal.Phase == AgentPhase.Permission ? 15 : 6);
        agentTimer.Start();
        RenderAgentCue();
    }

    private bool AgentSpaceFree()
    {
        if (!IsVisible || !IsEnabled || WindowState != WindowState.Normal || TemporarilyRaised ||
            pressPoint.HasValue || singleClick.IsEnabled || sprite.ContextMenu.IsOpen || previewingMotion ||
            (idleAnimator != null && idleAnimator.IsPlaying) || (chat != null && chat.IsPreparingOpening)) return false;
        foreach (Window window in OwnedWindows) if (window != agentCue && window.IsVisible) return false;
        return true;
    }

    // A single pending slot coalesces bursts. A different session cannot clear a permission cue.
    private void RenderAgentCue()
    {
        var now = DateTime.UtcNow;
        bool free = AgentSpaceFree();
        if (agentPending != null && now >= agentPendingUntil) agentPending = null;
        if (agentShowing != null && (!free || now >= agentUntil))
        {
            agentCue.Close();
            agentCue = null;
            agentShowing = null;
        }
        if (agentPending == null && agentShowing == null) { agentTimer.Stop(); agentDemo = false; return; }
        if (!free || agentPending == null || now < agentNext || agentShowing != null) return;
        agentShowing = agentPending;
        agentPending = null;
        bool permission = agentShowing.Phase == AgentPhase.Permission;
        agentUntil = now.AddSeconds(permission ? 5 : 2.5);
        agentNext = now.AddMilliseconds(900);
        agentCue = new PetActionCueWindow(this, ChatAnchor, delegate { return Math.Min(1, ScaleFactor); });
        string caption = (agentDemo ? "演示 · " : "") + ShortSource(agentShowing) + " " + AgentLabel(agentShowing.Phase);
        if (permission) caption += "\n请回原应用处理";
        agentCue.SetCue(caption, false);
        agentCue.Show();
        agentCue.SyncLayer();
    }

    private void ClearAgentCue()
    {
        agentTimer.Stop();
        agentPending = agentShowing = null;
        agentDemo = false;
        if (agentCue != null) { agentCue.Close(); agentCue = null; }
    }
}
