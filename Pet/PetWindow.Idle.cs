using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed partial class PetWindow
{
    private PetIdleAnimator idleAnimator;
    private bool idleAnimationEnabled = true;
    private MenuItem idleItem, actionsItem;
    private Forms.ToolStripMenuItem trayIdle, trayActions;
    private readonly Random idleRandom = new Random();
    private PetIdleAction lastIdleAction;
    private PetAppearance idleMenuAppearance;

    private void InitializeIdleAnimation()
    {
        if (idleAnimator != null) return;
        idleAnimator = new PetIdleAnimator(CanPlayIdleAnimation, SelectIdleClip,
            delegate(PetAnimationFrame frame)
            {
                PetAppearance.ArrangeImage(frame.Image, frame.Screen, sprite, screen, digits, 280, 420, 10);
            }, delegate { appearance.Arrange(sprite, screen, digits, 280, 420, 10); });
        idleAnimator.Enabled = idleAnimationEnabled;
    }

    private PetIdleClip SelectIdleClip()
    {
        var action = PetIdleAction.Pick(appearance.IdleActions, idleRandom, lastIdleAction);
        if (action == null) return null;
        lastIdleAction = action;
        return action.Clip;
    }

    private bool CanPlayIdleAnimation()
    {
        if (!appearance.SupportsIdleAnimation || !IsVisible || !IsEnabled || WindowState == WindowState.Minimized ||
            alerting || previewing || pressPoint.HasValue || singleClick.IsEnabled ||
            sprite.ContextMenu.IsOpen || tray.ContextMenuStrip.Visible) return false;
        // Includes timer settings, character gallery and chat/settings windows.
        foreach (Window window in OwnedWindows) if (window.IsVisible) return false;
        return true;
    }

    private void CancelIdleAnimation()
    {
        if (idleAnimator != null) idleAnimator.Cancel();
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

    private void SetIdleAnimationEnabled(bool enabled)
    {
        idleAnimationEnabled = enabled;
        if (idleAnimator != null) idleAnimator.Enabled = enabled;
        UpdateIdleChecks();
        SavePreferences();
    }

    private void UpdateIdleChecks()
    {
        idleItem.IsChecked = trayIdle.Checked = idleAnimationEnabled;
        if (idleMenuAppearance == appearance) return;
        idleMenuAppearance = appearance;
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
}
