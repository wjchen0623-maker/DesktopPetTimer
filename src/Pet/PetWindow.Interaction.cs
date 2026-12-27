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
        // The pet is still reachable when the whole invitation is covered.
        // Explicit timer commands continue to open settings directly.
        if (fromClick && chat != null && chat.TryActivateOpening()) return;
        // Hide the conversation before restoring any alert-suspended windows.
        // Its session stays alive, but later replies must not reopen it here.
        if (chat != null) chat.Conceal();
        CloseThoughtPreview();
        CloseReminderPreview();
        StopAlert();
        // Only a deliberate request to edit the next timer extends the hold until the dialog closes.
        alertHoldTimer.Stop();
        if (settingsDialog != null)
        {
            settingsDialog.Activate();
            return;
        }
        // Reuse the configured interval, never the time remaining at expiry or the saved default.
        TimeSpan initial = deadline.HasValue || holdingAfterAlert ? lastDuration : defaultDuration;
        var dialog = new TimerDialog(initial, deadline.HasValue, alwaysOnTop, playSound,
            SetLayer, delegate(bool value) { playSound = value; SavePreferences(); }, OpenAppearance,
            CurrentAlertEffect, SetEffect, PreviewEffect, defaultDuration, SetDefaultDuration,
            OpenReminders, ReminderSummary, appearance.Character,
            new LoginStartup(), alertHoldSeconds, SetAlertHoldSeconds) { Owner = this, Topmost = Topmost };
        settingsDialog = dialog;
        PetDialogPlacement.Place(dialog, ChatAnchor());
        AttachFollowPlacement(dialog);
        AttachSettingsClickBridge(dialog);
        dialog.Closed += delegate
        {
            if (settingsDialog == dialog) settingsDialog = null;
            CancelAlertHold();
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
        catch { settingsDialog = null; CancelAlertHold(); ApplyLayer(); CancelClickGesture(); throw; }
    }

    private void AttachFollowPlacement(Window dialog)
    {
        // Coalesce drag/resize notifications after layout; do not poll or rebuild
        // the dialog, so entered duration, expansion and keyboard focus survive.
        DispatcherOperation pending = null;
        bool closed = false;
        Point previousPosition = new Point(Left, Top);
        double previousWidth = Width;
        Action queue = delegate
        {
            if (closed || (pending != null && pending.Status == DispatcherOperationStatus.Pending)) return;
            pending = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                pending = null;
                if (closed || !dialog.IsVisible) return;
                Point? follow = null;
                if (dialog is AppearanceDialog)
                {
                    // Rebase at the actual clamped edge on each move. Reversing direction
                    // then moves the room immediately, even after dragging past that edge.
                    var current = new Point(Left, Top);
                    Vector delta = current - previousPosition;
                    bool resized = Width != previousWidth;
                    follow = new Point(resized || delta.X == 0 ? dialog.Left : double.NaN,
                        dialog.Top + (resized ? 0 : delta.Y));
                    previousPosition = current;
                    previousWidth = Width;
                }
                PetDialogPlacement.Place(dialog, ChatAnchor(), follow);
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
        if (appearanceDialog != null)
        {
            appearanceDialog.Activate();
            return;
        }
        if (chat != null && chat.BackupBusy)
        {
            DialogTheme.Message(this, "聊天", "请等当前备份或同步结束后再切换角色。");
            return;
        }
        CancelIdleAnimation();
        var dialog = new AppearanceDialog(appearance, ApplyRoomAppearance, characters, startupEntrance, SetStartupEntrance,
            RememberedLook, new ChatRoleOrder(new ChatStorage(ChatFolder)))
        {
            Owner = this, Topmost = Topmost
        };
        dialog.RoleOrderChanged += delegate
        {
            if (dialogRoles != null) ((ChatRoleSidebar)dialogRoles.Content).RefreshOrder();
        };
        RefreshIdleInterval();
        animationSettingsPanel = new IdleAnimationSettingsPanel(idleAnimationEnabled, idleMinimumMinutes, idleMaximumMinutes,
            SetIdleAnimationEnabled, SetIdleAnimationInterval);
        PopulateActionChoices();
        dialog.AddScaleSettings(scalePercent, SetScalePercent, wheelScalingEnabled, SetWheelScalingEnabled);
        dialog.AddPlaybackSettings(animationSettingsPanel, appearance.Character, CurrentAlertEffect, SetEffect, PreviewEffect);
        // Measure the complete dialog and observe the initial layout before Show returns.
        PetDialogPlacement.Place(dialog, ChatAnchor());
        AttachFollowPlacement(dialog);
        dialog.Closed += delegate
        {
            if (appearanceDialog == dialog) { appearanceDialog = null; animationSettingsPanel = null; }
            ApplyLayer();
        };
        appearanceDialog = dialog;
        try { dialog.Show(); }
        catch { appearanceDialog = null; animationSettingsPanel = null; throw; }
    }

    private void AttachRoleSidebar(ContextMenu menu)
    {
        ChatRoleSidebar sidebar = null;
        Action collapse = delegate
        {
            if (sidebar == null) return;
            ((DockPanel)sidebar.Parent).Children.Remove(sidebar);
            sidebar = null;
        };
        menu.Closed += delegate { collapse(); };
        menu.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || sidebar == null) return;
            e.Handled = true;
            if (!sidebar.CancelDrag()) collapse();
        };
        menu.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
        {
            var avatar = e.OriginalSource as Button;
            if (avatar == null || avatar != menu.Template.FindName("RoleButton", menu)) return;
            e.Handled = true;
            if (sidebar != null) { collapse(); return; }

            var panels = (DockPanel)menu.Template.FindName("MenuPanels", menu);
            var store = new ChatRoleOrder(new ChatStorage(ChatFolder));
            sidebar = new ChatRoleSidebar(avatar, AvailableChatCharacters(), appearance.Character.id, store, delegate(ChatCharacter choice)
            {
                if (choice.Id == appearance.Character.id) { collapse(); return; }
                menu.IsOpen = false;
                if (chat != null && chat.BackupBusy)
                {
                    DialogTheme.Message(this, "切换角色", "请等当前备份或同步结束后再切换角色。");
                    return;
                }
                ApplyRoomAppearance(RememberedLook(choice.Pack));
            });
            bool left = menu.PointToScreen(new Point(menu.ActualWidth / 2, 0)).X < PointToScreen(new Point(ActualWidth / 2, 0)).X;
            sidebar.Visibility = Visibility.Visible;
            sidebar.Position(left, ChatRoleSidebar.PreferredWidth, menu.ActualHeight);
            panels.Children.Insert(0, sidebar);
            sidebar.Roles.ScrollIntoView(sidebar.Roles.SelectedItem);
        }));
    }

    private void ApplyRoomAppearance(PetAppearance look)
    {
        var previous = chat;
        bool? mode = previous == null ? null : previous.VisibleChatMode;
        SetAppearance(look);
        if (mode.HasValue && previous != chat)
        {
            EnsureChatController();
            chat.ResumeInMode(mode.Value);
            if (appearanceDialog != null) appearanceDialog.Activate();
        }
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
            DialogTheme.Message(this, "聊天", e is ChatException ? e.Message : "聊天模块未能打开，请检查本地数据目录是否可读写。");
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
