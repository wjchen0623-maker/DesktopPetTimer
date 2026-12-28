using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal sealed partial class PetWindow
{
    private MenuItem agentToggle, agentRaiseToggle, agentStatus, agentSummary, agentRecent;
    private const int RecentAgentLimit = 8;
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
    private static readonly TimeSpan AgentHistory = TimeSpan.FromMinutes(30);

    private string AgentPreference { get { return Path.Combine(ReminderFolder, "AgentReception.enabled"); } }
    private string AgentRaisePreference { get { return Path.Combine(ReminderFolder, "AgentRaise.enabled"); } }
    private bool AgentLayerRaised { get { return agentShowing != null && agentRaiseToggle.IsChecked; } }

    private void AttachAgentMenu(ContextMenu menu)
    {
        var group = PetMenuPlacement.Group(this, "Agent 联动");
        menu.Items.Add(group);
        agentToggle = new MenuItem { Header = "接收状态（所有角色）", IsCheckable = true, StaysOpenOnClick = true };
        agentToggle.Click += delegate { SetAgentReception(agentToggle.IsChecked); };
        group.Items.Add(agentToggle);
        agentRaiseToggle = new MenuItem
        {
            Header = "提醒时临时置顶", IsCheckable = true, StaysOpenOnClick = true,
            IsChecked = File.Exists(AgentRaisePreference),
            ToolTip = "所有角色共用。气泡消失后恢复原来的显示位置。"
        };
        agentRaiseToggle.Click += delegate
        {
            try
            {
                if (agentRaiseToggle.IsChecked)
                {
                    Directory.CreateDirectory(ReminderFolder);
                    File.WriteAllText(AgentRaisePreference, "1");
                }
                else File.Delete(AgentRaisePreference);
                if (agentShowing != null) ApplyLayer(true);
            }
            catch (IOException) { AgentRaiseSaveFailed(); }
            catch (UnauthorizedAccessException) { AgentRaiseSaveFailed(); }
        };
        group.Items.Add(agentRaiseToggle);
        agentStatus = new MenuItem { Header = "接收已关闭", IsEnabled = false };
        agentSummary = new MenuItem { IsEnabled = false, Visibility = Visibility.Collapsed };
        group.Items.Add(agentStatus);
        group.Items.Add(agentSummary);
        group.SubmenuOpened += delegate { UpdateAgentSummary(); };
        var setup = PetMenuPlacement.Group(this, "接入方式");
        setup.Items.Add(new MenuItem { Header = "选择一种，在 Agent 端启用", IsEnabled = false });
        AddAgentSetup(setup, "复制通用命令", AgentSetup.SampleCommand);
        AddAgentSetup(setup, "复制 MCP 配置", AgentSetup.McpConfiguration);
        setup.Items.Add(new Separator());
        AddAgentSetup(setup, "复制 Codex Hook", () => AgentHook.Configuration("Codex"));
        AddAgentSetup(setup, "复制 Qoder Hook", () => AgentHook.Configuration("Qoder"));
        AddAgentSetup(setup, "导出 Codex 插件", () => AgentSetup.ExportCodex(ReminderFolder), "已导出，路径已复制");
        group.Items.Add(setup);
        var demo = PetMenuPlacement.Group(this, "本地演示", "只预览气泡，不更新最近收到的状态");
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
        var help = new MenuItem { Header = "Codex 自动通知帮助…" };
        help.Click += delegate
        {
            menu.IsOpen = false;
            DialogTheme.Message(this, "Codex 自动通知",
                (agentListener == null ? "接收已关闭。请先勾选「接收状态」。" : "接收已开启。") +
                "\n桌宠不检查 Codex 的信任状态。\n\n" +
                "本地演示只预览气泡。手动命令或 MCP 测试能验证收件，不能证明自动通知已生效。\n\n" +
                "在使用同一配置的 Codex CLI 输入 /hooks。规则即使已启用，显示 untrusted（未信任）时也不会执行。使用桌宠插件时，请核对来源和程序路径，只信任你需要的规则。\n" +
                "desktop-pet@sweet-dream-pet\nDesktopPetTimer.exe --agent-hook Codex\n\n" +
                "打开新会话，发一条普通消息，不手动上报。在「近期通知」核对开始和结束时间。「最近收到」只显示最后一条。");
        };
        group.Items.Add(help);
        agentRecent = PetMenuPlacement.Group(this, "近期通知",
            "最近 " + RecentAgentLimit + " 条，最新在前。仅保存在内存，关闭接收后清空。");
        ToolTipService.SetShowOnDisabled(agentRecent, true);
        agentRecent.IsEnabled = false;
        group.Items.Add(agentRecent);
        menu.Opened += delegate { ClearAgentCue(); };
        agentTimer.Tick += delegate { RenderAgentCue(); };
    }

    private void AgentRaiseSaveFailed()
    {
        agentRaiseToggle.IsChecked = File.Exists(AgentRaisePreference);
        agentStatus.Header = "置顶设置保存失败，请重试";
    }

    private static void AddAgentSetup(MenuItem parent, string label, Func<string> generate, string done = "已复制")
    {
        var item = new MenuItem { Header = label, StaysOpenOnClick = true };
        item.Click += delegate
        {
            try { Clipboard.SetText(generate()); item.Header = done; }
            catch (InvalidOperationException ex) { item.Header = "请检查安装路径"; item.ToolTip = ex.Message; }
            catch (IOException ex) { item.Header = "导出失败，悬停查看"; item.ToolTip = ex.Message; }
            catch (UnauthorizedAccessException) { item.Header = "目录不可写"; }
            catch (System.Runtime.InteropServices.ExternalException) { item.Header = "剪贴板忙，点击重试"; }
        };
        parent.SubmenuOpened += delegate { item.Header = label; item.ToolTip = null; };
        parent.Items.Add(item);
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
        agentStatus.Header = "接收已开启 · 暂未收到状态";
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
        agentRecent.Items.Clear();
        agentRecent.IsEnabled = false;
        agentToggle.IsChecked = false;
        agentStatus.Header = "接收已关闭";
        agentStatus.ToolTip = null;
        agentSummary.Visibility = Visibility.Collapsed;
    }

    private void UpdateAgentSummary()
    {
        var cutoff = DateTime.UtcNow - AgentHistory;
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
        if (agentUpdates.TryGetValue(key, out previous) && now - previous.Time <= AgentHistory)
        {
            // Hosts can emit a generic stop from cleanup after a failure or cancellation.
            // A new working/permission event reopens the session for another round.
            bool ended = previous.Phase == AgentPhase.Finished || previous.Phase == AgentPhase.Interrupted ||
                previous.Phase == AgentPhase.Failed;
            if (ended && (signal.Phase == AgentPhase.Finished || signal.Phase == previous.Phase)) return;
            if (previous.Phase == signal.Phase && now - previous.Time < TimeSpan.FromSeconds(10)) return;
        }
        agentUpdates[key] = new AgentUpdate { Phase = signal.Phase, Time = now };
        if (agentUpdates.Count > 128) agentUpdates.Remove(agentUpdates.OrderBy(x => x.Value.Time).First().Key);
        var local = now.ToLocalTime();
        var phase = AgentLabel(signal.Phase);
        agentStatus.Header = "最近收到 " + local.ToString("HH:mm") + "  " + ShortSource(signal) + " · " + phase;
        agentStatus.ToolTip = signal.Source;
        // Keep only display text, even when the bubble is deferred or suppressed.
        if (agentRecent.Items.Count == RecentAgentLimit) agentRecent.Items.RemoveAt(RecentAgentLimit - 1);
        var stamp = local.ToString("HH:mm:ss") + "  " + phase;
        var header = new DockPanel();
        header.Children.Add(new TextBlock { Text = stamp });
        header.Children.Add(new TextBlock
        {
            Text = signal.Source, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(10, 0, 0, 0), MaxWidth = 132, HorizontalAlignment = HorizontalAlignment.Left
        });
        var receipt = new MenuItem
        {
            Header = header, Padding = new Thickness(0, 8, 0, 8),
            ToolTip = signal.Source, StaysOpenOnClick = true, Focusable = false
        };
        System.Windows.Automation.AutomationProperties.SetName(receipt, stamp + "  " + signal.Source);
        agentRecent.Items.Insert(0, receipt);
        agentRecent.IsEnabled = true;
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
        if (SameAgentSession(agentShowing, signal)) agentUntil = now < agentNext ? agentNext : now;
        if (agentPending != null && agentPending.Phase == AgentPhase.Permission &&
            !SameAgentSession(agentPending, signal)) return;
        agentPending = signal;
        agentPendingUntil = now.AddSeconds(signal.Phase == AgentPhase.Permission ? 15 : 6);
        agentTimer.Start();
        RenderAgentCue();
    }

    private bool AgentSpaceFree()
    {
        if (!IsVisible || !IsEnabled || WindowState != WindowState.Normal || AlertLayerRaised ||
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
        if (agentShowing != null && free && now < agentUntil) return;
        if (!free || agentPending == null || now < agentNext)
        {
            HideAgentCue();
            if (agentPending == null) { agentTimer.Stop(); agentDemo = false; }
            return;
        }
        // Reuse the window for consecutive messages without dropping the pet between them.
        agentShowing = agentPending;
        agentPending = null;
        bool permission = agentShowing.Phase == AgentPhase.Permission;
        agentUntil = now.AddSeconds(permission ? 5 : 2.5);
        agentNext = now.AddMilliseconds(900);
        if (agentCue == null)
        {
            if (AgentLayerRaised) RestoreForAlert();
            agentCue = new PetActionCueWindow(this, ChatAnchor, delegate { return Math.Min(1, ScaleFactor); });
        }
        string caption = (agentDemo ? "演示 · " : "") + ShortSource(agentShowing) + " " + AgentLabel(agentShowing.Phase);
        if (permission) caption += "\n请回原应用处理";
        agentCue.SetCue(caption, false);
        if (!agentCue.IsVisible) agentCue.Show();
        agentCue.SyncLayer();
    }

    private void HideAgentCue()
    {
        bool restore = AgentLayerRaised && !alwaysOnTop && !AlertLayerRaised;
        agentShowing = null;
        if (agentCue != null) { agentCue.Close(); agentCue = null; }
        if (restore && IsVisible) ApplyLayer(true);
    }

    private void ClearAgentCue()
    {
        agentTimer.Stop();
        agentPending = null;
        agentDemo = false;
        HideAgentCue();
    }
}
