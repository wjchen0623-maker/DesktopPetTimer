using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>系统只展示一张卡。未展示的提醒由调度器保留，已展示但让位的卡在内存中等待恢复。</summary>
internal sealed class ReminderQueue
{
    private static readonly TimeSpan ResponseWindow = TimeSpan.FromMinutes(1);
    private readonly List<ReminderOccurrence> interrupted = new List<ReminderOccurrence>();
    private DateTimeOffset displayedAt;

    internal ReminderOccurrence Select(List<ReminderEvent> events, ReminderOccurrence current, DateTimeOffset now,
        TimeZoneInfo zone, ReminderQuietHours quiet, out bool resumed)
    {
        resumed = false;
        bool silent = quiet != null && quiet.Contains(now, zone);
        interrupted.RemoveAll(item => !item.Event.IsCurrent(now, zone) || !events.Contains(item.Event) ||
            (silent && !item.Event.Important) || item.Event.SnoozeUntilUtcTicks > now.UtcTicks);
        var due = ReminderSchedule.Evaluate(events, now, zone, quiet)
            .OrderByDescending(item => item.Event.Important).ThenBy(item => item.Due).ToList();
        ReminderOccurrence next = null;
        if (current != null)
        {
            if (now < displayedAt) displayedAt = now;
            bool elapsed = now - displayedAt >= ResponseWindow;
            DateTimeOffset end = ReminderSchedule.ToUtc(current.Event.LocalEnd, zone);
            // 正常显示中的旧卡到点收起。结束询问、瞬时事项和补发从实际出现起留出回应时间。
            bool expired = now >= end && (displayedAt < end || elapsed);
            var other = due.FirstOrDefault(item => item.Event != current.Event);
            if (other != null && (expired || elapsed || (other.Event.Important && !current.Event.Important)))
            {
                if (!expired && now < end && !due.Any(item => item.Event == current.Event))
                    interrupted.Add(current);
                next = other;
            }
            else
            {
                next = due.FirstOrDefault(item => item.Event == current.Event);
                if (next == null && !expired) return current;
            }
        }
        if (next == null) next = due.FirstOrDefault();
        if (next != null)
        {
            interrupted.RemoveAll(item => item.Event == next.Event);
        }
        else if (interrupted.Count > 0)
        {
            var previous = interrupted.OrderByDescending(item => item.Event.Important).First();
            interrupted.Remove(previous);
            next = ReminderSchedule.Build(previous.Event, previous.Kind, previous.Due, previous.ReminderSlotTicks,
                previous.AskSlotTicks, now, zone);
            resumed = true;
        }
        if (next != null) displayedAt = now;
        return next;
    }

    internal void OnEdit(ReminderEvent previous, ReminderEvent replacement)
    {
        var item = interrupted.Find(candidate => candidate.Event == previous);
        if (item == null) return;
        if (previous.HasSameSchedule(replacement)) item.Event = replacement;
        else interrupted.Remove(item);
    }
}
