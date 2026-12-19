using System;
using System.Globalization;

// 一次日程的日历规则。只有序列末端负责生成下一次，已生成的各次独立保存回应进度。
internal sealed class ReminderRecurrence
{
    internal const int MaxEvery = 365;
    internal const int MaxCount = 9999;
    public string Key { get; set; }
    public int Unit { get; set; }       // 1 日、2 周、3 月
    public int Every { get; set; }
    public int Number { get; set; }     // 从 1 开始
    public int Total { get; set; }      // 0 表示持续重复
    public int MonthDay { get; set; }
    public bool Closed { get; set; }    // 已交给下一次或本次独立于后续规则

    internal static ReminderRecurrence Start(DateTime date, int unit, int every, int total)
    {
        return new ReminderRecurrence { Key = Guid.NewGuid().ToString("N"), Unit = unit, Every = every,
            Number = 1, Total = total, MonthDay = date.Day };
    }

    internal bool Valid
    {
        get
        {
            Guid id;
            return Guid.TryParseExact(Key,"N",out id) && Key == id.ToString("N") &&
                Unit >= 1 && Unit <= 3 && Every >= 1 && Every <= MaxEvery && MonthDay >= 1 && MonthDay <= 31 &&
                Number >= 1 && Number <= 4000000 && (Total == 0 || (Total >= Number && Total - Number < MaxCount));
        }
    }

    internal ReminderRecurrence Copy()
    {
        return (ReminderRecurrence)MemberwiseClone();
    }

    internal string Frequency
    {
        get
        {
            string unit = Unit == 1 ? "天" : Unit == 2 ? "周" : "月";
            return Every == 1 ? "每" + unit : "每 " + Every + (Unit == 3 ? " 个月" : " " + unit);
        }
    }

    internal string Label
    {
        get { return Frequency + " · 第 " + Number + (Total > 0 ? "/" + Total : "") + " 次"; }
    }

    internal bool HasNext { get { return !Closed && (Total == 0 || Number < Total); } }

    // 在本地日历上平移，不加固定 UTC 秒数。短月用月末，后续月份回到初始日号。
    internal DateTime? NextDate(DateTime date)
    {
        if (!HasNext || !Valid) return null;
        try
        {
            if (Unit != 3) return date.AddDays(Every * (Unit == 2 ? 7 : 1));
            DateTime next = date.AddMonths(Every);
            int day = Math.Min(MonthDay,DateTime.DaysInMonth(next.Year,next.Month));
            return next.AddDays(day - next.Day);
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    internal ReminderEvent Next(ReminderEvent current)
    {
        DateTime? date = NextDate(current.LocalStart);
        if (!date.HasValue) return null;
        var shift = date.Value - current.LocalStart;
        if (current.LocalEnd > DateTime.MaxValue - shift ||
            (current.Level == ReminderLevel.AtTime && current.LocalRemindAt > DateTime.MaxValue - shift)) return null;
        var rule = Copy();
        rule.Number++;
        return new ReminderEvent {
            Id = "cycle-" + Key + "-" + rule.Number.ToString(CultureInfo.InvariantCulture),
            Recurrence = rule, Title = current.Title, LocalStart = date.Value, LocalEnd = current.LocalEnd + shift,
            LocalRemindAt = current.Level == ReminderLevel.AtTime ? current.LocalRemindAt + shift : date.Value,
            Level = current.Level, LeadMinutes = current.LeadMinutes, RepeatMinutes = current.RepeatMinutes,
            AskTiming = current.AskTiming, AskLeadMinutes = current.AskLeadMinutes, Important = current.Important,
            AllowModelGreeting = current.AllowModelGreeting, CreatedUtcTicks = current.CreatedUtcTicks,
            UpdatedUtcTicks = current.UpdatedUtcTicks
        };
    }
}
