using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// 只在跟进窗口存在期间保留这一次的资料。日程结果仍由 ReminderStore 写入。
internal sealed class ReminderFollowUp
{
    internal readonly ReminderEvent Event;
    internal readonly ReminderStore.HistoryEntry History;
    internal readonly ReminderChatHint Invitation;

    internal ReminderFollowUp(ReminderEvent evt, ReminderStore.HistoryEntry history, ReminderChatHint invitation)
    {
        Event = evt.Clone();
        History = history;
        Invitation = invitation;
    }

    internal string Period
    {
        get
        {
            string pattern = Event.LocalEnd.Date == Event.LocalStart.Date ? "HH:mm" : "yyyy-MM-dd HH:mm";
            return Event.LocalStart.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture) +
                (Event.LocalEnd == Event.LocalStart ? "" : " – " + Event.LocalEnd.ToString(pattern,CultureInfo.InvariantCulture));
        }
    }

    internal string Summary
    {
        get
        {
            string text = Period + "「" + Event.Title + "」";
            if (Event.Recurrence != null) text += "（" + Event.Recurrence.Label + "）";
            if (History != null) text += "，" + History.Outcome;
            return text;
        }
    }

    internal bool CanRecord(DateTimeOffset now, TimeZoneInfo zone)
    {
        return History != null && Event.Status != ReminderStatus.Cancelled &&
            ReminderSchedule.ToUtc(Event.LocalEnd,zone) <= now;
    }
}

internal sealed partial class ReminderStore
{
    // 来自邀请时须再次核验领取状态和有效期。手动打开历史不消耗自动邀请。
    internal ReminderFollowUp FollowInvitation(List<ReminderEvent> active, ReminderChatHint hint,
        DateTimeOffset now, TimeZoneInfo zone)
    {
        if (hint == null) return null;
        if (hint.Historical)
        {
            var history = HistoryForDisplay();
            if (!hint.Matches(HistoryHint(history,active,now,zone,hint.EventId))) return null;
            var row = history.FirstOrDefault(item => item.Event.Id == hint.EventId && item.FollowedUp);
            return row == null ? null : new ReminderFollowUp(row.Event.ToEvent(),row,hint);
        }
        var current = active.FirstOrDefault(item => item.Id == hint.EventId && item.UpcomingMentioned);
        if (current == null || !current.IsCurrent(now,zone) ||
            !hint.Matches(ReminderSchedule.BuildChatHint(current,now,zone))) return null;
        return new ReminderFollowUp(current,null,hint);
    }

    internal ReminderFollowUp FollowHistory(HistoryEntry selected)
    {
        if (selected == null || selected.Event == null) return null;
        var current = HistoryForDisplay().FirstOrDefault(item => item.Event.Id == selected.Event.Id);
        if (!SameHistoryVersion(current,selected)) return null;
        var evt = current.Event.ToEvent();
        return evt == null || evt.Status == ReminderStatus.Cancelled ? null : new ReminderFollowUp(evt,current,null);
    }

    internal bool FollowUpCurrent(ReminderFollowUp item, List<ReminderEvent> active, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (item == null) return false;
        if (item.Invitation == null) return FollowHistory(item.History) != null;
        var current = FollowInvitation(active,item.Invitation,now,zone);
        return current != null && (item.History == null || SameHistoryVersion(current.History,item.History));
    }

    private static bool SameHistoryVersion(HistoryEntry current, HistoryEntry selected)
    {
        return current != null && selected != null && current.Event.Id == selected.Event.Id &&
            current.ResultUtcTicks == selected.ResultUtcTicks && current.ArchivedUtcTicks == selected.ArchivedUtcTicks &&
            current.Outcome == selected.Outcome && current.Event.Updated == selected.Event.Updated &&
            current.Event.Title == selected.Event.Title && current.Event.Start == selected.Event.Start &&
            current.Event.End == selected.Event.End && current.Event.Status == selected.Event.Status;
    }
}
