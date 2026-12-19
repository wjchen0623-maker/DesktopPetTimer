using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

internal sealed partial class ReminderStore
{
    // 指定 ID 用于检查已经发出的邀请。选择新邀请时始终跳过已消费项。
    internal ReminderChatHint FindChatHint(List<ReminderEvent> active, DateTimeOffset now, TimeZoneInfo zone,
        bool upcoming, bool historical, string id = null)
    {
        if (upcoming)
        {
            foreach (var evt in active.Where(e => id == null ? !e.UpcomingMentioned : e.Id == id).OrderBy(e => e.LocalStart))
            {
                var hint = ReminderSchedule.BuildChatHint(evt, now, zone);
                if (hint != null && evt.IsCurrent(now, zone)) return hint;
            }
        }
        if (!historical) return null;
        try
        {
            return HistoryHint(HistoryForDisplay(), active, now, zone, id);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static ReminderChatHint HistoryHint(IEnumerable<HistoryEntry> history, List<ReminderEvent> active,
        DateTimeOffset now, TimeZoneInfo zone, string id)
    {
        var yesterday = TimeZoneInfo.ConvertTime(now, zone).Date.AddDays(-1);
        var activeIds = new HashSet<string>(active.Select(evt => evt.Id));
        string prefix = yesterday.ToString("yyyy-MM-dd ", CultureInfo.InvariantCulture);
        foreach (var entry in history.Where(e => (id == null ? !e.FollowedUp : e.Event.Id == id) &&
            e.Event.End != null && e.Event.End.StartsWith(prefix, StringComparison.Ordinal))
            .OrderByDescending(e => e.Event.End, StringComparer.Ordinal))
        {
            var evt = entry.Event.ToEvent();
            if (evt == null || evt.Status != ReminderStatus.Pending || entry.Outcome == "未完成" ||
                evt.LocalEnd.Date != yesterday || activeIds.Contains(evt.Id)) continue;
            return new ReminderChatHint { EventId = evt.Id, Title = evt.Title, Historical = true, AllowModel = evt.AllowModelGreeting,
                LocalStart = evt.LocalStart, LocalEnd = evt.LocalEnd, Revision = evt.UpdatedUtcTicks, Status = evt.Status,
                TargetText = evt.ChatTargetText(), Greeting = "昨天的「" + evt.Title + "」进展怎么样？" };
        }
        return null;
    }

    internal bool TryClaimHint(List<ReminderEvent> active, ReminderChatHint hint, DateTimeOffset now, TimeZoneInfo zone)
    {
        return WithWriteLock(delegate {
            if (hint.Historical)
            {
                var history = HistoryForDisplay();
                if (!hint.Matches(HistoryHint(history, active, now, zone, hint.EventId))) return false;
                var entry = history.First(e => e.Event.Id == hint.EventId);
                if (entry.FollowedUp) return false;
                entry.FollowedUp = true;
                WriteHistory(history);
                return true;
            }
            var evt = active.FirstOrDefault(e => e.Id == hint.EventId);
            if (evt == null || evt.UpcomingMentioned || !evt.IsCurrent(now, zone) ||
                !hint.Matches(ReminderSchedule.BuildChatHint(evt, now, zone))) return false;
            evt.UpcomingMentioned = true;
            bool saved = false;
            try { saved = SaveLocked(active); return saved; }
            finally { if (!saved) evt.UpcomingMentioned = false; }
        });
    }
}
