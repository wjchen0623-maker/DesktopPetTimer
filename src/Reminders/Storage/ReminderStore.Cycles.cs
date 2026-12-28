using System;
using System.Collections.Generic;
using System.Linq;

internal sealed partial class ReminderStore
{
    private static void ArchiveOne(Dictionary<string,HistoryEntry> history, ReminderEvent evt, DateTimeOffset now)
    {
        HistoryEntry entry;
        if (!history.TryGetValue(evt.Id, out entry))
            history[evt.Id] = entry = new HistoryEntry { ArchivedUtcTicks = now.UtcTicks };
        entry.Event = ReminderRecord.FromEvent(evt);
        if (entry.Event.Recurrence != null) entry.Event.Recurrence.Closed = true;
        entry.Outcome = evt.Status == ReminderStatus.Done ? "已完成" :
            evt.Status == ReminderStatus.Cancelled ? (evt.Recurrence == null ? "已取消" : "已跳过") : "完成情况未确认";
    }

    // 下一次可能在本次结束前就需要提前提醒或询问。
    internal const int SeriesWindow = 7;
    private static bool ShouldAdvance(ReminderEvent evt, DateTimeOffset now, TimeZoneInfo zone, List<ReminderEvent> active)
    {
        if (evt.Recurrence == null || !evt.Recurrence.HasNext) return false;
        if (!evt.IsCurrent(now,zone)) return true;
        var next = evt.Recurrence.Next(evt);
        // Limit advance notice only. Never skip an occurrence which has already started.
        if (next == null || (ReminderSchedule.ToUtc(next.LocalStart,zone) > now &&
            active.Count(item => item.Recurrence != null && item.Recurrence.Key == evt.Recurrence.Key) >= SeriesWindow)) return false;
        return (ReminderSchedule.ToUtc(ReminderSchedule.FirstReminder(next),zone) <= now ||
            ReminderSchedule.AskSlot(next,zone) <= now);
    }

    // A merged history may already contain later occurrences. Keep the local rule and
    // consume their ordinal numbers without resurrecting them or stopping the series.
    internal static ReminderEvent NextAvailable(ReminderEvent item, Func<string,bool> archived,
        IEnumerable<ReminderEvent> active)
    {
        var next = item.Recurrence == null ? null : item.Recurrence.Next(item);
        while (next != null)
        {
            var live = active.FirstOrDefault(other => other.Id == next.Id);
            if (live != null && live.Recurrence != null && !live.Recurrence.Closed) return null;
            if (live == null && !archived(next.Id)) break;
            next = next.Recurrence.Next(next);
        }
        return next;
    }

    // 在同一批次中归档和续排。仅在提交成功后更改原对象，避免打断队列或已展示的卡片。
    private bool AdvanceLocked(List<ReminderEvent> events, List<ReminderEvent> rolling, HashSet<ReminderEvent> retired,
        List<ReminderEvent> changed, List<ReminderEvent> added, List<ReminderEvent> closed,
        DateTimeOffset now, TimeZoneInfo zone)
    {
        var live = events.Where(evt => !retired.Contains(evt)).ToList();
        if (live.Count >= MaxEvents && changed.Count == 0 && retired.Count == 0) return true;
        var history = ReadHistory().ToDictionary(entry => entry.Event.Id);
        foreach (var evt in changed) ArchiveOne(history,evt,now);
        bool archive = changed.Count != 0;
        // 先续排释放名额的事件，再按轮次分配提前提醒名额。满额时保留末次规则，下次继续。
        var work = new Queue<ReminderEvent>(rolling.OrderByDescending(retired.Contains));
        int catchUp = 1000;
        while (work.Count > 0 && live.Count < MaxEvents)
        {
            var tail = work.Dequeue();
            int index = live.IndexOf(tail);
            if (index >= 0)
            {
                live[index] = tail.Clone();
                live[index].Recurrence.Closed = true;
                closed.Add(tail);
            }
            var next = NextAvailable(tail,history.ContainsKey,live);
            // 离线超过补发窗口的批次只记历史。分批处理极久以前的规则，避免阻塞界面。
            while (next != null)
            {
                if (catchUp > 0 && now - ReminderSchedule.ToUtc(next.LocalEnd,zone) > ReminderSchedule.StaleAfter &&
                    (next.Level != ReminderLevel.AtTime || now - ReminderSchedule.ToUtc(next.LocalRemindAt,zone) > ReminderSchedule.StaleAfter))
                {
                    ArchiveOne(history,next,now);
                    archive = true;
                    catchUp--;
                    next = NextAvailable(next,history.ContainsKey,live);
                    continue;
                }
                live.Add(next);
                added.Add(next);
                if (catchUp > 0 && ShouldAdvance(next,now,zone,live)) work.Enqueue(next);
                break;
            }
        }
        if (archive) SaveHistoryBatchLocked(live,history.Values.ToList());
        else SaveLocked(live);
        return true;
    }
}
