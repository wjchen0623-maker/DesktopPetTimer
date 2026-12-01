using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed partial class PetWindow
{
    private PetIdleAnimator idleAnimator;
    private bool idleAnimationEnabled = true;
    private int idleMinimumMinutes = PetIdleAnimator.DefaultMinimumMinutes;
    private int idleMaximumMinutes = PetIdleAnimator.DefaultMaximumMinutes;
    private IdleAnimationSettingsPanel animationSettingsPanel;
    private MenuItem idleItem, actionsItem;
    private Forms.ToolStripMenuItem trayIdle, trayActions;
    private readonly Random idleRandom = new Random();
    private PetIdleAction lastIdleAction;
    private readonly HashSet<string> disabledIdleActions = new HashSet<string>(StringComparer.Ordinal);
    private PetAppearance idleMenuAppearance;
    private PetAnimationFrame idleFrame;
    private PetActionCueWindow actionCue;
    private PetPoseRenderer poseRenderer;
    private bool startupEntrance;
    private MenuItem entryItem;
    private Forms.ToolStripMenuItem trayEntry;
    private readonly System.Windows.Media.TranslateTransform entryShift = new System.Windows.Media.TranslateTransform();

    private void InitializeIdleAnimation()
    {
        if (idleAnimator != null) return;
        idleAnimator = new PetIdleAnimator(CanPlayIdleAnimation, SelectIdleClip, ShowIdleFrame, RestoreIdlePose);
        idleAnimator.Configure(idleAnimationEnabled, idleMinimumMinutes, idleMaximumMinutes);
        if (startupEntrance) PlayEntrance();
    }

    private void ShowIdleFrame(PetAnimationFrame frame)
    {
        idleFrame = frame;
        if (frame.EntryOffset.HasValue)
        {
            if (art.Clip == null) art.Clip = new System.Windows.Media.RectangleGeometry(
                new Rect(Canvas.GetLeft(sprite),Canvas.GetTop(sprite),sprite.Width,sprite.Height));
            entryShift.X = frame.EntryOffset.Value.X * sprite.Width;
            entryShift.Y = frame.EntryOffset.Value.Y * sprite.Height;
        }
        else if (frame.IsRest) ShowStandingArt();
        else
        {
            PetAppearance.ArrangeImage(frame.Image, frame.Screen, sprite, screen, digits, 280, 420, 10, false);
            if (poseRenderer == null) poseRenderer = new PetPoseRenderer();
            poseRenderer.Show(frame, sprite, transition);
        }
        if (string.IsNullOrEmpty(frame.Caption) && !frame.Anger) { CloseActionCue(); return; }
        if (actionCue == null)
        {
            var cue = new PetActionCueWindow(this, ChatAnchor, delegate { return ScaleFactor; });
            actionCue = cue;
            cue.Closed += delegate { if (actionCue == cue) actionCue = null; };
            cue.SetCue(frame.Caption, frame.Anger);
            cue.Show();
            ApplyLayer();
        }
        else actionCue.SetCue(frame.Caption, frame.Anger);
    }

    private void RestoreIdlePose()
    {
        CloseActionCue();
        idleFrame = null;
        ShowStandingArt();
    }

    private void ShowStandingArt()
    {
        art.Clip = null;
        entryShift.X = entryShift.Y = 0;
        transition.Reset();
        appearance.Arrange(sprite, screen, digits, 280, 420, 10);
        if (poseRenderer != null) poseRenderer.Hide();
    }

    private void CloseActionCue()
    {
        if (actionCue == null) return;
        PetActionCueWindow previous = actionCue;
        actionCue = null;
        previous.Close();
    }

    private PetIdleClip SelectIdleClip()
    {
        var eligible = appearance.IdleActions.Where(item => !disabledIdleActions.Contains(item.Id)).ToArray();
        var action = PetIdleAction.Pick(eligible, idleRandom, lastIdleAction);
        if (action == null) return null;
        lastIdleAction = action;
        return action.Clip;
    }

    private bool SetActionIncluded(PetIdleAction action, bool included)
    {
        bool changed = included ? disabledIdleActions.Remove(action.Id) : disabledIdleActions.Add(action.Id);
        if (!changed || SavePreferences()) return true;
        if (included) disabledIdleActions.Add(action.Id); else disabledIdleActions.Remove(action.Id);
        return false;
    }

    private bool CanPlayIdleAnimation()
    {
        if (!IsVisible || !IsEnabled || WindowState == WindowState.Minimized ||
            alerting || previewing || pressPoint.HasValue || singleClick.IsEnabled ||
            sprite.ContextMenu.IsOpen || tray.ContextMenuStrip.Visible) return false;
        // Includes timer settings, character gallery and chat/settings windows.
        foreach (Window window in OwnedWindows) if (window != actionCue && window.IsVisible) return false;
        return true;
    }

    private void CancelIdleAnimation()
    {
        if (idleAnimator != null) idleAnimator.Cancel();
    }

    private bool PlayEntrance()
    {
        if (idleAnimator == null || appearance.Character.Entry == null || !CanPlayIdleAnimation()) return false;
        return idleAnimator.PlayNow(PetIdleClip.Entrance(appearance));
    }

    private void QueueEntrance()
    {
        var requested = appearance;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
        {
            if (appearance == requested) PlayEntrance();
        }));
    }

    private bool SetStartupEntrance(bool value)
    {
        bool previous = startupEntrance;
        startupEntrance = value;
        if (SavePreferences()) return true;
        startupEntrance = previous;
        return false;
    }

    private void PreviewIdleAction(PetIdleAction action)
    {
        PetAppearance requestedAppearance = appearance;
        // Let the menu close before checking whether the pet is free to animate.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
        {
            // A queued menu command must not leak into a newly selected appearance.
            if (idleAnimator != null && appearance == requestedAppearance &&
                appearance.IdleActions.Contains(action) && CanPlayIdleAnimation() && idleAnimator.PlayNow(action.Clip))
                lastIdleAction = action;
        }));
    }

    private bool SetIdleAnimationEnabled(bool enabled)
    {
        bool previous = idleAnimationEnabled;
        idleAnimationEnabled = enabled;
        bool saved = SavePreferences();
        if (!saved) idleAnimationEnabled = previous;
        if (saved && idleAnimator != null) idleAnimator.Configure(idleAnimationEnabled, idleMinimumMinutes, idleMaximumMinutes);
        UpdateIdleChecks();
        return saved;
    }

    private bool SetIdleAnimationInterval(int minimum, int maximum)
    {
        if (!PetIdleAnimator.IsValidInterval(minimum, maximum)) return false;
        int previousMin = idleMinimumMinutes, previousMax = idleMaximumMinutes;
        idleMinimumMinutes = minimum; idleMaximumMinutes = maximum;
        if (!SavePreferences()) { idleMinimumMinutes = previousMin; idleMaximumMinutes = previousMax; return false; }
        if (idleAnimator != null) idleAnimator.Configure(idleAnimationEnabled, minimum, maximum);
        UpdateIdleChecks();
        return true;
    }

    private void UpdateIdleChecks()
    {
        idleItem.IsChecked = trayIdle.Checked = idleAnimationEnabled;
        string range = idleMinimumMinutes == idleMaximumMinutes ? idleMinimumMinutes + " 分钟" : idleMinimumMinutes + "–" + idleMaximumMinutes + " 分钟";
        idleItem.ToolTip = "随机等待 " + range + "，再随机播放当前立绘的动作；在设置面板中可修改间隔。";
        trayIdle.ToolTipText = (string)idleItem.ToolTip;
        if (animationSettingsPanel != null) animationSettingsPanel.SetEnabledState(idleAnimationEnabled);
        if (idleMenuAppearance == appearance) return;
        idleMenuAppearance = appearance;
        entryItem.IsEnabled = trayEntry.Enabled = appearance.Character.Entry != null;
        if (animationSettingsPanel != null) PopulateActionChoices();
        actionsItem.Items.Clear();
        while (trayActions.DropDownItems.Count > 0)
        {
            var old = trayActions.DropDownItems[0];
            trayActions.DropDownItems.RemoveAt(0);
            old.Dispose();
        }
        bool available = appearance.SupportsIdleAnimation;
        actionsItem.Header = trayActions.Text = available ? "动作预览" : "动作预览（暂无适配动作）";
        actionsItem.IsEnabled = trayActions.Enabled = available;
        foreach (PetIdleAction action in appearance.IdleActions)
        {
            var selected = action;
            var item = new MenuItem { Header = selected.Label };
            item.Click += delegate { PreviewIdleAction(selected); };
            actionsItem.Items.Add(item);
            var trayItem = new Forms.ToolStripMenuItem(selected.Label, null, delegate { PreviewIdleAction(selected); });
            trayItem.ForeColor = trayActions.Owner.ForeColor;
            trayActions.DropDownItems.Add(trayItem);
        }
    }

    private void PopulateActionChoices()
    {
        animationSettingsPanel.SetActions(appearance, action => !disabledIdleActions.Contains(action.Id), SetActionIncluded);
    }
}
