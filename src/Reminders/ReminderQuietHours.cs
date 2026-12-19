using System;

internal sealed class ReminderQuietHours
{
    public bool Enabled { get; set; }
    public int StartMinute { get; set; }
    public int EndMinute { get; set; }

    public ReminderQuietHours() { StartMinute = 22 * 60; EndMinute = 8 * 60; }

    internal bool Valid
    {
        get { return StartMinute >= 0 && StartMinute < 1440 && EndMinute >= 0 && EndMinute < 1440 && StartMinute != EndMinute; }
    }

    internal DateTimeOffset NextAllowed(DateTimeOffset proposed, TimeZoneInfo zone)
    {
        if (!Valid || !Contains(proposed,zone)) return proposed;
        // Walk in absolute time so a gap or a repeated hour on a DST boundary stays valid.
        var point = proposed.AddTicks(-(proposed.Ticks % TimeSpan.TicksPerMinute));
        while (Contains(point,zone))
        {
            if (point.UtcTicks > DateTime.MaxValue.Ticks - TimeSpan.TicksPerMinute) return DateTimeOffset.MaxValue;
            point = point.AddMinutes(1);
        }
        return point;
    }

    internal bool Contains(DateTimeOffset instant, TimeZoneInfo zone)
    {
        if (!Enabled) return false;
        var local = TimeZoneInfo.ConvertTime(instant, zone);
        int minute = local.Hour * 60 + local.Minute;
        return StartMinute < EndMinute ? minute >= StartMinute && minute < EndMinute :
            minute >= StartMinute || minute < EndMinute;
    }
}
