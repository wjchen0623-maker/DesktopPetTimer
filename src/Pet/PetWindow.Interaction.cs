using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed partial class PetWindow
{
    private void BeginPress(object sender, MouseButtonEventArgs e)
    {
        CancelIdleAnimation();
        alertPress = alerting || previewing || reminderShowing || reminderPreviewing;
        if (alertPress) CancelClickGesture();
        chatPress = !alertPress && clickGesture.Begin(e.Timestamp, PointToScreen(e.GetPosition(this)));
        singleClick.Stop();
        pressPoint = e.GetPosition(this);
        ((Image)sender).CaptureMouse();
        e.Handled = true;
    }

    private void MovePet(object sender, MouseEventArgs e)
    {
        if (!pressPoint.HasValue || e.LeftButton != MouseButtonState.Pressed) return;
        Vector delta = e.GetPosition(this) - pressPoint.Value;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        CancelClickGesture();
        chatPress = false;
        alertPress = false;
        pressPoint = null;
        ((Image)sender).ReleaseMouseCapture();
        DragMove();
    }

    private void EndPress(object sender, MouseButtonEventArgs e)
    {
        if (!pressPoint.HasValue) return;
        bool startChat = chatPress;
        bool acknowledge = alertPress || alerting || previewing || reminderShowing || reminderPreviewing;
        chatPress = false;
        alertPress = false;
        pressPoint = null;
        ((Image)sender).ReleaseMouseCapture();
        e.Handled = true;
        // This gesture only acknowledges the reminder, even if a preview expired
        // between mouse-down and mouse-up. It must not seed another double click.
        if (acknowledge)
        {
            CancelClickGesture();
            if (reminderPreviewing) CloseReminderPreview();
            else if (reminderShowing) AcknowledgeReminder();
            else StopAlert();
            return;
        }
        if (startChat) OpenChatFromClick();
        else singleClick.Start();
    }

    private void CancelClickGesture()
    {
        singleClick.Stop();
        clickGesture.Cancel();
    }

    private void OpenChatFromClick()
    {
        OpenChat(false);
    }

    private void OpenSettings() { OpenSettings(false); }

    private void OpenSettings(bool fromClick)
    {
        CancelIdleAnimation();
        singleClick.Stop();
        if (!fromClick) clickGesture.Cancel();
        // Hide the conversation before restoring any alert-suspended windows.
        // Its session stays alive, but later replies must not reopen it here.
        if (chat != null) chat.Conceal();
        CloseThoughtPreview();
        CloseReminderPreview();
        StopAlert();
        if (settingsDialog != null)
        {
            settingsDialog.Activate();
            return;
        }
        animationSettingsPanel = new IdleAnimationSettingsPanel(idleAnimationEnabled, idleMinimumMinutes, idleMaximumMinutes,
            SetIdleAnimationEnabled, SetIdleAnimationInterval);
        PopulateActionChoices();
        var dialog = new TimerDialog(deadline.HasValue ? lastDuration : defaultDuration, deadline.HasValue, alwaysOnTop, playSound,
            SetLayer, delegate(bool value) { playSound = value; SavePreferences(); }, OpenAppearance,
            alertEffect, SetEffect, PreviewEffect, scalePercent, SetScalePercent,
            wheelScalingEnabled, SetWheelScalingEnabled, defaultDuration, SetDefaultDuration, animationSettingsPanel,
            settingsExpandedByDefault, SetSettingsExpandedDefault, OpenReminders, ReminderSummary) { Owner = this, Topmost = Topmost };
        settingsDialog = dialog;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        PositionNearPet(dialog);
        AttachFollowPlacement(dialog);
        AttachSettingsClickBridge(dialog);
        dialog.Closed += delegate
        {
            if (settingsDialog == dialog) { settingsDialog = null; animationSettingsPanel = null; }
            CancelClickGesture();
            if (dialog.Accepted)
            {
                if (dialog.Duration.HasValue) StartCountdown(dialog.Duration.Value);
                else
                {
                    deadline = null;
                    refresh.Stop();
                    digits.Text = "00:00:00";
                    tray.Text = "甜梦计时 · 双击设置";
                }
            }
            ApplyLayer();
        };
        try { dialog.ShowModeless(); }
        catch { settingsDialog = null; animationSettingsPanel = null; CancelClickGesture(); throw; }
    }

    private void PositionNearPet(Window dialog)
    {
        PetChatAnchor anchor = ChatAnchor();
        Rect work = anchor.WorkArea;
        Rect room = work;
        room.Inflate(-8, -8);
        double width = Math.Min(dialog.Width, room.Width);
        double x = LeftNearPet(anchor.Body, room, width);
        if (dialog is ReminderDialog)
        {
            // Keep a clickable strip of the timer exposed, in either opening order.
            // Derive both slots from the pet so activating a sibling never moves it.
            const double exposed = 48;
            double timerWidth = Math.Min(TimerDialog.PreferredWidth, room.Width);
            double timerX = LeftNearPet(anchor.Body, room, timerWidth);
            double leftEnd = timerX + timerWidth - exposed, rightStart = timerX + exposed;
            if (x + width > leftEnd && x < rightStart)
            {
                double leftSpace = leftEnd - room.Left, rightSpace = room.Right - rightStart;
                bool useLeft = x + width - leftEnd <= rightStart - x;
                if (leftSpace < width || rightSpace < width) useLeft = leftSpace >= rightSpace;
                width = Math.Min(width, useLeft ? leftSpace : rightSpace);
                x = useLeft ? leftEnd - width : rightStart;
            }
        }
        dialog.MaxWidth = width;
        dialog.MaxHeight = Math.Max(100, work.Height - 24);
        double height = dialog.ActualHeight;
        if (height <= 0)
        {
            var content = (FrameworkElement)dialog.Content;
            content.Measure(new Size(width, dialog.MaxHeight));
            height = content.DesiredSize.Height;
        }
        double y = Math.Max(room.Top, Math.Min(anchor.Head.Y - 40, room.Bottom - height));
        if (double.IsNaN(dialog.Left) || Math.Abs(dialog.Left - x) > .5) dialog.Left = x;
        if (double.IsNaN(dialog.Top) || Math.Abs(dialog.Top - y) > .5) dialog.Top = y;
    }

    private static double LeftNearPet(Rect body, Rect room, double width)
    {
        double beside = body.Right + 12;
        if (beside + width > room.Right) beside = body.Left - width - 12;
        return Math.Max(room.Left, Math.Min(beside, room.Right - width));
    }

    private void AttachFollowPlacement(Window dialog)
    {
        // Coalesce drag/resize notifications after layout; do not poll or rebuild
        // the dialog, so entered duration, expansion and keyboard focus survive.
        DispatcherOperation pending = null;
        bool closed = false;
        Action queue = delegate
        {
            if (closed || (pending != null && pending.Status == DispatcherOperationStatus.Pending)) return;
            pending = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                pending = null;
                if (!closed && dialog.IsVisible) PositionNearPet(dialog);
            }));
        };
        EventHandler moved = delegate { queue(); };
        SizeChangedEventHandler sized = delegate { queue(); };
        RoutedEventHandler loaded = delegate { queue(); };
        LocationChanged += moved;
        SizeChanged += sized;
        sprite.SizeChanged += sized;
        dialog.SizeChanged += sized;
        dialog.Loaded += loaded;
        dialog.Closed += delegate
        {
            closed = true;
            LocationChanged -= moved;
            SizeChanged -= sized;
            sprite.SizeChanged -= sized;
            dialog.SizeChanged -= sized;
            dialog.Loaded -= loaded;
            if (pending != null) pending.Abort();
        };
    }

    private void AttachSettingsClickBridge(TimerDialog dialog)
    {
        // Small screens can force the popup over the original click point. Recognize the
        // second click there before it reaches a button/text box in the new window.
        bool completing = false, moved = false;
        Point down = new Point();
        dialog.PreviewMouseDown += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) { CancelClickGesture(); return; }
            Point point = dialog.PointToScreen(e.GetPosition(dialog));
            bool match = clickGesture.IsContinuation(e.Timestamp, point);
            CancelClickGesture();
            if (!match) return;
            completing = true; moved = false; down = point;
            e.Handled = true;
            dialog.CaptureMouse();
        };
        dialog.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
        {
            if (!completing) return;
            Point point = dialog.PointToScreen(e.GetPosition(dialog));
            var size = Forms.SystemInformation.DragSize;
            if (Math.Abs(point.X - down.X) > size.Width / 2.0 || Math.Abs(point.Y - down.Y) > size.Height / 2.0) moved = true;
        };
        dialog.PreviewMouseUp += delegate(object sender, MouseButtonEventArgs e)
        {
            if (!completing || e.ChangedButton != MouseButton.Left) return;
            completing = false;
            dialog.ReleaseMouseCapture();
            e.Handled = true;
            if (!moved) OpenChatFromClick();
        };
        dialog.LostMouseCapture += delegate { completing = false; };
        dialog.PreviewKeyDown += delegate { CancelClickGesture(); };
    }

    private void OpenAppearance()
    {
        if (chat != null && chat.BackupBusy)
        {
            MessageBox.Show(this, "请等当前备份或同步结束后再切换角色。", "聊天", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CancelIdleAnimation();
        if (appearanceDialog != null)
        {
            appearanceDialog.Activate();
            return;
        }
        appearanceDialog = new AppearanceDialog(appearance, SetAppearance,characters,startupEntrance,SetStartupEntrance)
        {
            Owner = (Window)settingsDialog ?? this
        };
        try { appearanceDialog.ShowDialog(); }
        finally { appearanceDialog = null; ApplyLayer(); }
    }

    private void OpenChat(bool configure)
    {
        CloseThoughtPreview();
        CloseReminderPreview();
        CancelIdleAnimation();
        CancelClickGesture();
        // All chat entry points replace timer settings, including tray/right-click.
        // Closing an unsubmitted dialog must not start or stop a countdown.
        if (settingsDialog != null) settingsDialog.Close();
        try
        {
            EnsureChatController();
            if (configure) chat.OpenSettings();
            else chat.Open();
        }
        catch (Exception e)
        {
            MessageBox.Show(this, e is ChatException ? e.Message : "聊天模块未能打开，请检查本地数据目录是否可读写。",
                "聊天", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private PetChatAnchor ChatAnchor()
    {
        var presentation = PresentationSource.FromVisual(this);
        Matrix fromDevice = presentation == null ? Matrix.Identity : presentation.CompositionTarget.TransformFromDevice;
        var display = Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
        Point bodyTop = fromDevice.Transform(sprite.PointToScreen(new Point(0, 0)));
        Point bodyBottom = fromDevice.Transform(sprite.PointToScreen(new Point(sprite.ActualWidth, sprite.ActualHeight)));
        Point headAnchor = idleFrame != null && idleFrame.Head.HasValue ? idleFrame.Head.Value : appearance.Head;
        Point head = fromDevice.Transform(sprite.PointToScreen(new Point(sprite.ActualWidth * headAnchor.X, sprite.ActualHeight * headAnchor.Y)));
        return new PetChatAnchor
        {
            Body = new Rect(bodyTop, bodyBottom), Head = head, Topmost = Topmost,
            WorkArea = new Rect(fromDevice.Transform(new Point(display.Left, display.Top)), fromDevice.Transform(new Point(display.Right, display.Bottom)))
        };
    }

}
