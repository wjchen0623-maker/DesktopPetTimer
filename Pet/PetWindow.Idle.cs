using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed partial class PetWindow
{
    private PetIdleAnimator idleAnimator;
    private bool idleAnimationEnabled = true;
    private MenuItem idleItem, waveItem;
    private Forms.ToolStripMenuItem trayIdle, trayWave;

    private void InitializeIdleAnimation()
    {
        if (idleAnimator != null) return;
        idleAnimator = new PetIdleAnimator(CanPlayIdleAnimation, delegate { return PetIdleClip.Wave; },
            delegate(PetAnimationFrame frame)
            {
                PetAppearance.ArrangeImage(frame.Image, frame.Screen, sprite, screen, digits, 280, 420, 10);
            }, delegate { appearance.Arrange(sprite, screen, digits, 280, 420, 10); });
        idleAnimator.Enabled = idleAnimationEnabled;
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

    private void PreviewWave()
    {
        // Let the menu close before checking whether the pet is free to animate.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
        {
            if (idleAnimator != null) idleAnimator.PlayNow();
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
        waveItem.IsEnabled = trayWave.Enabled = appearance.SupportsIdleAnimation;
    }
}
