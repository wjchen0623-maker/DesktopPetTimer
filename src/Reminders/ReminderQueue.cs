using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>一条日程只占一个位置。浏览和收纳不等于回应，只有新展示的提醒点需要写入进度。</summary>
internal sealed class ReminderQueue
{
    private static readonly TimeSpan ResponseWindow = TimeSpan.FromMinutes(1);
    private readonly List<ReminderEvent> interrupted = new List<ReminderEvent>();
    // 已结束的询问、瞬时事项、补发仅保留首次出现后的一分钟，切换卡片不延长。
    private readonly Dictionary<ReminderEvent, DateTimeOffset> terminal = new Dictionary<ReminderEvent, DateTimeOffset>();
    private DateTimeOffset displayedAt;
    private readonly Dictionary<ReminderEvent,DateTimeOffset> waiting = new Dictionary<ReminderEvent,DateTimeOffset>();
    private readonly Dictionary<ReminderEvent,DateTimeOffset> served = new Dictionary<ReminderEvent,DateTimeOffset>();

    internal bool KeepTerminal(ReminderEvent evt, DateTimeOffset now)
    {
        DateTimeOffset until;
        // 回拨到实际补发之前时，原来的一分钟回应窗口也不能提前生效。
        return evt.PendingCard.HasValue && terminal.TryGetValue(evt, out until) &&
            now >= until - ResponseWindow && now < until;
    }

    private static long SavedSlot(ReminderEvent evt)
    {
        return evt.PendingCard == ReminderOccurrenceKind.Ask ? evt.LastAskUtcTicks : evt.LastFiredUtcTicks;
    }

    private bool Available(ReminderEvent evt, DateTimeOffset now, TimeZoneInfo zone, ReminderQuietHours quiet)
    {
        // 校时回拨可能让已展示的提醒点重新位于未来。保留消费进度，只隐藏卡片。
        return evt.PendingCard.HasValue && SavedSlot(evt) <= now.UtcTicks &&
            evt.Status == ReminderStatus.Pending && evt.SnoozeUntilUtcTicks == 0 &&
            (!evt.Muted || evt.PendingCard == ReminderOccurrenceKind.Ask) &&
            (evt.Important || quiet == null || !quiet.Contains(now, zone)) &&
            (evt.TerminalCard ? KeepTerminal(evt, now) : evt.IsCurrent(now, zone));
    }

    private static ReminderOccurrence Saved(ReminderEvent evt, DateTimeOffset now, TimeZoneInfo zone)
    {
        bool ask = evt.PendingCard == ReminderOccurrenceKind.Ask;
        long slot = SavedSlot(evt);
        return ReminderSchedule.Build(evt, evt.PendingCard.Value, new DateTimeOffset(slot, TimeSpan.Zero),
            ask ? 0 : slot, ask ? slot : 0, now, zone);
    }

    private static List<ReminderOccurrence> Ordered(IEnumerable<ReminderOccurrence> items)
    {
        return items.OrderByDescending(item => item.Event.Important).ThenBy(item => item.Due)
            .ThenBy(item => item.Event.LocalStart).ThenBy(item => item.Event.Id, StringComparer.Ordinal).ToList();
    }

    // 读取列表不调用 MarkShown。新到期点覆盖同一日程的旧卡，重启后已展示的卡仅作为收纳项。
    internal List<ReminderOccurrence> Pending(List<ReminderEvent> events, DateTimeOffset now, TimeZoneInfo zone, ReminderQuietHours quiet)
    {
        var entries = ReminderSchedule.Evaluate(events, now, zone, quiet).ToDictionary(item => item.Event);
        foreach (var evt in events)
            if (!entries.ContainsKey(evt) && Available(evt, now, zone, quiet)) entries.Add(evt, Saved(evt, now, zone));
        return Ordered(entries.Values);
    }

