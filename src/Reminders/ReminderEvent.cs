using System;
using System.Globalization;

/// <summary>提醒强度档位。</summary>
internal enum ReminderLevel
{
    /// <summary>第一档：在某个时刻只提示一次。</summary>
    AtTime = 1,
    /// <summary>第二档：从提前量开始，按间隔重复提醒，直到用户回应。</summary>
    Repeat = 2,
    /// <summary>第三档：在第二档基础上，增加一次完成询问。</summary>
    RepeatWithAsk = 3
}

internal enum ReminderStatus
{
    Pending = 0,
    Done = 1,
    Cancelled = 2
}

/// <summary>第三档完成询问的时机。</summary>
internal enum ReminderAskTiming
{
    /// <summary>事件开始时询问。</summary>
    AtStart = 0,
    /// <summary>事件结束时询问（默认）。</summary>
    AtEnd = 1,
    BeforeStart = 2
}

/// <summary>一次具体提醒的来源。</summary>
internal enum ReminderOccurrenceKind
{
    Reminder = 0,
    Ask = 1,
    Snooze = 2
}

internal sealed class ReminderException : Exception
{
    internal ReminderException(string message) : base(message) { }
}

/// <summary>
/// 一条未来日程。时间以本地墙上时钟保存（Kind 为 Unspecified），
/// 调度时才按当前时区换算为 UTC，避免跨夏令时后日期漂移。
/// </summary>
internal sealed class ReminderEvent
{
    internal const int TitleLimit = 60;
    internal const int MaxLeadDays = 365;
    internal const int MaxLeadMinutes = MaxLeadDays * 1440;
    internal const int MaxRepeatMinutes = 480;
    internal const int MinRepeatMinutes = 5;
    internal const int MinutesPerDay = 1440;
    internal const int MaxRepeatDays = 365;

    internal static bool IsDayInterval(int minutes)
    {
        return minutes >= MinutesPerDay && minutes <= MaxRepeatDays * MinutesPerDay && minutes % MinutesPerDay == 0;
    }
    internal const int MaxDurationDays = 1;

    internal string StudyToken, StudyState;
    internal ReminderRecurrence Recurrence;
    public string Id { get; set; }
    public string Title { get; set; }
    /// <summary>事件开始（本地墙上时钟）。</summary>
    public DateTime LocalStart { get; set; }
    /// <summary>事件结束（本地墙上时钟），不早于开始。</summary>
    public DateTime LocalEnd { get; set; }
    public ReminderLevel Level { get; set; }
    /// <summary>第一档的提醒时刻（本地墙上时钟），可与事件开始不同。</summary>
    public DateTime LocalRemindAt { get; set; }
    /// <summary>第二、三档提前多少分钟开始提醒。</summary>
    public int LeadMinutes { get; set; }
    /// <summary>第二、三档的重复间隔（分钟）。</summary>
    public int RepeatMinutes { get; set; }
    /// <summary>第三档完成询问的时机。</summary>
    public ReminderAskTiming AskTiming { get; set; }
    public int AskLeadMinutes { get; set; }
    public bool Important { get; set; }
    public bool AllowModelGreeting { get; set; }
    public bool UpcomingMentioned { get; set; }
    public ReminderStatus Status { get; set; }
    /// <summary>用户已点“收到”：停止本轮后续追提醒，但保留第三档的完成询问。</summary>
    public bool Muted { get; set; }
    // 已展示但尚未回应的卡片。旧数据没有该字段时不推断、不补弹。
    internal ReminderOccurrenceKind? PendingCard;
    // 日程结束后才展示的卡片只在当前进程的一分钟回应窗口内有效。
    internal bool TerminalCard;
    /// <summary>已经展示过的最后一个提醒点（UTC ticks），用于重启后不重复。</summary>
    public long LastFiredUtcTicks { get; set; }
    /// <summary>已经展示过的完成询问点（UTC ticks）。</summary>
    public long LastAskUtcTicks { get; set; }
    /// <summary>“稍后提醒”的一次性提醒时刻（UTC ticks），0 表示没有。</summary>
    public long SnoozeUntilUtcTicks { get; set; }
    public long CreatedUtcTicks { get; set; }
    public long UpdatedUtcTicks { get; set; }

    internal ReminderEvent()
    {
        Id = Guid.NewGuid().ToString("N");
        Title = "";
        Level = ReminderLevel.AtTime;
        AskTiming = ReminderAskTiming.AtEnd;
        AskLeadMinutes = 30;
        LeadMinutes = 120;
        RepeatMinutes = 30;
        Status = ReminderStatus.Pending;
    }

    internal bool IsCurrent(DateTimeOffset now, TimeZoneInfo zone)
    {
        return Status == ReminderStatus.Pending && ReminderSchedule.ToUtc(LocalEnd, zone) > now;
    }

    // 表单只填写时分。跨日时，午夜到结束时刻（含）属于次日，其余仍可用作当天提前提醒。
    internal static DateTime ResolveReminderTime(DateTime start, DateTime end, TimeSpan clock)
    {
        DateTime date = end.Date > start.Date && clock <= end.TimeOfDay ? end.Date : start.Date;
        return date.Add(clock);
    }

    internal bool HasSameSchedule(ReminderEvent other)
    {
        if (LocalStart != other.LocalStart || LocalEnd != other.LocalEnd || Level != other.Level) return false;
        if (Level == ReminderLevel.AtTime) return LocalRemindAt == other.LocalRemindAt;
        return LeadMinutes == other.LeadMinutes && RepeatMinutes == other.RepeatMinutes && AskTiming == other.AskTiming &&
            (AskTiming != ReminderAskTiming.BeforeStart || AskLeadMinutes == other.AskLeadMinutes);
    }

