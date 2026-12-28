using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// Local-day hour buckets, capped per day so a long chat cannot dominate the pattern.
internal sealed class ChatActivityHabit
{
    public Dictionary<string, int[]> Days { get; set; }

    public ChatActivityHabit() { Days = new Dictionary<string, int[]>(StringComparer.Ordinal); }

    internal void Observe(DateTimeOffset localTime)
    {
        if (Days == null) Days = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (string key in Days.Keys.ToList())
        {
            DateTime day;
            if (!DateTime.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) ||
                (localTime.Date - day).TotalDays >= 28 || day > localTime.Date) Days.Remove(key);
        }
        string today = localTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        int[] hours;
        if (!Days.TryGetValue(today, out hours) || hours == null || hours.Length != 24) Days[today] = hours = new int[24];
        hours[localTime.Hour] = Math.Min(4, Math.Max(0, hours[localTime.Hour]) + 1);
    }

    internal int SuggestedDelay(DateTimeOffset localTime)
    {
        if (Days == null) return 0;
        var valid = Days.Where(entry =>
        {
            DateTime day;
            return DateTime.TryParseExact(entry.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) &&
                (localTime.Date - day).TotalDays >= 0 && (localTime.Date - day).TotalDays < 28 && entry.Value != null && entry.Value.Length == 24;
        }).Select(entry => entry.Value).ToList();
        if (valid.Count < 3) return 0;
        var scores = Enumerable.Range(0, 24).Select(hour => valid.Count(day => day[hour] > 0)).ToArray();
        int peak = scores.Max();
        if (peak < 3 || scores[localTime.Hour] > 0 || scores[(localTime.Hour + 1) % 24] > 0 || scores[(localTime.Hour + 23) % 24] > 0) return 0;
        return 30;
    }
}
