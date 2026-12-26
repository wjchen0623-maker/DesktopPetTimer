using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal enum ReminderPhase { Advance, Starting, Ongoing, Ended }

/// <summary>调度器判定为“此刻应当展示”的一条提醒。</summary>
internal sealed class ReminderOccurrence
{
    internal ReminderEvent Event;
    internal ReminderOccurrenceKind Kind;
    internal ReminderPhase Phase;
    internal bool IsTerminal;
    /// <summary>实际展示时刻（UTC），也是提醒点的身份。</summary>
    internal DateTimeOffset Due;
    /// <summary>本次消费掉的重复提醒槽位（UTC ticks）；0 表示没有。</summary>
    internal long ReminderSlotTicks;
    /// <summary>本次消费掉的完成询问槽位（UTC ticks）；0 表示没有。</summary>
    internal long AskSlotTicks;
    internal bool AsksPreparation;
    internal string Heading;
    internal string Message;
    internal string Detail;
}

/// <summary>
/// 纯调度逻辑：只依赖“传入的当前时间”和事件数据，便于用可控测试时钟验证。
/// 放在桌宠窗口之外，窗口只负责展示与收取回应。
/// </summary>
internal static class ReminderSchedule
{
    internal const int MaxSlotsPerEvent =
        (ReminderEvent.MaxLeadMinutes + ReminderEvent.MaxDurationDays * 1440) / ReminderEvent.MinRepeatMinutes + 1;
    internal const int DefaultSnoozeMinutes = 10;
    internal const int MaxSnoozeMinutes = 240;