    internal ReminderEvent Clone()
    {
        var copy = (ReminderEvent)MemberwiseClone();
        if (Recurrence != null) copy.Recurrence = Recurrence.Copy();
        return copy;
    }

    /// <summary>事件是否已经整体过去（用于界面上区分“待处理”和“已过期”）。</summary>
    internal bool IsPast(DateTime localNow)
    {
        return LocalEnd < localNow;
    }

    /// <summary>规范化并校验。会就地补齐默认值，返回 null 表示通过。</summary>
    internal string Validate(DateTime localNow, ReminderEvent previous = null)
    {
        Title = (Title ?? "").Trim();
        if (Title.Length == 0) return "请填写事件标题。";
        if (Title.Length > TitleLimit) return string.Format("事件标题最多 {0} 字。", TitleLimit);
        if (LocalStart.Kind != DateTimeKind.Unspecified) LocalStart = DateTime.SpecifyKind(LocalStart, DateTimeKind.Unspecified);
        if (LocalEnd.Kind != DateTimeKind.Unspecified) LocalEnd = DateTime.SpecifyKind(LocalEnd, DateTimeKind.Unspecified);
        if (LocalEnd < LocalStart) return "结束时间不能早于开始时间。";
        if (Recurrence != null && (!Recurrence.Valid || ReminderStore.Study(this))) return "日程重复规则无效。";
        if (Recurrence != null && Recurrence.HasNext && Recurrence.Next(this) == null) return "下一次日程超出日历范围。";
        if (LocalEnd - LocalStart > TimeSpan.FromDays(MaxDurationDays))
            return string.Format("单个事件的时间长度最多 {0} 天。", MaxDurationDays);
        // 表单精确到分钟，允许当前分钟的瞬时事项。普通时段在结束边界即过期。
        DateTime minute = localNow.AddTicks(-(localNow.Ticks % TimeSpan.TicksPerMinute));
        if (LocalEnd <= localNow && (LocalStart != LocalEnd || LocalStart < minute))
            return "这段日程已经结束，请调整日期或结束时间。";
        if (Level != ReminderLevel.AtTime && Level != ReminderLevel.Repeat && Level != ReminderLevel.RepeatWithAsk)
            return "未知的提醒档位。";
        if (Level == ReminderLevel.AtTime)
        {
            if (LocalRemindAt.Kind != DateTimeKind.Unspecified)
                LocalRemindAt = DateTime.SpecifyKind(LocalRemindAt, DateTimeKind.Unspecified);
            if (LocalRemindAt > LocalEnd && (previous == null || !HasSameSchedule(previous)))
                return "定点提醒不能晚于日程结束时间，请调整提醒时刻。";
            if (LocalRemindAt < minute && (previous == null || !HasSameSchedule(previous)))
                return "提醒时刻不能早于现在。";
        }
        if (Level != ReminderLevel.AtTime)
        {
            if (LeadMinutes < 0 || LeadMinutes > MaxLeadMinutes)
                return string.Format("提前量应在 0–{0} 天之间。", MaxLeadDays);
            if (IsDayInterval(RepeatMinutes) && LeadMinutes % MinutesPerDay != 0)
                return "按天重复时，提前量也需填写整天。";
            if (!IsDayInterval(RepeatMinutes) && (RepeatMinutes < MinRepeatMinutes || RepeatMinutes > MaxRepeatMinutes))
                return string.Format("重复间隔应为 {0}–{1} 分钟或 1–{2} 个整天。", MinRepeatMinutes, MaxRepeatMinutes, MaxRepeatDays);
            if (LeadMinutes == 0 && Level == ReminderLevel.RepeatWithAsk && AskTiming == ReminderAskTiming.AtStart)
                return "提前量为 0 时，完成询问请选择“结束时”，或填写提前量。";
        }
        if (Level != ReminderLevel.RepeatWithAsk) AskTiming = ReminderAskTiming.AtEnd;
        if (AskTiming == ReminderAskTiming.BeforeStart && (AskLeadMinutes < 1 || AskLeadMinutes > MaxLeadMinutes))
            return "询问提前量应为 1 至 " + MaxLeadMinutes + " 分钟。";
        return null;
    }

    /// <summary>简要的“M/d H:mm–H:mm”文本。</summary>
    internal string RangeText()
    {
        string start = LocalStart.ToString("M/d H:mm", CultureInfo.CurrentCulture);
        string end = LocalEnd.ToString("H:mm", CultureInfo.CurrentCulture);
        if (LocalEnd.Date != LocalStart.Date) end = LocalEnd.ToString("M/d H:mm", CultureInfo.CurrentCulture);
        return start + "–" + end;
    }

    internal string LevelText()
    {
        switch (Level)
        {
            case ReminderLevel.AtTime: return "定点提醒";
            case ReminderLevel.Repeat: return "提前重复提醒";
            default: return "提前重复 + 完成询问";
        }
    }

    internal string StatusText(DateTime localNow)
    {
        if (Status == ReminderStatus.Done) return "已完成";
        if (Status == ReminderStatus.Cancelled) return "已取消";
        if (SnoozeUntilUtcTicks > 0 && SnoozeUntilUtcTicks > localNow.ToUniversalTime().Ticks) return "已稍后提醒";
        if (Muted) return "已收到";
        if (IsPast(localNow)) return "已结束";
        return "待提醒";
    }

    /// <summary>给聊天侧的最少信息：不暴露内部状态机细节。</summary>
    internal string ChatTargetText()
    {
        return RangeText() + " " + Title;
    }
}
