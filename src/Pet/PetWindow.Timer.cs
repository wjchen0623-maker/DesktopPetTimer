using System;
using System.Linq;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed partial class PetWindow
{
    private readonly DispatcherTimer alertHoldTimer = new DispatcherTimer();
    private int alertHoldSeconds;
    private bool holdingAfterAlert;

    private void CancelAlertHold()
    {
        alertHoldTimer.Stop();
        holdingAfterAlert = false;
    }

    private void FinishAlertHold()
    {
        // Allow a click that began inside the interval to finish the single/double-click decision.
        if (pressPoint.HasValue || singleClick.IsEnabled)
        {
            alertHoldTimer.Interval = TimeSpan.FromMilliseconds(SingleClickDelayMilliseconds);
            return;
        }
        CancelAlertHold();
        ApplyLayer();
    }

    private void StartCountdown(TimeSpan duration)
    {
        StopAlert();
        if (holdingAfterAlert) { CancelAlertHold(); ApplyLayer(); }
        lastDuration = duration;
        SetDeadline(DateTimeOffset.UtcNow + duration);
    }

    private void SetDeadline(DateTimeOffset until)
    {
        refresh.Stop();
        deadline = until;
        UpdateCountdown();
        if (deadline.HasValue) refresh.Start();
    }

    // The display rounds up. Schedule the next change from the absolute deadline
    // each time so dispatcher delays do not accumulate across a long countdown.
    internal static TimeSpan NextCountdownTick(TimeSpan remaining)
    {
        long ticks = (remaining.Ticks - 1) % TimeSpan.TicksPerSecond + 1;
        return TimeSpan.FromMilliseconds(Math.Ceiling(ticks / (double)TimeSpan.TicksPerMillisecond));
    }

    internal static string FormatRemaining(TimeSpan remaining)
    {
        int seconds = Math.Max(0, (int)Math.Ceiling(remaining.TotalSeconds));
        return string.Format("{0:00}:{1:00}:{2:00}", seconds / 3600, seconds / 60 % 60, seconds % 60);
    }

    private void UpdateCountdown()
    {
        if (!deadline.HasValue) return;

        TimeSpan remaining = deadline.Value - DateTimeOffset.UtcNow;
        string formatted = FormatRemaining(remaining);
        if (digits.Text != formatted)
        {
            digits.Text = formatted;
            tray.Text = "甜梦计时 · 剩余 " + formatted;
        }
        if (remaining > TimeSpan.Zero)
        {
            refresh.Interval = NextCountdownTick(remaining);
            return;
        }

        deadline = null;
        refresh.Stop();
        previewTimer.Stop();
        previewing = false;
        CancelAlertHold();
        alerting = true;
        if (settingsDialog != null) settingsDialog.CountdownEnded();
        CloseReminderPreview();
        CancelClickGesture();
        if (chat != null) chat.SetAlertActive(true);
        RestoreForAlert();
        tray.Text = "甜梦计时 · 时间到";
        StartVisuals();
        if (playSound) SystemSounds.Exclamation.Play();
        tray.ShowBalloonTip(10000, "甜梦计时 · 时间到", "计时已结束。点击桌宠或此通知即可确认。", Forms.ToolTipIcon.Info);
    }

    private PetAlertEffect displayedEffect;

    private void StartVisuals()
    {
        CloseThoughtPreview();
        CancelIdleAnimation();
        StopVisuals();
        var effect = ResolveVisualEffect();
        if (effect == null) return;
        glowSprite.Source = appearance.Image;
        glowSprite.Width = sprite.Width; glowSprite.Height = sprite.Height;
        Canvas.SetLeft(glowSprite, Canvas.GetLeft(sprite)); Canvas.SetTop(glowSprite, Canvas.GetTop(sprite));
        glowSprite.Visibility = Visibility.Visible;
        displayedEffect = effect;
        glow.Color = effect.Glow;
        flash.Background = effect.Dial;
        var pulse = new DoubleAnimation(0.15, 0.95, TimeSpan.FromMilliseconds(800))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        flash.BeginAnimation(OpacityProperty, pulse);
        glow.BeginAnimation(DropShadowEffect.OpacityProperty, pulse);
        effectsWindow = new AlertEffectsWindow(this,
            delegate { return new Rect(Canvas.GetLeft(sprite), Canvas.GetTop(sprite), sprite.Width, sprite.Height); },
            effect, delegate { return ScaleFactor; }, appearance.AlertOutline);
        effectsWindow.Closed += delegate { effectsWindow = null; };
        effectsWindow.Show();
        // Showing an owned effect can also reorder its owner; keep the pair together.
        ApplyLayer(true);
    }

    private void StopVisuals()
    {
        displayedEffect = null;
        flash.BeginAnimation(OpacityProperty, null);
        glow.BeginAnimation(DropShadowEffect.OpacityProperty, null);
        glowSprite.Visibility = Visibility.Hidden;
        glowSprite.Source = null;
        if (effectsWindow == null) return;
        effectsWindow.Close();
        effectsWindow = null;
    }

    private PetAlertEffect CurrentAlertEffect
    {
        get
        {
            string id;
            var role = appearance.Character;
            selectedEffects.TryGetValue(role.id, out id);
            return role.AlertEffects.FirstOrDefault(e => e.id == id) ?? role.AlertEffects[0];
        }
    }

    private void RefreshEffectPickers()
    {
        var role = appearance.Character;
        var effect = CurrentAlertEffect;
        if (settingsDialog != null) settingsDialog.ShowAlertEffects(role, effect);
        if (appearanceDialog != null) appearanceDialog.ShowAlertEffects(role, effect);
    }

    private void SetEffect(PetAlertEffect selected)
    {
        var role = appearance.Character;
        if (!role.AlertEffects.Contains(selected) || selected == CurrentAlertEffect) return;
        selectedEffects[role.id] = selected.id;
        RefreshEffectPickers();
        SavePreferences();
        if (AlertRaised) StartVisuals();
        if (reminderPreview != null) RefreshPreviewText();
    }

    private void PreviewEffect()
    {
        if (reminderShowing || reminderPreviewing) return;
        previewTimer.Stop();
        previewing = !alerting;
        RestoreForAlert();
        StartVisuals();
        if (previewing) previewTimer.Start();
    }

    private void StopAlert()
    {
        if (!alerting && !previewing) return;
        bool wasAlerting = alerting;
        // Pinned pets use the same brief repeat window even though their layer never changes.
        if (wasAlerting && alertHoldSeconds > 0)
        {
            holdingAfterAlert = true;
            alertHoldTimer.Interval = TimeSpan.FromSeconds(alertHoldSeconds);
            alertHoldTimer.Start();
        }
        alerting = false;
        previewing = false;
        previewTimer.Stop();
        if (!reminderShowing && !reminderPreviewing) StopVisuals();
        else RefreshReminderEffect();
        ApplyLayer();
        if (wasAlerting) tray.Text = "甜梦计时 · 双击设置";
        if (wasAlerting && chat != null) chat.SetAlertActive(false);
        Dispatcher.BeginInvoke(new Action(CheckReminders));
    }

}