    /// <summary>错过超过该时长的提醒不再弹出，避免休眠恢复后集中轰炸。</summary>
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    /// <summary>把本地墙上时钟换算成 UTC；夏令时跳变的空洞向前顺延一小时。</summary>
    internal static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        DateTime value = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(value)) value = value.AddHours(1);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(value, zone));
    }

    /// <summary>第二、三档的全部重复提醒点；第一档只有本地提醒时刻一个点。</summary>
    internal static IList<DateTimeOffset> ReminderSlots(ReminderEvent evt, TimeZoneInfo zone)
    {
        var slots = new List<DateTimeOffset>();
        if (evt == null) return slots;
        if (evt.Level == ReminderLevel.AtTime)
        {
            slots.Add(ToUtc(evt.LocalRemindAt, zone));
            return slots;
        }
        DateTime first = FirstReminder(evt);
        long endTicks = evt.LocalEnd > evt.LocalStart ? evt.LocalEnd.Ticks : evt.LocalStart.Ticks + TimeSpan.TicksPerMinute;
        int repeat = Math.Max(ReminderEvent.MinRepeatMinutes, evt.RepeatMinutes);
        for (int index = 0; index < MaxSlotsPerEvent; index++)
        {
            long minutes = (long)index * repeat;
            long ticks = first.Ticks + minutes * TimeSpan.TicksPerMinute;
            if (ticks >= endTicks || ticks > DateTime.MaxValue.Ticks) break;
            DateTime slot = new DateTime(ticks);
            slots.Add(ToUtc(slot, zone));
        }
        return slots;
    }

    internal static DateTime FirstReminder(ReminderEvent evt)
    {
        if (evt.Level == ReminderLevel.AtTime) return evt.LocalRemindAt;
        return new DateTime(Math.Max(0, evt.LocalStart.Ticks - Math.Max(0, evt.LeadMinutes) * TimeSpan.TicksPerMinute));
    }

    // 跳到本次可补发的时间窗。即使提前一年，也无需从首日重新枚举每个提醒点。
    private static long LatestRepeatSlot(ReminderEvent evt, DateTime first, DateTimeOffset now, TimeZoneInfo zone)
    {
        long step = Math.Max(ReminderEvent.MinRepeatMinutes, evt.RepeatMinutes) * TimeSpan.TicksPerMinute;
        long last = evt.LocalEnd > evt.LocalStart ? evt.LocalEnd.Ticks - 1 : evt.LocalStart.Ticks;
        long minUtc = Math.Max(now.UtcTicks - StaleAfter.Ticks, evt.LastFiredUtcTicks + 1);
        long upper, lower;
        if (zone.SupportsDaylightSavingTime)
        {
            // UTC 偏移最大为 14 小时。额外回看一天以包含夏令时空洞顺延后的提醒点。
            upper = now.UtcTicks + 14 * TimeSpan.TicksPerHour;
            lower = minUtc - 38 * TimeSpan.TicksPerHour;
        }
        else
        {
            upper = now.UtcTicks + zone.BaseUtcOffset.Ticks;
            lower = minUtc + zone.BaseUtcOffset.Ticks;
        }
        long cursor = Math.Min(last, upper);
        if (cursor < first.Ticks) return 0;
        cursor = first.Ticks + (cursor - first.Ticks) / step * step;
        long latest = 0;
        for (; cursor >= Math.Max(first.Ticks, lower); cursor -= step)
        {
            long slot = ToUtc(new DateTime(cursor), zone).UtcTicks;
            if (slot < minUtc || slot > now.UtcTicks) continue;
            latest = Math.Max(latest, slot);
            if (!zone.SupportsDaylightSavingTime) break;
        }
        return latest;
    }

    /// <summary>第三档的完成询问点；其他档位返回 null。</summary>
    internal static DateTimeOffset? AskSlot(ReminderEvent evt, TimeZoneInfo zone)
    {
        if (evt == null || evt.Level != ReminderLevel.RepeatWithAsk) return null;
        DateTime at = evt.AskTiming == ReminderAskTiming.AtStart ? evt.LocalStart :
            (evt.LocalEnd > evt.LocalStart ? evt.LocalEnd : evt.LocalStart);
        if (evt.AskTiming == ReminderAskTiming.BeforeStart)
            at = new DateTime(Math.Max(0, evt.LocalStart.Ticks - evt.AskLeadMinutes * TimeSpan.TicksPerMinute));
        return ToUtc(at, zone);
    }

    /// <summary>返回当前所有应当展示的提醒（每条事件最多一条：优先完成询问，其次稍后提醒，再次追提醒）。</summary>
    internal static List<ReminderOccurrence> Evaluate(IEnumerable<ReminderEvent> events, DateTimeOffset now, TimeZoneInfo zone,
        ReminderQuietHours quiet = null)
    {
        var due = new List<ReminderOccurrence>();
        if (events == null) return due;
        foreach (ReminderEvent evt in events.Where(item => item != null).OrderBy(item => item.LocalStart))
        {
            if (evt.Status != ReminderStatus.Pending) continue;
            if (ReminderStore.Study(evt) && evt.SnoozeUntilUtcTicks == 0 &&
                now - ToUtc(evt.LocalEnd, zone) > TimeSpan.FromMinutes(5)) continue;
            bool respectQuiet = quiet != null && quiet.Enabled && !evt.Important;
            if (respectQuiet && quiet.Contains(now, zone)) continue;

            DateTimeOffset? ask = AskSlot(evt, zone);
            bool askDue = ask.HasValue && ask.Value.UtcTicks > evt.LastAskUtcTicks &&
                ask.Value <= now && now - ask.Value <= StaleAfter && (!respectQuiet || !quiet.Contains(ask.Value, zone));

            if (evt.SnoozeUntilUtcTicks > now.UtcTicks && (!ReminderStore.Study(evt) || now < ToUtc(evt.LocalEnd,zone))) continue;
            bool snoozeDue = evt.SnoozeUntilUtcTicks > 0 && now.UtcTicks - evt.SnoozeUntilUtcTicks <= StaleAfter.Ticks;

            if (ReminderStore.Study(evt) && snoozeDue && (now.UtcTicks-evt.SnoozeUntilUtcTicks > TimeSpan.FromMinutes(5).Ticks ||
                (now < ToUtc(evt.LocalEnd,zone) && ToUtc(evt.LocalEnd,zone)-now < TimeSpan.FromMinutes(15)))) snoozeDue = false;
            if (snoozeDue && respectQuiet && quiet.Contains(new DateTimeOffset(evt.SnoozeUntilUtcTicks, TimeSpan.Zero), zone)) snoozeDue = false;

            long latestSlot = 0;
            if (!evt.Muted)
            {
                DateTime first = FirstReminder(evt);
                DateTime last = evt.Level == ReminderLevel.AtTime ? first : evt.LocalEnd;
                if (ToUtc(first, zone) <= now && now - ToUtc(last, zone) <= StaleAfter)
                {
                    latestSlot = evt.Level == ReminderLevel.AtTime ? ToUtc(first, zone).UtcTicks :
                        LatestRepeatSlot(evt, first, now, zone);
                    if (latestSlot <= evt.LastFiredUtcTicks || (respectQuiet && latestSlot > 0 &&
                        quiet.Contains(new DateTimeOffset(latestSlot, TimeSpan.Zero), zone))) latestSlot = 0;
                }
            }

            if (askDue)
            {
                // 完成询问优先；同一时刻的追提醒一并消费，避免随后再弹一次。
                ReminderOccurrence askOccurrence = Build(evt, ReminderOccurrenceKind.Ask, ask.Value, 0, ask.Value.UtcTicks, now, zone);
                askOccurrence.ReminderSlotTicks = Math.Max(latestSlot, snoozeDue ? evt.SnoozeUntilUtcTicks : 0);
                due.Add(askOccurrence);
                continue;
            }
            if (snoozeDue)
            {
                var snooze = new DateTimeOffset(evt.SnoozeUntilUtcTicks, TimeSpan.Zero);
                due.Add(Build(evt, ReminderOccurrenceKind.Snooze, snooze, Math.Max(latestSlot, snooze.UtcTicks), 0, now, zone));
                continue;
            }
            if (ReminderStore.Study(evt) && latestSlot != 0 && (now.UtcTicks - latestSlot > TimeSpan.FromMinutes(5).Ticks ||
                (now < ToUtc(evt.LocalEnd,zone) && ToUtc(evt.LocalEnd,zone)-now < TimeSpan.FromMinutes(15))))
                latestSlot = 0;
            if (latestSlot != 0)
            {
                var slot = new DateTimeOffset(latestSlot, TimeSpan.Zero);
                due.Add(Build(evt, ReminderOccurrenceKind.Reminder, slot, latestSlot, 0, now, zone));
            }
        }
        return due;
    }

    // 返回本次日程下一个可进入队列的时刻。复用实际调度判定，不消费提醒点或改变用户回应。
    internal static DateTimeOffset? NextNotification(ReminderEvent evt, DateTimeOffset now, TimeZoneInfo zone, ReminderQuietHours quiet)
    {
        if (evt == null || evt.Status != ReminderStatus.Pending) return null;
        if (evt.Important || (quiet != null && !quiet.Enabled)) quiet = null;
        var one = new[] { evt };
        var cursor = now.ToUniversalTime();
        if (evt.SnoozeUntilUtcTicks > cursor.UtcTicks)
        {
            cursor = new DateTimeOffset(evt.SnoozeUntilUtcTicks, TimeSpan.Zero);
            if (ReminderStore.Study(evt) && cursor > ToUtc(evt.LocalEnd, zone))
                cursor = ToUtc(evt.LocalEnd, zone) > now ? ToUtc(evt.LocalEnd, zone) : now;
        }
        if (quiet != null) cursor = quiet.NextAllowed(cursor, zone);
        if (Evaluate(one, cursor, zone, quiet).Count != 0) return cursor;

        var next = AskSlot(evt, zone);
        if (next.HasValue && (next.Value <= cursor || next.Value.UtcTicks <= evt.LastAskUtcTicks ||
            Evaluate(one, next.Value, zone, quiet).Count == 0)) next = null;
        if (evt.Muted) return next;
        var first = FirstReminder(evt);
        if (evt.Level == ReminderLevel.AtTime)
        {
            var at = ToUtc(first, zone);
            return at > cursor && Evaluate(one, at, zone, quiet).Count != 0 ? at : next;
        }

        // 直接从尚未消费的窗口开始。夏令时跳变附近仍需比较顺延前后的实际发生顺序。
        long lower = Math.Max(cursor.UtcTicks, evt.LastFiredUtcTicks);
        long local = zone.SupportsDaylightSavingTime ? lower - 38 * TimeSpan.TicksPerHour : lower + zone.BaseUtcOffset.Ticks;
        long step = Math.Max(ReminderEvent.MinRepeatMinutes, evt.RepeatMinutes) * TimeSpan.TicksPerMinute;
        long start = first.Ticks + Math.Max(0, (local - first.Ticks) / step) * step;
        long end = evt.LocalEnd > evt.LocalStart ? evt.LocalEnd.Ticks - 1 : evt.LocalStart.Ticks;
        for (long ticks = start; ticks <= end; ticks += step)
        {
            if (next.HasValue && ticks > next.Value.UtcTicks + 14 * TimeSpan.TicksPerHour) break;
            var at = ToUtc(new DateTime(ticks), zone);
            if (at.UtcTicks <= lower || (next.HasValue && at >= next.Value)) continue;
            if (quiet != null && quiet.Contains(at, zone))
            {
                if (!zone.SupportsDaylightSavingTime)
                {
                    int minutes = (quiet.EndMinute - (int)(ticks / TimeSpan.TicksPerMinute % 1440) + 1440) % 1440;
                    ticks += (minutes * TimeSpan.TicksPerMinute - 1) / step * step;
                }
                continue;
            }
            if (Evaluate(one, at, zone, quiet).Count == 0) continue;
            next = at;
            if (!zone.SupportsDaylightSavingTime) break;
        }
        return next;
    }

    internal static ReminderOccurrence Build(ReminderEvent evt, ReminderOccurrenceKind kind, DateTimeOffset at,
        long reminderSlotTicks, long askSlotTicks, DateTimeOffset now, TimeZoneInfo zone)
    {
        string startClock = evt.LocalStart.ToString("H:mm", CultureInfo.CurrentCulture);
        DateTimeOffset start = ToUtc(evt.LocalStart, zone), end = ToUtc(evt.LocalEnd, zone);
        DateTime today = TimeZoneInfo.ConvertTime(now, zone).Date;
        string when = evt.LocalStart.Date == today ? "今天 " + startClock : evt.LocalStart.ToString("M/d H:mm", CultureInfo.CurrentCulture);
        var occurrence = new ReminderOccurrence
        {
            Event = evt,
            Kind = kind,
            IsTerminal = now >= end,
            Phase = now < start ? ReminderPhase.Advance :
                now - start < TimeSpan.FromMinutes(1) && (now < end || end == start) ? ReminderPhase.Starting :
                now < end ? ReminderPhase.Ongoing : ReminderPhase.Ended,
            Due = at,
            ReminderSlotTicks = reminderSlotTicks,
            AskSlotTicks = askSlotTicks
        };
        if (kind == ReminderOccurrenceKind.Ask && evt.AskTiming != ReminderAskTiming.BeforeStart)
        {
            occurrence.Heading = "完成询问";
            occurrence.Message = string.Format("{0} 的「{1}」完成了吗？", when, evt.Title);
            occurrence.Detail = evt.LocalEnd > evt.LocalStart ? "这段时间的事，做完了就告诉我。" : "到点了，完成了就告诉我。";
        }
        else if (kind == ReminderOccurrenceKind.Ask && now < start)
        {
            occurrence.AsksPreparation = true;
            occurrence.Heading = "开始前询问";
            occurrence.Message = string.Format("{0} 开始的「{1}」，准备好了吗？", when, evt.Title);
            occurrence.Detail = FormatTimeUntilStart(start - now) + "开始。";
        }
        else
        {
            // 迟到的准备询问按实际进度提示，仍消费原询问点。
            occurrence.Heading = kind == ReminderOccurrenceKind.Snooze ? "再次提醒" : "日程提醒";
            switch (occurrence.Phase)
            {
                case ReminderPhase.Advance:
                    occurrence.Message = string.Format("「{0}」将在{1}开始。", evt.Title, when);
                    occurrence.Detail = FormatTimeUntilStart(start - now) + "开始。";
                    break;
                case ReminderPhase.Starting:
                    occurrence.Message = string.Format("{0} 的「{1}」到时间了。", when, evt.Title);
                    occurrence.Detail = now < end ? "现在进行中。" : "";
                    break;
                case ReminderPhase.Ongoing:
                    occurrence.Message = string.Format("{0} 开始的「{1}」正在进行。", when, evt.Title);
                    occurrence.Detail = "计划于 " + evt.LocalEnd.ToString(evt.LocalEnd.Date == today ? "H:mm" : "M/d H:mm",
                        CultureInfo.CurrentCulture) + " 结束。";
                    break;
                default:
                    occurrence.Message = string.Format("{0} 的「{1}」已过预定时间。", when, evt.Title);
                    occurrence.Detail = "原定时间 " + evt.RangeText();
                    break;
            }
        }
        if (ReminderStore.Study(evt))
        {
            bool pause = now < ToUtc(evt.LocalEnd, zone);
            occurrence.Heading = pause ? "中场休息" : "本节时间到";
            occurrence.Message = evt.Title;
            occurrence.Detail = pause ? "休息一下，活动活动。"+startClock+" 结束本节。" : "记下进度和卡点，准备收尾。";
        }
        if (ReminderStore.Study(evt) && kind==ReminderOccurrenceKind.Snooze && now < ToUtc(evt.LocalEnd,zone))
        {
            occurrence.Heading = "休息结束";
            occurrence.Detail = "准备继续？本节仍在 "+startClock+" 收尾。";
        }
        if (evt.Recurrence != null)
            occurrence.Detail = evt.Recurrence.Label + (string.IsNullOrEmpty(occurrence.Detail) ? "" : " · " + occurrence.Detail);
        return occurrence;
    }

    internal static ReminderOccurrence Refresh(ReminderOccurrence item, DateTimeOffset now, TimeZoneInfo zone)
    {
        return Build(item.Event, item.Kind, item.Due, item.ReminderSlotTicks, item.AskSlotTicks, now, zone);
    }

    internal static string FormatTimeUntilStart(TimeSpan remaining)
    {
        if (remaining.TotalMinutes < 1) return "还有不到 1m";
        var rounded = TimeSpan.FromMinutes(Math.Round(remaining.TotalMinutes, MidpointRounding.AwayFromZero));
        if (rounded.Days > 0) return string.Format("还有约 {0}d {1}h {2}m", rounded.Days, rounded.Hours, rounded.Minutes);
        if (rounded.Hours > 0) return string.Format("还有约 {0}h {1}m", rounded.Hours, rounded.Minutes);
        return string.Format("还有约 {0}m", rounded.Minutes);
    }

    /// <summary>
    /// 生成可交给聊天的提醒信息；只在事件临近（已开始或 30 分钟内开始）时返回，
    /// 已确认、已完成或太远的事件不进入聊天。
    /// </summary>
    internal static ReminderChatHint BuildChatHint(ReminderEvent evt, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (evt == null || evt.Status != ReminderStatus.Pending || evt.Muted || evt.SnoozeUntilUtcTicks > now.UtcTicks) return null;
        DateTimeOffset start = ToUtc(evt.LocalStart, zone);
        DateTimeOffset end = ToUtc(evt.LocalEnd, zone);
        if (start - now > TimeSpan.FromMinutes(30) ||
            (end > start ? now > end : now - start > TimeSpan.FromMinutes(30))) return null;

        DateTime localNow = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        string greeting;
        if (now < start)
        {
            string when = evt.LocalStart.Date == localNow.Date ?
                "今天 " + evt.LocalStart.ToString("H:mm", CultureInfo.CurrentCulture) :
                evt.LocalStart.ToString("M/d H:mm", CultureInfo.CurrentCulture);
            greeting = string.Format("{0} 有「{1}」，准备得怎么样了？", when, evt.Title);
        }
        else greeting = string.Format("「{0}」的时间到了，还顺利吗？", evt.Title);

        return new ReminderChatHint
        {
            EventId = evt.Id,
            Title = evt.Title,
            TargetText = evt.ChatTargetText(),
            Greeting = greeting,
            LocalStart = evt.LocalStart,
            LocalEnd = evt.LocalEnd,
            Status = evt.Status,
            Revision = evt.UpdatedUtcTicks,
            AllowModel = evt.AllowModelGreeting
        };
    }

    /// <summary>“收到”：停止本轮后续追提醒，但保留第三档的完成询问。</summary>
    internal static void Acknowledge(ReminderEvent evt, DateTimeOffset now)
    {
        if (evt == null) return;
        evt.PendingCard = null;
        evt.Muted = true;
        evt.SnoozeUntilUtcTicks = 0;
        evt.UpdatedUtcTicks = now.UtcTicks;
    }

    /// <summary>“稍后”：取消静音并生成一个一次性提醒点。</summary>
    internal static void Snooze(ReminderEvent evt, DateTimeOffset now, int minutes)
    {
        if (evt == null) return;
        int delay = Math.Max(1, Math.Min(MaxSnoozeMinutes, minutes <= 0 ? DefaultSnoozeMinutes : minutes));
        evt.Muted = false;
        evt.PendingCard = null;
        evt.SnoozeUntilUtcTicks = now.AddMinutes(delay).UtcTicks;
        evt.UpdatedUtcTicks = now.UtcTicks;
    }

    /// <summary>“已完成”：关闭这条事件后续的所有提醒。</summary>
    internal static void Complete(ReminderEvent evt, DateTimeOffset now)
    {
        if (evt == null) return;
        evt.PendingCard = null;
        evt.Status = ReminderStatus.Done;
        evt.Muted = true;
        evt.SnoozeUntilUtcTicks = 0;
        evt.UpdatedUtcTicks = now.UtcTicks;
    }

    internal static void Restore(ReminderEvent evt, DateTimeOffset now, TimeZoneInfo zone)
    {
        evt.PendingCard = null;
        evt.Status = ReminderStatus.Pending;
        evt.Muted = false;
        evt.LastFiredUtcTicks = now.UtcTicks;
        evt.LastAskUtcTicks = now.UtcTicks;
        // 定点已过时补一次；重复提醒从恢复后的下一个原定时刻继续。
        evt.SnoozeUntilUtcTicks = evt.Level == ReminderLevel.AtTime && ToUtc(evt.LocalRemindAt, zone) <= now ? now.UtcTicks : 0;
        evt.UpdatedUtcTicks = now.UtcTicks;
    }

    internal static void Cancel(ReminderEvent evt, DateTimeOffset now)
    {
        if (evt == null) return;
        evt.PendingCard = null;
        evt.Status = ReminderStatus.Cancelled;
        evt.SnoozeUntilUtcTicks = 0;
        evt.UpdatedUtcTicks = now.UtcTicks;
    }

    /// <summary>展示之后记录消费掉的槽位，保证重启或重复检查不会再次弹出。</summary>
    internal static void MarkShown(ReminderEvent evt, ReminderOccurrence occurrence, DateTimeOffset now)
    {
        if (evt == null || occurrence == null) return;
        evt.PendingCard = occurrence.Kind;
        evt.TerminalCard = occurrence.IsTerminal;
        if (evt.SnoozeUntilUtcTicks <= now.UtcTicks) evt.SnoozeUntilUtcTicks = 0;
        if (occurrence.ReminderSlotTicks > 0 && occurrence.ReminderSlotTicks > evt.LastFiredUtcTicks)
            evt.LastFiredUtcTicks = occurrence.ReminderSlotTicks;
        if (occurrence.AskSlotTicks > 0 && occurrence.AskSlotTicks > evt.LastAskUtcTicks)
            evt.LastAskUtcTicks = occurrence.AskSlotTicks;
        evt.UpdatedUtcTicks = now.UtcTicks;
    }
}
