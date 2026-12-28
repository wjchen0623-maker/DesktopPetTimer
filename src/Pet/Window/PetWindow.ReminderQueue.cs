using System;
using System.Collections.Generic;
using System.Windows;

internal sealed partial class PetWindow
{
    private ReminderBadgeWindow reminderBadge;

    private List<ReminderOccurrence> PendingReminders(DateTimeOffset now)
    {
        return reminderQueue.Pending(reminderEvents, now, TimeZoneInfo.Local, reminderStore.QuietHours);
    }

    private void ChooseReminder(ReminderEvent target)
    {
        if (reminderStore == null || alerting || pressPoint.HasValue || studyBusy) return;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        bool resumed;
        var selected = reminderQueue.Select(reminderEvents, reminderOccurrence, now, TimeZoneInfo.Local,
            reminderStore.QuietHours, out resumed, target);
        if (selected == null || selected == reminderOccurrence) { CheckRemindersAt(now); return; }
        ShowReminder(selected, now, resumed, true);
    }

    private void FoldReminders()
    {
        if (studyBusy || reminderOccurrence == null) return;
        reminderQueue.Fold();
        EndReminder();
    }

    private void RefreshQueueView(DateTimeOffset now)
    {
        if (reminderStore == null) return;
        var pending = PendingReminders(now);
        if (reminderBubble != null && reminderOccurrence != null)
        {
            reminderBubble.SetQueue(pending, reminderOccurrence.Event);
            return;
        }
        if (pending.Count == 0 || AlertRaised) { CloseReminderBadge(); return; }
        if (reminderBadge == null)
        {
            ReminderBadgeWindow badge = null;
            badge = new ReminderBadgeWindow(delegate {
                if (reminderBadge != badge || reminderStore == null) return;
                var available = PendingReminders(DateTimeOffset.UtcNow);
                if (available.Count > 0) ChooseReminder(available[0].Event);
                else CloseReminderBadge();
            }) { Owner = this, Topmost = Topmost };
            reminderBadge = badge;
            badge.Closed += delegate { if (reminderBadge == badge) reminderBadge = null; };
            badge.SetCount(pending.Count);
            PositionReminderBadge();
            badge.Show();
            ApplyLayer(true);
        }
        else reminderBadge.SetCount(pending.Count);
    }

    private void PositionReminderBadge()
    {
        if (reminderBadge == null) return;
        var anchor = ChatAnchor();
        Rect work = anchor.WorkArea;
        double x = anchor.Body.Right - 12;
        if (x + reminderBadge.Width > work.Right - 6) x = anchor.Body.Left + 12 - reminderBadge.Width;
        reminderBadge.Left = Math.Max(work.Left + 6, Math.Min(x, work.Right - reminderBadge.Width - 6));
        reminderBadge.Top = Math.Max(work.Top + 6, Math.Min(anchor.Body.Top, work.Bottom - reminderBadge.Height - 6));
    }

    private void CloseReminderBadge()
    {
        var badge = reminderBadge;
        reminderBadge = null;
        if (badge != null) badge.Close();
    }
}
