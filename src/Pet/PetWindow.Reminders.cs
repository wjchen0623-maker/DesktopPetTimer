using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using System.Media;

internal sealed partial class PetWindow
{
    private ReminderStore reminderStore;
    private List<ReminderEvent> reminderEvents = new List<ReminderEvent>();
    private DispatcherTimer reminderTimer;
    private DispatcherOperation clockRecheck;
    private ReminderBubbleWindow reminderBubble;
    private ReminderDialog reminderDialog;
    private ReminderBubbleWindow reminderPreview;
    private bool reminderPreviewing;
    private ReminderOccurrence previewOccurrence;
    private ReminderOccurrence reminderOccurrence;
    private readonly ReminderQueue reminderQueue = new ReminderQueue();
    private readonly ReminderLinePicker reminderLines = new ReminderLinePicker();
    private readonly ReminderLinePicker previewLines = new ReminderLinePicker();
    private bool reminderShowing;

    private string ReminderFolder { get { return Path.GetDirectoryName(Path.GetFullPath(preferencesPath)); } }

    private void InitializeReminders()
    {
        if (reminderStore != null) return;
        reminderStore = new ReminderStore(ReminderFolder);
        if (source != null) source.AddHook(ReminderClockMessage);
        try
        {
            reminderEvents = reminderStore.Load();
            if (!reminderStore.ReadOnly) reminderStore.RefreshMirrors(reminderEvents);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        LocationChanged += delegate { PositionBubbleWindow(reminderBubble ?? reminderPreview); PositionReminderBadge(); };
        SizeChanged += delegate { PositionBubbleWindow(reminderBubble ?? reminderPreview); PositionReminderBadge(); };
        reminderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        reminderTimer.Tick += delegate { CheckReminders(); };
        reminderTimer.Start();
        // 启动时补上关机或休眠期间错过的提醒：每条约只弹最近一条。
        CheckReminders();
    }

    private IntPtr ReminderClockMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int timeChanged = 0x001E, powerBroadcast = 0x0218;
        const int resumeCritical = 6, resumeSuspend = 7, resumeAutomatic = 18;
        long reason = wParam.ToInt64();
        bool resumed = message == powerBroadcast && (reason == resumeAutomatic || reason == resumeSuspend || reason == resumeCritical);
        if ((message == timeChanged || resumed) && clockRecheck == null)
        {
            clockRecheck = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                clockRecheck = null;
                TimeZoneInfo.ClearCachedData();
                if (deadline.HasValue) SetDeadline(deadline.Value);
                CheckReminders();
                if (reminderDialog != null) reminderDialog.RefreshList();
            }));
        }
        return IntPtr.Zero;
    }

    /// <summary>每轮检查全部日程，预览、角色和提醒效果不参与调度。</summary>
    private void CheckReminders() { CheckRemindersAt(DateTimeOffset.UtcNow); }

    private void CheckRemindersAt(DateTimeOffset now)
    {
        if (reminderStore == null) return;
        if (reminderOccurrence != null && !reminderOccurrence.Event.Important && reminderStore.QuietHours.Contains(now, TimeZoneInfo.Local)) EndReminder();
        if (reminderDialog == null && reminderStore.RefreshStudy(reminderEvents, now.LocalDateTime)
            && reminderOccurrence != null && ReminderStore.Study(reminderOccurrence.Event)
            && !reminderEvents.Contains(reminderOccurrence.Event)) EndReminder();
        int before = reminderEvents.Count;
        long historyBefore = reminderStore.HistoryRevision;
        reminderStore.ArchiveEnded(reminderEvents, reminderOccurrence == null ? null : reminderOccurrence.Event, now, TimeZoneInfo.Local, reminderQueue);
        if (reminderDialog != null)
        {
            if (before != reminderEvents.Count || historyBefore != reminderStore.HistoryRevision) reminderDialog.RefreshList();
            else reminderDialog.RefreshIfExpired(now);
            reminderDialog.SetHistoryError(reminderStore.HistoryError);
        }
        if (settingsDialog != null) settingsDialog.RefreshReminderSummary();
        if (alerting || pressPoint.HasValue || studyBusy || (reminderBubble != null && reminderBubble.IsMouseCaptureWithin)) return;
        bool resumed;
        var occurrence = reminderQueue.Select(reminderEvents, reminderOccurrence, now, TimeZoneInfo.Local,
            reminderStore.QuietHours, out resumed);
        if (occurrence == reminderOccurrence)
        {
            if (occurrence != null)
            {
                var refreshed = ReminderSchedule.Refresh(occurrence, now, TimeZoneInfo.Local);
                if (refreshed.Message != occurrence.Message || refreshed.Detail != occurrence.Detail ||
                    refreshed.Heading != occurrence.Heading || refreshed.Phase != occurrence.Phase)
                {
                    reminderOccurrence = refreshed;
                    reminderBubble.SetText(refreshed.Heading, ReminderMessage(refreshed), refreshed.Detail, false);
                    RefreshReminderEffect();
                }
            }
            if (reminderBubble != null || reminderBadge != null || reminderEvents.Exists(item => item.PendingCard.HasValue))
                RefreshQueueView(now);
            return;
        }
        if (occurrence == null) { EndReminder(); RefreshQueueView(now); return; }
        ShowReminder(occurrence, now, resumed, false);
    }

    private void ShowReminder(ReminderOccurrence occurrence, DateTimeOffset now, bool resumed, bool browsing)
    {
        bool retainFocus = browsing && reminderBubble != null && reminderBubble.IsKeyboardFocusWithin;
        CloseReminderBadge();
        if (reminderPreviewing) CloseReminderPreview();
        if (previewing) StopAlert();
        if (reminderOccurrence != null && reminderOccurrence.Event != occurrence.Event)
        {
            // 每条日程独立绑定按钮，避免旧卡的点击或学习操作落在新日程上。
            var previous = reminderBubble;
            reminderBubble = null;
            if (previous != null) previous.Close();
        }
        CancelClickGesture();
        reminderOccurrence = occurrence;
        reminderShowing = true;
        RestoreForAlert();
        if (!browsing && !resumed) StartReminderVisuals();
        else RefreshReminderEffect();
        if (reminderBubble == null)
        {
            ReminderBubbleWindow bubble = null;
            bubble = new ReminderBubbleWindow(occurrence.Heading, ReminderMessage(occurrence), occurrence.Detail,
                delegate { if (reminderBubble == bubble) AcknowledgeReminder(); },
                delegate { if (reminderBubble == bubble) CompleteReminder(); },
                delegate { if (reminderBubble == bubble) SnoozeReminder(); },
                ReminderStore.Study(occurrence.Event) ? new Action<string>(op => {
                    if (reminderBubble == bubble) BubbleStudyAction(op);
                }) : null) { Owner = this, Topmost = true };
            bubble.BindQueue(delegate(ReminderEvent target) { if (reminderBubble == bubble) ChooseReminder(target); },
                delegate { if (reminderBubble == bubble) FoldReminders(); });
            bubble.Closed += delegate { if (reminderBubble == bubble) { reminderBubble = null; EndReminder(); } };
            bubble.SizeChanged += delegate { PositionBubbleWindow(bubble); };
            reminderBubble = bubble;
            PositionBubbleWindow(bubble);
            bubble.Show();
        }
        else RefreshReminderText();
        ApplyLayer(true);
        if (!resumed)
        {
            ReminderSchedule.MarkShown(occurrence.Event, occurrence, now);
            if (reminderDialog != null) reminderDialog.RefreshPreviews(now, occurrence.Event);
            if (!PersistReminders()) reminderBubble.ShowSaveError(reminderStore.SaveError);
        }
        RefreshQueueView(now);
        if (retainFocus) reminderBubble.RestoreNavigationFocus();
    }

    // 倒计时和主动选择的角色特效优先。日程场景只影响本次展示，不覆盖角色偏好。
    private PetAlertEffect ResolveVisualEffect()
    {
        var fallback = CurrentAlertEffect;
        if (alerting || previewing || (!reminderShowing && !reminderPreviewing)) return fallback;
        if (reminderPreviewing && previewHint != null) return null;
        var role = appearance.Character;
        string selected;
        if (role.AlertEffects.Length > 1 && selectedEffects.TryGetValue(role.id, out selected) && selected == fallback.id)
            return fallback;
        var item = reminderPreviewing ? previewOccurrence : reminderOccurrence;
        var result = role.Reminders.Effect(item, fallback);
        if (item != null && !ReminderStore.Study(item.Event) && result == fallback && role.alertEffects == null)
            return role.Reminders.ThemeGlow(role, CharacterTheme.Current.Style.Accent);
        return result;
    }

    private void RefreshReminderEffect()
    {
        if (!alerting && !previewing && (reminderShowing || reminderPreviewing) && displayedEffect != ResolveVisualEffect())
            StartVisuals();
    }

    private string ReminderMessage(ReminderOccurrence occurrence)
    {
        if (ReminderStore.Study(occurrence.Event)) return occurrence.Message;
        var voice = appearance.Character.Reminders.voice;
        return voice == null ? occurrence.Message : voice.Message(occurrence, occurrence == previewOccurrence ? previewLines : reminderLines);
    }

    private void RefreshReminderText()
    {
        if (reminderBubble != null && reminderOccurrence != null)
            reminderBubble.SetText(reminderOccurrence.Heading, ReminderMessage(reminderOccurrence), reminderOccurrence.Detail);
        if (reminderPreview != null && previewOccurrence != null) RefreshPreviewText();
        RefreshReminderEffect();
    }

    /// <summary>把提醒气泡放到角色头顶上方；顶部放不下时改到身体下方。</summary>
    private void PositionBubbleWindow(Window window)
    {
        if (window == null) return;
        PetChatAnchor anchor = ChatAnchor();
        Rect work = anchor.WorkArea;
        double width = window.Width > 0 ? window.Width : 300;
        double height = window.ActualHeight > 0 ? window.ActualHeight : 170;
        double x = anchor.Head.X - width / 2;
        double y = anchor.Body.Top - height - 10;
        if (y < work.Top + 8) y = anchor.Body.Bottom + 10;
        window.Left = Math.Max(work.Left + 8, Math.Min(x, work.Right - width - 8));
        window.Top = Math.Max(work.Top + 8, Math.Min(y, work.Bottom - height - 8));
    }


    private void AcknowledgeReminder() { RespondToReminder(ReminderSchedule.Acknowledge); }
    private void CompleteReminder() { RespondToReminder(ReminderSchedule.Complete); }
    private void SnoozeReminder() { SnoozeReminderWithClock(() => DateTimeOffset.UtcNow); }

    private void SnoozeReminderWithClock(Func<DateTimeOffset> clock)
    {
        var current = reminderOccurrence;
        if (current == null) return;
        var proposed = clock().AddMinutes(ReminderSchedule.DefaultSnoozeMinutes);
        var allowed = current.Event.Important ? proposed : reminderStore.QuietHours.NextAllowed(proposed,TimeZoneInfo.Local);
        if (allowed != proposed)
        {
            if (!DialogTheme.Message(reminderBubble, "稍后提醒与免打扰冲突",
                "10 分钟后处于免打扰时段。是否改到 " + allowed.LocalDateTime.ToString("M/d HH:mm") +
                " 提醒？" + (allowed.LocalDateTime > current.Event.LocalEnd ? "届时日程已经结束。" : ""), "改到免打扰结束")) return;
        }
        var answered = clock();
        // 确认框期间轮询可能仅刷新倒计时文案。仅允许回应原事件的同一次提醒。
        if (reminderOccurrence == null || reminderOccurrence.Event != current.Event ||
            reminderOccurrence.Kind != current.Kind || reminderOccurrence.Due != current.Due ||
            (allowed != proposed && allowed <= answered)) return;
        RespondToReminder(delegate(ReminderEvent evt, DateTimeOffset now)
        {
            ReminderSchedule.Snooze(evt, now, ReminderSchedule.DefaultSnoozeMinutes);
            if (allowed != proposed) evt.SnoozeUntilUtcTicks = allowed.UtcTicks;
        }, answered);
    }

    private void RespondToReminder(Action<ReminderEvent, DateTimeOffset> respond, DateTimeOffset? answered = null)
    {
        if (reminderOccurrence == null) return;
        var evt = reminderOccurrence.Event;
        var before = evt.Clone();
        respond(evt, answered ?? DateTimeOffset.UtcNow);
        if (!PersistReminders())
        {
            evt.Status = before.Status;
            evt.Muted = before.Muted;
            evt.PendingCard = before.PendingCard;
            evt.SnoozeUntilUtcTicks = before.SnoozeUntilUtcTicks;
            evt.UpdatedUtcTicks = before.UpdatedUtcTicks;
            reminderBubble.ShowSaveError(reminderStore.SaveError);
            return;
        }
        if (reminderDialog != null) reminderDialog.RefreshList();
        if (settingsDialog != null) settingsDialog.RefreshReminderSummary();
        EndReminder();
    }

    private void EndReminder()
    {
        ReminderBubbleWindow bubble = reminderBubble;
        reminderBubble = null;
        reminderOccurrence = null;
        reminderShowing = false;
        if (bubble != null)
        {
            // 先清空字段，Closed 处理器据此识别“程序关闭”而不是用户关闭。
            bubble.Close();
        }
        StopReminderVisuals();
        ApplyLayer();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CheckReminders));
    }

    private void StartReminderVisuals()
    {
        StartVisuals();
        if (playSound) SystemSounds.Exclamation.Play();
    }

    private void StopReminderVisuals()
    {
        if (alerting || previewing) return;
        StopVisuals();
    }

    private bool PersistReminders()
    {
        return reminderStore != null && reminderStore.TrySave(reminderEvents);
    }

    private void CloseReminders()
    {
        CloseReminderBadge();
        CloseReminderPreview();
        if (source != null && !source.IsDisposed) source.RemoveHook(ReminderClockMessage);
        if (clockRecheck != null) { clockRecheck.Abort(); clockRecheck = null; }
        if (reminderTimer != null) { reminderTimer.Stop(); reminderTimer = null; }
        reminderStore = null;
        ReminderBubbleWindow bubble = reminderBubble;
        reminderBubble = null;
        reminderOccurrence = null;
        reminderShowing = false;
        if (bubble != null) bubble.Close();
        if (reminderDialog != null) reminderDialog.Close();
    }

    private void OpenReminders()
    {
        CancelIdleAnimation();
        if (reminderDialog != null) { OwnedWindowLayers.ActivateOwned(reminderDialog); return; }
        var dialog = new ReminderDialog(reminderEvents, SaveReminder, DeleteReminder, DateTime.Now,
            reminderVisibleCount, SetReminderVisibleCount,
            reminderStore.HistoryForDisplay, RestoreReminder, delegate { return reminderStore.QuietHours; },
            delegate(ReminderQuietHours hours) {
                if (!reminderStore.SaveQuietHours(hours, reminderEvents)) return reminderStore.SaveError;
                CheckReminders();
                return null;
            }, OpenReminderPreview, RecordReminderResult, SkipReminder)
        {
            Owner = this,
            Topmost = Topmost
        };
        dialog.AttachBackup(reminderStore, CheckReminders);
        dialog.FollowHistory = (owner,entry) => OpenReminderFollowUp(owner,null,entry);
        reminderDialog = dialog;
        dialog.SetHistoryError(reminderStore.HistoryError);
        PetDialogPlacement.Place(dialog, ChatAnchor());
        AttachFollowPlacement(dialog);
        dialog.Closed += delegate
        {
            if (reminderDialog == dialog) reminderDialog = null;
            ApplyLayer();
        };
        dialog.Show();
    }

    private string RecordReminderResult(ReminderStore.HistoryEntry entry, string result)
    {
        if (!reminderStore.RecordResult(reminderEvents, entry, result, DateTimeOffset.Now, TimeZoneInfo.Local))
            return reminderStore.SaveError;
        if (reminderOccurrence != null && reminderOccurrence.Event.Id == entry.Event.Id &&
            !reminderEvents.Contains(reminderOccurrence.Event)) EndReminder();
        if (reminderBubble != null || reminderBadge != null) RefreshQueueView(DateTimeOffset.UtcNow);
        return null;
    }

    private string RestoreReminder(string id)
    {
        if (!reminderStore.TryRestore(reminderEvents, id, DateTimeOffset.UtcNow, TimeZoneInfo.Local))
            return "恢复失败。" + reminderStore.SaveError;
        if (settingsDialog != null) settingsDialog.RefreshReminderSummary();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CheckReminders));
        return null;
    }

    /// <summary>计时设置框里展示的“下一条日程”摘要。</summary>
    private string ReminderSummary()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        ReminderEvent next = null;
        foreach (ReminderEvent evt in reminderEvents)
        {
            if (evt == null || !evt.IsCurrent(now, TimeZoneInfo.Local)) continue;
            if (next == null || evt.LocalStart < next.LocalStart) next = evt;
        }
        if (next == null) return "暂无待办日程";
        TimeSpan remaining = ReminderSchedule.ToUtc(next.LocalStart, TimeZoneInfo.Local) - now;
        string when = next.LocalStart.ToString(remaining.TotalDays >= 1 ? "yyyy/M/d H:mm" : "M/d H:mm", CultureInfo.CurrentCulture);
        string status = remaining > TimeSpan.Zero ? ReminderSchedule.FormatTimeUntilStart(remaining) : "进行中";
        return string.Format("下一条：{0} {1}（{2}）", when, next.Title, status);
    }

    internal ReminderChatHint ReminderHint(bool upcoming, bool historical)
    {
        var hint = reminderStore == null ? null : reminderStore.FindChatHint(reminderEvents, DateTimeOffset.Now, TimeZoneInfo.Local, upcoming, historical);
        var voice = appearance.Character.Reminders.voice;
        if (hint != null && voice != null) hint.Greeting = voice.Greeting(hint, reminderLines);
        return hint;
    }

    internal bool ClaimReminderHint(ReminderChatHint hint)
    {
        return reminderStore != null && reminderStore.TryClaimHint(reminderEvents, hint, DateTimeOffset.Now, TimeZoneInfo.Local);
    }

    internal bool ReminderHintCurrent(ReminderChatHint hint)
    {
        return reminderStore != null && hint.Matches(reminderStore.FindChatHint(reminderEvents, DateTimeOffset.Now, TimeZoneInfo.Local,
            !hint.Historical, hint.Historical, hint.EventId));
    }

    /// <summary>新增或更新一条事件；返回 false 时 error 为可读原因。</summary>
    internal bool SaveReminder(ReminderEvent evt, out string error)
    {
        error = null;
        if (evt == null) { error = "事件为空。"; return false; }
        int index = reminderEvents.FindIndex(item => item.Id == evt.Id);
        ReminderEvent previous = index >= 0 ? reminderEvents[index] : null;
        if (ReminderStore.Study(previous))
        {
            if (evt.Title.Trim() != previous.Title || !evt.HasSameSchedule(previous))
            { error = "请从学习台账修改学习内容和时段。这里可调整重要性和模型授权。"; return false; }
            evt.StudyToken = previous.StudyToken;
            evt.StudyState = previous.StudyState;
        }
        error = evt.Validate(DateTime.Now, previous);
        if (error != null) return false;
        evt.UpdatedUtcTicks = DateTimeOffset.UtcNow.UtcTicks;
        if (previous != null) evt.CreatedUtcTicks = previous.CreatedUtcTicks;
        if (evt.CreatedUtcTicks == 0) evt.CreatedUtcTicks = evt.UpdatedUtcTicks;
        var original = new List<ReminderEvent>(reminderEvents);
        var replacements = new Dictionary<ReminderEvent,ReminderEvent>();
        if (previous == null)
        {
            if (reminderEvents.Count >= ReminderStore.MaxEvents) { error = "最多保存 " + ReminderStore.MaxEvents + " 条日程。"; return false; }
            reminderEvents.Add(evt);
        }
        else
        {
            if (previous.HasSameSchedule(evt))
            {
                evt.Muted = previous.Muted;
                evt.PendingCard = previous.PendingCard;
                // 只改标题等属性时，过期补发卡仍只在当前进程有效。
                evt.TerminalCard = previous.TerminalCard;
                evt.Status = previous.Status;
                evt.LastFiredUtcTicks = previous.LastFiredUtcTicks;
                evt.LastAskUtcTicks = previous.LastAskUtcTicks;
                evt.SnoozeUntilUtcTicks = previous.SnoozeUntilUtcTicks;
                evt.UpcomingMentioned = previous.UpcomingMentioned;
            }
            else
            {
                evt.UpcomingMentioned = false;
                evt.PendingCard = null;
                evt.TerminalCard = false;
                evt.Muted = false;
                evt.LastFiredUtcTicks = evt.LastAskUtcTicks = evt.SnoozeUntilUtcTicks = 0;
                evt.Status = ReminderStatus.Pending;
            }
            reminderEvents[index] = evt;
            replacements.Add(previous,evt);
            if (previous.Recurrence != null)
            {
                error = EditCycle(previous,evt,replacements);
                if (error != null) { reminderEvents[index] = previous; return false; }
            }
        }
        if (!PersistReminders())
        {
            reminderEvents.Clear();
            reminderEvents.AddRange(original);
            error = "保存失败。" + reminderStore.SaveError;
            return false;
        }
        foreach (var pair in replacements)
        {
            reminderQueue.OnEdit(pair.Key,pair.Value);
            if (reminderOccurrence == null || reminderOccurrence.Event != pair.Key) continue;
            if (pair.Key.HasSameSchedule(pair.Value))
            {
                reminderOccurrence = ReminderSchedule.Build(pair.Value, reminderOccurrence.Kind, reminderOccurrence.Due,
                    reminderOccurrence.ReminderSlotTicks, reminderOccurrence.AskSlotTicks, DateTimeOffset.UtcNow, TimeZoneInfo.Local);
                RefreshReminderText();
            }
            else EndReminder();
        }
        if (reminderOccurrence != null && !reminderEvents.Contains(reminderOccurrence.Event)) EndReminder();
        if (reminderBubble != null || reminderBadge != null) RefreshQueueView(DateTimeOffset.UtcNow);
        if (settingsDialog != null) settingsDialog.RefreshReminderSummary();
        return true;
    }

    private static bool LaterInCycle(ReminderEvent item, ReminderEvent current)
    {
        return current.Recurrence != null && item.Recurrence != null && item.Recurrence.Key == current.Recurrence.Key &&
            item.Recurrence.Number > current.Recurrence.Number && item.IsCurrent(DateTimeOffset.UtcNow,TimeZoneInfo.Local);
    }

    private string EditCycle(ReminderEvent previous, ReminderEvent edit,
        Dictionary<ReminderEvent,ReminderEvent> replacements)
    {
        // “仅本次”保留原日历，后续还未生成时先保存原规则的下一次。
        if (edit.Recurrence != null && edit.Recurrence.Closed)
        {
            ReminderEvent next = null;
            if (previous.Recurrence.HasNext)
            {
                try
                {
                    var ids = new HashSet<string>(reminderStore.HistoryForDisplay().ConvertAll(h => h.Event.Id));
                    next = ReminderStore.NextAvailable(previous,ids.Contains,reminderEvents);
                }
                catch (IOException) { return "无法核对周期历史，请稍后重试。"; }
                catch (UnauthorizedAccessException) { return "没有权限读取周期历史。"; }
            }
            if (next != null)
            {
                if (reminderEvents.Count >= ReminderStore.MaxEvents) return "日程已满，请先腾出一项再单独修改本次。";
                reminderEvents.Add(next);
            }
        }
        else if (edit.Recurrence != null && previous.HasSameSchedule(edit) &&
            previous.Recurrence.Unit == edit.Recurrence.Unit && previous.Recurrence.Every == edit.Recurrence.Every &&
            previous.Recurrence.Total == edit.Recurrence.Total)
        {
            // 只改标题、重要性或授权时，后续已经收到、稍后或跳过的次数不能重新提醒。
            edit.Recurrence = previous.Recurrence.Copy();
            for (int i = 0; i < reminderEvents.Count; i++)
            {
                var item = reminderEvents[i];
                if (!LaterInCycle(item,previous)) continue;
                var copy = item.Clone();
                if (edit.Title != previous.Title) copy.Title = edit.Title;
                if (edit.Important != previous.Important) copy.Important = edit.Important;
                if (edit.AllowModelGreeting != previous.AllowModelGreeting) copy.AllowModelGreeting = edit.AllowModelGreeting;
                copy.UpdatedUtcTicks = edit.UpdatedUtcTicks;
                replacements.Add(item,copy);
                reminderEvents[i] = copy;
            }
        }
        else reminderEvents.RemoveAll(item => LaterInCycle(item,previous));
        return null;
    }

    internal string SkipReminder(string id)
    {
        int index = reminderEvents.FindIndex(item => item.Id == id);
        var now = DateTimeOffset.UtcNow;
        if (index < 0 || reminderEvents[index].Recurrence == null || !reminderEvents[index].IsCurrent(now,TimeZoneInfo.Local))
            return "该次日程已结束或已移除。";
        var previous = reminderEvents[index];
        var skipped = previous.Clone();
        ReminderSchedule.Cancel(skipped,now);
        reminderEvents[index] = skipped;
        if (!reminderStore.ArchiveEnded(reminderEvents,reminderOccurrence == null ? null : reminderOccurrence.Event,
            now,TimeZoneInfo.Local,reminderQueue))
        {
            reminderEvents[index] = previous;
            return "跳过失败。" + reminderStore.SaveError;
        }
        if (reminderOccurrence != null && reminderOccurrence.Event == previous) EndReminder();
        if (settingsDialog != null) settingsDialog.RefreshReminderSummary();
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(CheckReminders));
        return null;
    }

    /// <summary>移除本次及后续日程。已经结束的记录保留。</summary>
    internal bool DeleteReminder(string id)
    {
        int index = reminderEvents.FindIndex(item => item.Id == id);
        if (index < 0) return false;
        ReminderEvent removed = reminderEvents[index];
        var original = new List<ReminderEvent>(reminderEvents);
        reminderEvents.RemoveAll(item => item == removed || LaterInCycle(item,removed));
        if (PersistReminders())
        {
            if (reminderOccurrence != null && !reminderEvents.Contains(reminderOccurrence.Event)) EndReminder();
            else if (reminderBubble != null || reminderBadge != null) RefreshQueueView(DateTimeOffset.UtcNow);
            if (settingsDialog != null) settingsDialog.RefreshReminderSummary();
            return true;
        }
        reminderEvents.Clear();
        reminderEvents.AddRange(original);
        return false;
    }

    internal string ReminderStorePath
    {
        get { return reminderStore == null ? "" : reminderStore.FilePath; }
    }
}