    internal ReminderOccurrence Select(List<ReminderEvent> events, ReminderOccurrence current, DateTimeOffset now,
        TimeZoneInfo zone, ReminderQuietHours quiet, out bool resumed, ReminderEvent requested = null)
    {
        resumed = false;
        foreach (var evt in terminal.Keys.Where(evt => !events.Contains(evt) || !KeepTerminal(evt, now)).ToArray())
            terminal.Remove(evt);
        interrupted.RemoveAll(evt => !events.Contains(evt) || !Available(evt, now, zone, quiet));
        // Preserve the first unserved deadline when a newer repeat replaces it.
        var due = Ordered(ReminderSchedule.Evaluate(events, now, zone, quiet));
        var ready = new HashSet<ReminderEvent>(due.Select(item => item.Event));
        foreach (var item in served.Keys.Where(item => !events.Contains(item)).ToArray()) served.Remove(item);
        foreach (var item in waiting.Keys.Where(item => !ready.Contains(item)).ToArray()) waiting.Remove(item);
        foreach (var item in due)
            if (!waiting.ContainsKey(item.Event) || waiting[item.Event] > item.Due) waiting[item.Event] = item.Due;
        due = due.OrderByDescending(item => item.Event.Important).ThenBy(item => waiting[item.Event])
            .ThenBy(item => served.ContainsKey(item.Event) ? served[item.Event].UtcTicks :
                Math.Max(item.Event.LastFiredUtcTicks,item.Event.LastAskUtcTicks)).ToList();
        ReminderOccurrence next = null;
        if (requested != null)
        {
            // 只接受当前版本的事件。已删除、改期或过期的列表按钮不会转而打开另一条。
            if (!events.Contains(requested) || (current != null && requested == current.Event)) return current;
            next = due.FirstOrDefault(item => item.Event == requested);
            if (next == null)
            {
                if (!Available(requested, now, zone, quiet)) return current;
                next = Saved(requested, now, zone);
                resumed = true;
            }
        }
        else if (current != null && events.Contains(current.Event) && Available(current.Event, now, zone, quiet))
        {
            if (now < displayedAt) displayedAt = now;
            bool elapsed = now - displayedAt >= ResponseWindow;
            var other = due.FirstOrDefault(item => item.Event != current.Event);
            if (other != null && (elapsed || (other.Event.Important && !current.Event.Important))) next = other;
            else
            {
                next = due.FirstOrDefault(item => item.Event == current.Event);
                if (next == null && !elapsed) return current;
                if (next == null) { Fold(); return null; }
            }
        }
        else next = due.FirstOrDefault();

        if (next == null && interrupted.Count > 0)
        {
            next = Saved(interrupted.OrderByDescending(evt => evt.Important).First(), now, zone);
            resumed = true;
        }
        if (next == null) return null;
        if (current != null && current.Event != next.Event && Available(current.Event, now, zone, quiet) &&
            !due.Any(item => item.Event == current.Event) && !interrupted.Contains(current.Event))
            interrupted.Add(current.Event);
        interrupted.Remove(next.Event);
        waiting.Remove(next.Event);
        if (!resumed) served[next.Event] = now;
        if (!resumed && next.IsTerminal) terminal[next.Event] = now + ResponseWindow;
        displayedAt = now;
        return next;
    }

    // 不自动重放已经浏览过的卡片。尚未展示的到期点仍由正常调度接管。
    internal void Fold() { interrupted.Clear(); }

    internal void OnEdit(ReminderEvent previous, ReminderEvent replacement)
    {
        DateTimeOffset until;
        if (terminal.TryGetValue(previous, out until))
        {
            terminal.Remove(previous);
            if (previous.HasSameSchedule(replacement)) terminal[replacement] = until;
        }
        DateTimeOffset since;
        if (served.TryGetValue(previous, out since))
        {
            served.Remove(previous);
            if (previous.HasSameSchedule(replacement)) served[replacement] = since;
        }
        if (waiting.TryGetValue(previous, out since))
        {
            waiting.Remove(previous);
            if (previous.HasSameSchedule(replacement)) waiting[replacement] = since;
        }
        int index = interrupted.IndexOf(previous);
        if (index < 0) return;
        if (previous.HasSameSchedule(replacement)) interrupted[index] = replacement;
        else interrupted.RemoveAt(index);
    }
}
