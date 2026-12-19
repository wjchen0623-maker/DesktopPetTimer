using System;
using System.Diagnostics.Eventing.Reader;
using System.Linq;

// Read-only replay. System timestamps are not evidence of the app running through an OS interruption.
internal static class ReminderTraceCheck
{
    private static void Main()
    {
        int forward = 0, backward = 0, sleep = 0, stale = 0;
        Replay("Microsoft-Windows-Kernel-General", "OldTime", "NewTime", delegate(DateTimeOffset from, DateTimeOffset to) {
            if (to > from) forward++; else backward++;
            if (Check(from, to)) stale++;
        });
        Replay("Microsoft-Windows-Power-Troubleshooter", "SleepTime", "WakeTime", delegate(DateTimeOffset from, DateTimeOffset to) {
            if (to <= from) return;
            sleep++;
            if (Check(from, to)) stale++;
        });
        Console.WriteLine("REPLAY forward={0} backward={1} sleep={2} stale={3}", forward, backward, sleep, stale);
        if (forward + backward + sleep == 0) throw new InvalidOperationException("No usable Windows traces");
        Console.WriteLine("PASS replay only; no live power or system clock operation");
    }

    private static void Replay(string provider, string start, string end, Action<DateTimeOffset,DateTimeOffset> visit)
    {
        var query = new EventLogQuery("System", PathType.LogName,
            "*[System[Provider[@Name='" + provider + "'] and EventID=1]]") { ReverseDirection = true };
        using (var fields = new EventLogPropertySelector(new[] {
            "Event/EventData/Data[@Name='" + start + "']", "Event/EventData/Data[@Name='" + end + "']" }))
        using (var reader = new EventLogReader(query))
        {
            for (int i = 0; i < 160; i++)
            using (var row = (EventLogRecord)reader.ReadEvent())
            {
                if (row == null) break;
                var times = row.GetPropertyValues(fields);
                if (!(times[0] is DateTime) || !(times[1] is DateTime)) continue;
                var from = new DateTimeOffset(((DateTime)times[0]).ToUniversalTime());
                var to = new DateTimeOffset(((DateTime)times[1]).ToUniversalTime());
                if (from != to) visit(from, to);
            }
        }
    }

    private static bool Check(DateTimeOffset from, DateTimeOffset to)
    {
        // Use UTC wall times to isolate jumps from DST. The normal scheduler suite tests DST separately.
        var zone = TimeZoneInfo.Utc;
        var due = from.AddTicks(-(from.Ticks % TimeSpan.TicksPerMinute));
        var item = new ReminderEvent { Title = "Trace", LocalStart = due.DateTime, LocalEnd = due.AddHours(1).DateTime,
            Level = ReminderLevel.Repeat, LeadMinutes = 0, RepeatMinutes = 5 };
        var events = new[] { item };
        var shown = ReminderSchedule.Evaluate(events, from, zone).Single();
        ReminderSchedule.MarkShown(item, shown, from);
        if (to < from)
        {
            if (ReminderSchedule.Evaluate(events, to, zone).Any() || ReminderSchedule.Evaluate(events, from, zone).Any())
                throw new InvalidOperationException("Repeated a consumed slot on rollback");
            return false;
        }
        var next = ReminderSchedule.Evaluate(events, to, zone);
        // Five-minute repeats in a one-hour event stop at minute 55 (exclusive end).
        int minutes = (int)Math.Min(55, (to - due).TotalMinutes) / 5 * 5;
        var expected = due.AddMinutes(minutes);
        bool stale = to - expected > ReminderSchedule.StaleAfter;
        if (minutes == 0 || stale ? next.Any() : next.Single().Due != expected)
            throw new InvalidOperationException("Incorrect latest repeat slot");

        // A second event starts in the minute of the new time. Only the latest matching slot is eligible.
        var recent = to.AddTicks(-(to.Ticks % TimeSpan.TicksPerMinute));
        if (recent > from)
        {
            var fresh = new ReminderEvent { Title = "Catch-up", LocalStart = recent.DateTime,
                LocalRemindAt = recent.DateTime, LocalEnd = recent.AddHours(1).DateTime };
            var active = new[] { fresh };
            if (ReminderSchedule.Evaluate(active, from, zone).Any())
                throw new InvalidOperationException("Early delivery");
            var hit = ReminderSchedule.Evaluate(active, to, zone).Single();
            ReminderSchedule.MarkShown(fresh, hit, to);
            if (hit.Due != recent || ReminderSchedule.Evaluate(active, to, zone).Any())
                throw new InvalidOperationException("Missing or repeated catch-up");
        }
        return stale;
    }
}
