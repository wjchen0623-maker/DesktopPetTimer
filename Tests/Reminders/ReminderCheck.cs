using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// 日程提醒的纯逻辑检查：用固定 UTC+8 时区和可控“当前时间”，
/// 验证三档发生点、收到/稍后/完成语义、重启不重复与错过恢复。
/// 不创建窗口、不读本地配置。
/// </summary>
internal static class ReminderCheck
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Test/UTC+8",
        TimeSpan.FromHours(8), "UTC+8", "UTC+8");

    [STAThread]
    private static int Main()
    {
        try
        {
            AtTimeOnlyFiresOnce();
            NextNotification();
            RepeatCadenceAndAcknowledge();
            RemainingTimeText();
            PhaseAwareMessages();
            RotateRoleLines();
            SnoozeCreatesOneNewPoint();
            LongGapKeepsOnlyLatest();
            DoneClosesFutureReminders();
            AskAtEndSurvivesAcknowledge();
            AskAtStart();
            AskBeforeStart();
            QueuePriorityAndExpiry();
            QueueBrowseAndCollect();
            FairRepeats();
            EditTerminalCard();
            QuietHours();
            ClockChanges();
            RollbackPendingCards();
            RestartDoesNotRepeat();
            StoreRoundTrip();
            DamagedRows();
            ArchiveHistory();
            HistoryResults();
            RestoreBeforeEnd();
            DayMirror();
            ChatHint();
            ValidationRules();
            SlotCapAndMidnight();
            Console.WriteLine("All reminder scheduler checks passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.ToString());
            return 1;
        }
    }

    private static ReminderEvent EventAt(DateTime start, DateTime end, ReminderLevel level)
    {
        var evt = new ReminderEvent
        {
            Title = "整理实验记录",
            LocalStart = start,
            LocalEnd = end,
            Level = level,
            LocalRemindAt = start,
            LeadMinutes = 120,
            RepeatMinutes = 30
        };
        return evt;
    }

    private static DateTime Local(int day, int hour, int minute)
    {
        return new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Unspecified);
    }

    private static DateTimeOffset At(int day, int hour, int minute)
    {
        return new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(8));
    }

    private static void NextNotification()
    {
        var quiet = new ReminderQuietHours { Enabled = true };
        var evt = EventAt(Local(3,7,30), Local(3,9,0), ReminderLevel.RepeatWithAsk);
        var now = At(2,21,59);
        evt.LeadMinutes = 540;
        Require(ReminderSchedule.NextNotification(evt, now, Zone, quiet) == At(3,8,0), "跨夜跳过免打扰");
        evt.Important = true;
        Require(ReminderSchedule.NextNotification(evt, now, Zone, quiet) == At(2,22,30), "重要事项继续提醒");
        evt.Important = false;
        now = At(3,8,0);
        Require(ReminderSchedule.NextNotification(evt, now, Zone, quiet) == now && evt.LastFiredUtcTicks == 0,"预览不消费");
        ReminderSchedule.MarkShown(evt, ReminderSchedule.Evaluate(new[] { evt }, now, Zone, quiet).Single(), now);
        Require(ReminderSchedule.NextNotification(evt, now, Zone, quiet) == At(3,8,30), "跳过已展示点");
        ReminderSchedule.Snooze(evt,now,40);
        Require(ReminderSchedule.NextNotification(evt, now, Zone, quiet) == At(3,8,40), "稍后覆盖重复提醒");
        ReminderSchedule.Acknowledge(evt,now);
        Require(ReminderSchedule.NextNotification(evt, now, Zone, quiet) == At(3,9,0), "收到后保留完成询问");
        ReminderSchedule.Complete(evt,now);
        Require(!ReminderSchedule.NextNotification(evt, now, Zone, quiet).HasValue, "完成后无下次");
        evt = EventAt(Local(3,7,30), Local(3,9,0), ReminderLevel.AtTime);
        Require(!ReminderSchedule.NextNotification(evt, At(2,20,0), Zone, quiet).HasValue, "免打扰定点不顺延");
        evt.Level = ReminderLevel.Repeat;
        evt.LeadMinutes = ReminderEvent.MaxLeadMinutes;
        evt.RepeatMinutes = ReminderEvent.MinRepeatMinutes;
        evt.LastFiredUtcTicks = now.UtcTicks;
        Require(ReminderSchedule.NextNotification(evt,now,Zone,quiet) == now.AddMinutes(5), "长提前窗口跳过旧点");
        Console.WriteLine("PASS 下次提醒跨夜、重要、待响应、稍后、静音、完成、免打扰与长提前窗口");
    }

    private static void AtTimeOnlyFiresOnce()
    {
        ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.AtTime);
        evt.LocalRemindAt = Local(2, 15, 0);
        var list = new List<ReminderEvent> { evt };
        Require(ReminderSchedule.Evaluate(list, At(2, 14, 59), Zone).Count == 0, "第一档：到点之前不提醒");
        List<ReminderOccurrence> due = ReminderSchedule.Evaluate(list, At(2, 15, 0), Zone);
        Require(due.Count == 1 && due[0].Kind == ReminderOccurrenceKind.Reminder, "第一档：到点提醒一次");
        Require(due[0].Message.Contains("15:00") && due[0].Message.Contains("整理实验记录"), "第一档：提示包含提醒时刻与标题");
        ReminderSchedule.MarkShown(evt, due[0], At(2, 15, 0));
        Require(ReminderSchedule.Evaluate(list, At(2, 15, 1), Zone).Count == 0, "第一档：展示过不重复");
        Console.WriteLine("PASS 第一档定点提醒只出现一次，并区分提醒时刻");
    }

    private static void RepeatCadenceAndAcknowledge()
    {
        ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.Repeat);
        var list = new List<ReminderEvent> { evt };
        IList<DateTimeOffset> slots = ReminderSchedule.ReminderSlots(evt, Zone);
        Require(slots.Count == 6, "第二档：13:00–15:30 共 6 个提醒点，实际 " + slots.Count);
        Require(slots[0] == At(2, 13, 0) && slots[5] == At(2, 15, 30), "第二档：首尾提醒点正确");

        List<ReminderOccurrence> due = ReminderSchedule.Evaluate(list, At(2, 13, 0), Zone);
        Require(due.Count == 1 && due[0].Kind == ReminderOccurrenceKind.Reminder, "第二档：提前量开始提醒");
        MarkAll(evt, due, At(2, 13, 0));
        Require(ReminderSchedule.Evaluate(list, At(2, 13, 10), Zone).Count == 0, "第二档：间隔未到不提醒");
        due = ReminderSchedule.Evaluate(list, At(2, 13, 30), Zone);
        Require(due.Count == 1, "第二档：间隔到点再次提醒");

        ReminderSchedule.Acknowledge(evt, At(2, 13, 30));
        MarkAll(evt, due, At(2, 13, 30));
        Require(ReminderSchedule.Evaluate(list, At(2, 14, 0), Zone).Count == 0, "收到：停止本轮后续追提醒");
        Console.WriteLine("PASS 第二档按提前量与间隔提醒，收到后停止追提醒");
    }

    private static void ClockChanges()
    {
        var evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.Repeat);
        var afterJump = At(2, 14, 32);
        var latest = ReminderSchedule.Evaluate(new[] { evt }, afterJump, Zone).Single();
        Require(latest.Due == At(2, 14, 30), "向前校时只取最近提醒");
        ReminderSchedule.MarkShown(evt, latest, afterJump);
        Require(ReminderSchedule.Evaluate(new[] { evt }, At(2, 14, 0), Zone).Count == 0 &&
            ReminderSchedule.Evaluate(new[] { evt }, afterJump, Zone).Count == 0, "时钟回拨再前进不会重复提醒");
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        Require(ReminderSchedule.ToUtc(new DateTime(2026,3,8,2,15,0), eastern).UtcDateTime.Hour == 7 &&
            ReminderSchedule.ToUtc(new DateTime(2026,11,1,1,15,0), eastern).UtcDateTime.Hour == 6,
            "夏令时缺口顺延，重复时段采用标准时间");
    }

    private static void RollbackPendingCards()
    {
        var queue = new ReminderQueue();
        var normal = EventAt(Local(2,9,0),Local(2,11,0),ReminderLevel.AtTime);
        var urgent = EventAt(Local(2,9,1),Local(2,11,0),ReminderLevel.AtTime);
        urgent.Important = true;
        var events = new List<ReminderEvent> { normal, urgent };
        bool resumed;
        var first = queue.Select(events,null,At(2,9,0),Zone,null,out resumed);
        ReminderSchedule.MarkShown(normal,first,At(2,9,0));
        var second = queue.Select(events,first,At(2,9,1),Zone,null,out resumed);
        Require(second.Event == urgent,"重要卡片打断普通卡");
        ReminderSchedule.MarkShown(urgent,second,At(2,9,1));
        ReminderSchedule.Acknowledge(urgent,At(2,9,1));
        var earlier = At(2,8,55);
        var early = queue.Select(events,null,earlier,Zone,null,out resumed);
        Console.WriteLine("回拨至 08:55，09:00 卡片提前恢复=" + (early != null) +
            "，待处理数=" + queue.Pending(events,earlier,Zone,null).Count);
        Require(early == null && !queue.Pending(events,earlier,Zone,null).Any() &&
            queue.Select(events,null,earlier,Zone,null,out resumed,normal) == null,"回拨后不得提前恢复被打断的卡片");
        events = events.Select(e => RoundTrip(e)).ToList();
        queue = new ReminderQueue();
        Require(!queue.Pending(events,earlier,Zone,null).Any(),"重读进度后也不提前展示");
        var later = At(2,9,2);
        Require(queue.Select(events,null,later,Zone,null,out resumed) == null &&
            queue.Pending(events,later,Zone,null).Single().Event.Id == normal.Id,"再次越过仅恢复未回应卡的收纳入口");

        ReminderSchedule.Snooze(events[0],later,10);
        var snooze = queue.Select(events,null,At(2,9,25),Zone,null,out resumed);
        Require(snooze.Kind == ReminderOccurrenceKind.Snooze && snooze.Due == At(2,9,12),"唤醒后补稍后提醒");
        ReminderSchedule.MarkShown(events[0],snooze,At(2,9,25));
        Require(queue.Select(events,snooze,At(2,9,10),Zone,null,out resumed) == null &&
            queue.Pending(events,At(2,9,12),Zone,null).Count == 1,"回拨到稍后时刻前暂时隐藏卡片");
        ReminderSchedule.Acknowledge(events[0],At(2,9,13));
        events = events.Select(e => RoundTrip(e)).ToList();
        Require(!queue.Pending(events,At(2,9,25),Zone,null).Any(),"稍后收到并重新读取后不再补发");

        var ask = EventAt(Local(2,9,0),Local(2,10,0),ReminderLevel.RepeatWithAsk);
        ReminderSchedule.Acknowledge(ask,At(2,9,5));
        events = new List<ReminderEvent> { ask };
        var wake = At(2,10,30);
        var card = queue.Select(events,null,wake,Zone,null,out resumed);
        Require(card.Kind == ReminderOccurrenceKind.Ask,"收到后醒来仍补结束询问");
        ReminderSchedule.MarkShown(ask,card,wake);
        var beforeEnd = At(2,9,59);
        Require(queue.Select(events,card,beforeEnd,Zone,null,out resumed) == null &&
            !queue.Pending(events,beforeEnd,Zone,null).Any(),"回拨到结束前撤下补发的结束询问");
        Require(!queue.Pending(events,At(2,10,0),Zone,null).Any() &&
            queue.Select(events,null,wake,Zone,null,out resumed) == null,"回拨后不重开旧询问的一分钟回应窗口");
        Console.WriteLine("PASS 回拨隐藏未来卡片，再次前进未回应项仅收纳，已收到项和结束询问均不重弹");
    }

    private static void QuietHours()
    {
        var quiet = new ReminderQuietHours { Enabled = true };
        var evt = EventAt(Local(2, 22, 0), Local(3, 9, 0), ReminderLevel.AtTime);
        evt.LocalRemindAt = evt.LocalStart;
        var events = new[] { evt };
        Require(!quiet.Contains(At(2, 21, 59), Zone) && quiet.Contains(At(2, 22, 0), Zone) && !quiet.Contains(At(3, 8, 0), Zone), "跨午夜免打扰边界");
        Require(ReminderSchedule.Evaluate(events, At(3, 8, 0), Zone, quiet).Count == 0, "夜间错过的定点醒来后跳过");
        evt.Important = true;
        string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            var store = new ReminderStore(folder);
            Require(store.SaveQuietHours(quiet, events), "保存免打扰");
            store = new ReminderStore(folder);
            var saved = store.Load();
            Require(store.QuietHours.Enabled && ReminderSchedule.Evaluate(saved, At(2, 22, 0), Zone, store.QuietHours).Count == 1, "重要日程重启后仍可提醒");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    private static void QueuePriorityAndExpiry()
    {
        var queue = new ReminderQueue();
        var a = EventAt(Local(2, 9, 0), Local(2, 11, 0), ReminderLevel.AtTime);
        var b = EventAt(Local(2, 9, 1), Local(2, 11, 0), ReminderLevel.AtTime);
        b.Important = true;
        var events = new List<ReminderEvent> { a, b };
        var now = At(2, 9, 1);
        bool resumed;
        var card = queue.Select(events, null, now, Zone, null, out resumed);
        Require(card.Event == b && a.LastFiredUtcTicks == 0, "多条同时待处理时重要事项优先，未展示的卡不消费");
        ReminderSchedule.MarkShown(b, card, now);
        Require(queue.Select(events, card, now.AddSeconds(59), Zone, null, out resumed) == card, "普通提醒不立即覆盖重要提醒");
        card = queue.Select(events, card, now.AddMinutes(1), Zone, null, out resumed);
        Require(card.Event == a && !resumed, "重要卡未回应也不会永久阻塞普通提醒");
        ReminderSchedule.MarkShown(a, card, now.AddMinutes(1));
        events.Remove(b);
        Require(queue.Select(events, null, now.AddMinutes(2), Zone, null, out resumed) == null, "删除被打断的卡片后不再恢复");
        var ask = EventAt(Local(2, 9, 0), Local(2, 10, 0), ReminderLevel.RepeatWithAsk);
        events.Add(ask);
        now = At(2, 10, 30);
        card = queue.Select(events, null, now, Zone, null, out resumed);
        Require(card.Kind == ReminderOccurrenceKind.Ask, "醒来补发结束询问");
        ReminderSchedule.MarkShown(ask, card, now);
        Require(queue.Select(events, card, now.AddSeconds(59), Zone, null, out resumed) == card &&
            queue.Select(events, card, now.AddMinutes(1), Zone, null, out resumed) == null && !ask.Muted, "补发从实际展示起计时，超时不代为确认");
        Console.WriteLine("PASS 并发优先级、挂起删除、结束询问的回应时间");
    }

    private static void EditTerminalCard()
    {
        var now = At(2,10,0);
        foreach (bool move in new[] { false, true })
        {
            var queue = new ReminderQueue();
            var instant = EventAt(Local(2,10,0),Local(2,10,0),ReminderLevel.AtTime);
            var events = new List<ReminderEvent>{ instant };
            bool resumed;
            var card = queue.Select(events,null,now,Zone,null,out resumed);
            ReminderSchedule.MarkShown(instant,card,now);
            var edit = instant.Clone();
            edit.Title = "新标题";
            if (move) edit.LocalStart = edit.LocalEnd = edit.LocalRemindAt = Local(2,10,5);
            Require(edit.Validate(Local(2,10,0).AddSeconds(20),instant) == null,"当前分钟的瞬时日程允许保存");
            queue.OnEdit(instant,edit);
            Require(!queue.KeepTerminal(instant,now.AddSeconds(20)) &&
                queue.KeepTerminal(edit,now.AddSeconds(59)) == !move &&
                !queue.KeepTerminal(edit,now.AddMinutes(1)),"改名保留原截止时间，改期不继承应答窗口");
        }
        Console.WriteLine("PASS 瞬时日程改名保留原应答截止时间，改期清除");
    }

    private static void FairRepeats()
    {
        var events = Enumerable.Range(0,8).Select(i => {
            var item = EventAt(Local(2,10,0),Local(2,11,0),ReminderLevel.Repeat);
            item.Id = "fair-" + i;
            item.LeadMinutes = 0;
            item.RepeatMinutes = 5;
            return item;
        }).ToList();
        var counts = new int[events.Count];
        var queue = new ReminderQueue();
        ReminderOccurrence current = null;
        for (int seconds = 0; seconds < 3600; seconds += 10)
        {
            var now = At(2,10,0).AddSeconds(seconds);
            bool resumed;
            var next = queue.Select(events,current,now,Zone,null,out resumed);
            if (next != null && next != current && !resumed)
            {
                Require(now-next.Due < TimeSpan.FromMinutes(5),"展示最新一轮，不补放旧点");
                counts[events.IndexOf(next.Event)]++;
                ReminderSchedule.MarkShown(next.Event,next,now);
            }
            current = next;
        }
        Console.WriteLine("8 条并发一小时展示次数 " + string.Join(",",counts));
        Require(counts.Min() > 0 && counts.Max() - counts.Min() <= 1,"新一轮不能挤掉上轮等待中的日程");
    }

    private static void QueueBrowseAndCollect()
    {
        var queue = new ReminderQueue();
        var a = EventAt(Local(2, 10, 0), Local(2, 11, 0), ReminderLevel.Repeat);
        var b = EventAt(Local(2, 9, 30), Local(2, 11, 0), ReminderLevel.AtTime);
        var c = EventAt(Local(2, 9, 40), Local(2, 11, 0), ReminderLevel.AtTime);
        b.Important = true;
        var events = new List<ReminderEvent> { a, b, c };
        var now = At(2, 9, 45);
        bool resumed;
        var items = queue.Pending(events, now, Zone, null);
        Require(items.Count == 3 && items[0].Event == b && items[1].Event == a &&
            events.All(item => item.LastFiredUtcTicks == 0), "查看排序不消费任何提醒");
        var card = queue.Select(events, null, now, Zone, null, out resumed);
        ReminderSchedule.MarkShown(b, card, now);
        card = queue.Select(events, card, now, Zone, null, out resumed, c);
        Require(card.Event == c && !resumed && !b.Muted && a.LastFiredUtcTicks == 0, "直接跳到第三项，第二项仍待展示");
        ReminderSchedule.MarkShown(c, card, now);
        card = queue.Select(events, card, now, Zone, null, out resumed, b);
        Require(resumed && card.Event == b && queue.Pending(events, now, Zone, null).Count == 3, "浏览已有卡片不重复触发");
        queue.Fold();
        var fresh = queue.Select(events, null, now, Zone, null, out resumed);
        Require(!resumed && fresh.Event == a, "收起不吞掉未展示的提醒");
        ReminderSchedule.MarkShown(a, fresh, now);
        Require(queue.Select(events, fresh, now.AddMinutes(1), Zone, null, out resumed) == null, "满一分钟收纳");
        var restarted = new ReminderQueue();
        var saved = events.Select(item => RoundTrip(item)).ToList();
        Require(restarted.Select(saved, null, now.AddMinutes(2), Zone, null, out resumed) == null &&
            restarted.Pending(saved, now.AddMinutes(2), Zone, null).Count == 3, "冷启动只恢复收纳，不重弹");
        var quiet = new ReminderQuietHours { Enabled = true, StartMinute = 540, EndMinute = 600 };
        Require(restarted.Pending(saved, now.AddMinutes(2), Zone, quiet).Single().Event.Important, "免打扰隐藏普通收纳卡");
        var repeat = restarted.Pending(saved, At(2, 10, 0), Zone, null);
        Require(repeat.Count == 3 && repeat.Single(item => item.Event == saved[0]).Due == At(2, 10, 0), "追提醒覆盖旧卡并保持一条");
        ReminderSchedule.Snooze(saved[0], now, 10);
        ReminderSchedule.Acknowledge(saved[1], now);
        ReminderSchedule.Complete(saved[2], now);
        Require(restarted.Pending(saved, now, Zone, null).Count == 0 && saved.All(item => !RoundTrip(item).PendingCard.HasValue),
            "三种回应清除收纳标志");
        var legacy = ReminderStore.ReminderRecord.FromEvent(b);
        legacy.PendingCard = 0;
        Require(!legacy.ToEvent().PendingCard.HasValue, "旧档案不凭最后展示时刻恢复收纳卡");
        Console.WriteLine("PASS 多事件浏览、收纳、免打扰、重启静默恢复、三种回应和旧档兼容");
    }

    private static void AskBeforeStart()
    {
        var evt = EventAt(Local(3, 0, 10), Local(3, 1, 0), ReminderLevel.RepeatWithAsk);
        evt.AskTiming = ReminderAskTiming.BeforeStart;
        evt.AskLeadMinutes = 35;
        evt.LeadMinutes = 0;
        evt = ReminderStore.ReminderRecord.FromEvent(evt).ToEvent();
        Require(ReminderSchedule.Evaluate(new[] { evt }, At(2, 23, 34), Zone).Count == 0, "提前询问尚未到点");
        var due = ReminderSchedule.Evaluate(new[] { evt }, At(2, 23, 35), Zone).Single();
        Require(due.Kind == ReminderOccurrenceKind.Ask && due.Message.Contains("准备"), "提前询问独立跨日");
        ReminderSchedule.MarkShown(evt, due, At(2, 23, 35));
        Require(ReminderSchedule.Evaluate(new[] { evt }, At(3, 0, 10), Zone).Single().Kind == ReminderOccurrenceKind.Reminder, "提前询问保留后续定点");
    }

    private static void RotateRoleLines()
    {
        var picker = new ReminderLinePicker();
        var lines = new Dictionary<string,string[]> {
            { "advance", new[] { "甲·{title}", "乙·{title}" } },
            { "upcoming", new[] { "问一·{title}", "问二·{title}" } }
        };
        var voice = new ReminderVoice { variants = lines, starting = "开始·{title}" };
        voice.Validate();
        var evt = EventAt(Local(4,15,0), Local(4,16,0), ReminderLevel.Repeat);
        evt.Title = "测试{end}";
        var a = ReminderSchedule.Evaluate(new[] {evt}, At(4,13,0), Zone).Single();
        var b = ReminderSchedule.Evaluate(new[] {evt}, At(4,13,30), Zone).Single();
        var c = ReminderSchedule.Evaluate(new[] {evt}, At(4,14,0), Zone).Single();
        Require(voice.Message(a,picker) == "甲·测试{end}" && voice.Message(b,picker) == "乙·测试{end}" &&
            voice.Message(ReminderSchedule.Refresh(a,At(4,13,1),Zone),picker) == "甲·测试{end}" &&
            voice.Message(c,picker) == "甲·测试{end}", "轮换、重绘稳定、标题中的占位符按原文显示");
        Require(new ReminderVoice { variants = lines }.Message(b,picker).StartsWith("甲") &&
            voice.Message(b,new ReminderLinePicker()).StartsWith("甲"), "角色和预览分别轮换");
        Require(voice.Message(ReminderSchedule.Refresh(a,At(4,15,0),Zone),picker).StartsWith("开始"), "缺省场景回到旧单句");
        var hint = ReminderSchedule.BuildChatHint(evt,At(4,14,55),Zone);
        Require(voice.Greeting(hint,picker).StartsWith("问一") && voice.Greeting(hint,picker).StartsWith("问一"), "反复检查同一邀请不换句");
        hint.EventId = "next";
        Require(voice.Greeting(hint,picker).StartsWith("问二"), "下一邀请换句");
        foreach (var invalid in new[] { new string[0], new string[13], new[] { "无标题" }, new[] { "{title}{bad}" },
            new[] { "{title}", " {title}" }, new string[] { null } })
        {
            bool rejected = false;
            try { new ReminderVoice { variants = new Dictionary<string,string[]> { { "advance", invalid } } }.Validate(); }
            catch (InvalidDataException) { rejected = true; }
            Require(rejected, "非法候选句必须在导入时拒绝");
        }
        Console.WriteLine("PASS 分角色候选台词、轮换去重、同卡稳定、预览隔离与非法配置校验");
    }

    private static void PhaseAwareMessages()
    {
        var evt = EventAt(Local(4, 15, 0), Local(4, 16, 0), ReminderLevel.Repeat);
        evt.Title = "会议";
        var voice = new ReminderVoice { advance = "提前·{title}", starting = "到点·{title}", ongoing = "进行·{title}",
            ended = "已过·{title}", reminder = "通用·{title}", ask = "询问·{title}" };
        voice.Validate();
        var early = ReminderSchedule.Evaluate(new[] { evt }, At(4, 14, 0), Zone).Single();
        Require(early.Message.Contains("15:00") && early.Message.Contains("会议") && !early.Message.Contains("完成") &&
            early.Detail.Contains("1h") && voice.Message(early) == "提前·会议", "14:00 提醒 15:00 会议时使用提前文案");
        Require(new ReminderVoice { reminder = "旧版·{title}" }.Message(early) == "旧版·会议" &&
            new ReminderVoice().Message(early) == early.Message, "保留旧角色通用台词，缺省使用系统文案");
        var start = ReminderSchedule.Refresh(early, At(4, 15, 0), Zone);
        var ongoing = ReminderSchedule.Refresh(early, At(4, 15, 5), Zone);
        var late = ReminderSchedule.Refresh(early, At(4, 16, 0), Zone);
        Require(start.Message.Contains("到时间") && voice.Message(start) == "到点·会议" &&
            ongoing.Message.Contains("正在进行") && ongoing.Detail.Contains("16:00") && voice.Message(ongoing) == "进行·会议" &&
            late.Message.Contains("已过") && voice.Message(late) == "已过·会议", "到点、进行中、补发文案按实际时间切换");
        evt.Level = ReminderLevel.AtTime;
        evt.LocalRemindAt = Local(3, 23, 50);
        var cross = ReminderSchedule.Evaluate(new[] { evt }, At(3, 23, 50), Zone).Single();
        Require(cross.Message.Contains("12/4") && cross.Detail.Contains("开始"), "跨天提前定点显示日期与剩余时间");
        ReminderSchedule.Snooze(evt, At(4, 14, 0), 10);
        var snooze = ReminderSchedule.Evaluate(new[] { evt }, At(4, 14, 10), Zone).Single();
        Require(snooze.Heading == "再次提醒" && snooze.Message.Contains("将") && !snooze.Message.Contains("完成"), "稍后到期仍未开始时不问完成");
        evt.Level = ReminderLevel.RepeatWithAsk;
        evt.AskTiming = ReminderAskTiming.BeforeStart;
        var caughtUp = ReminderSchedule.Evaluate(new[] { evt }, At(4, 15, 15), Zone).Single();
        Require(caughtUp.AskSlotTicks > 0 && !caughtUp.AsksPreparation && voice.Message(caughtUp) == "进行·会议" &&
            !caughtUp.Message.Contains("完成"), "错过准备询问后不改问完成情况");
        Console.WriteLine("PASS 分阶段默认文案、跨日、稍后、错过准备询问、角色模板和回退");
    }

    private static void RemainingTimeText()
    {
        var start = At(4, 15, 0);
        var evt = EventAt(start.DateTime, start.DateTime.AddHours(1), ReminderLevel.Repeat);
        evt.LeadMinutes = 3 * 1440;
        var cases = new Dictionary<TimeSpan, string>
        {
            { TimeSpan.FromSeconds(20), "还有不到 1m" },
            { TimeSpan.FromMinutes(1), "还有约 1m" },
            { TimeSpan.FromMinutes(59.5), "还有约 1h 0m" },
            { TimeSpan.FromMinutes(1104), "还有约 18h 24m" },
            { TimeSpan.FromMinutes(1439.5), "还有约 1d 0h 0m" },
            { new TimeSpan(2, 3, 4, 0), "还有约 2d 3h 4m" }
        };
        foreach (var sample in cases)
            Require(ReminderSchedule.Evaluate(new[] { evt }, start - sample.Key, Zone).Single().Detail == sample.Value + "开始。",
                "提醒气泡换算 " + sample.Key + " 为 " + sample.Value);
        Require(ReminderSchedule.Evaluate(new[] { evt }, start, Zone).Single().Detail == "现在进行中。", "到开始时刻才标为进行中");
        Console.WriteLine("PASS 提前提醒按天、小时和分钟分解，覆盖进位和不足一分钟");
    }

    private static void SnoozeCreatesOneNewPoint()
    {
        ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.Repeat);
        var list = new List<ReminderEvent> { evt };
        List<ReminderOccurrence> due = ReminderSchedule.Evaluate(list, At(2, 13, 0), Zone);
        MarkAll(evt, due, At(2, 13, 0));
        ReminderSchedule.Snooze(evt, At(2, 13, 5), 10);
        ReminderEvent reloaded = RoundTrip(evt);
        list = new List<ReminderEvent> { reloaded };
        Require(ReminderSchedule.Evaluate(list, At(2, 13, 10), Zone).Count == 0, "稍后：还没到新的提醒点");
        due = ReminderSchedule.Evaluate(list, At(2, 13, 15), Zone);
        Require(due.Count == 1 && due[0].Kind == ReminderOccurrenceKind.Snooze, "稍后：到点显示一次稍后提醒");
        MarkAll(reloaded, due, At(2, 13, 15));
        Require(reloaded.SnoozeUntilUtcTicks == 0, "稍后：展示后清除一次性提醒点");
        Require(ReminderSchedule.Evaluate(list, At(2, 13, 16), Zone).Count == 0, "稍后：同一点不重复");
        Console.WriteLine("PASS 稍后提醒生成一个新的提醒点且不重复");
    }

    private static void LongGapKeepsOnlyLatest()
    {
        ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 18, 0), ReminderLevel.Repeat);
        var list = new List<ReminderEvent> { evt };
        List<ReminderOccurrence> due = ReminderSchedule.Evaluate(list, At(2, 16, 45), Zone);
        Require(due.Count == 1, "错过多个节点只补一条，实际 " + due.Count);
        Require(due[0].Due == At(2, 16, 30), "补的是最近一条，实际 " + due[0].Due);
        MarkAll(evt, due, At(2, 16, 45));
        Require(ReminderSchedule.Evaluate(list, At(2, 16, 46), Zone).Count == 0, "补发后不连弹");
        Console.WriteLine("PASS 休眠/关机恢复时每条事件只补最近一条提醒");
    }

    private static void DoneClosesFutureReminders()
    {
        ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 18, 0), ReminderLevel.Repeat);
        var list = new List<ReminderEvent> { evt };
        ReminderSchedule.Complete(evt, At(2, 14, 0));
        Require(ReminderSchedule.Evaluate(list, At(2, 15, 0), Zone).Count == 0, "已完成：关闭后续全部提醒");
        Console.WriteLine("PASS 已完成关闭事件后续所有提醒");
    }

    private static void AskAtEndSurvivesAcknowledge()
    {
        ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.RepeatWithAsk);
        evt.AskTiming = ReminderAskTiming.AtEnd;
        var list = new List<ReminderEvent> { evt };

        List<ReminderOccurrence> due = ReminderSchedule.Evaluate(list, At(2, 13, 0), Zone);
        MarkAll(evt, due, At(2, 13, 0));
        ReminderSchedule.Acknowledge(evt, At(2, 13, 1));
        Require(ReminderSchedule.Evaluate(list, At(2, 14, 0), Zone).Count == 0, "第三档：收到后不再追提醒");
        due = ReminderSchedule.Evaluate(list, At(2, 16, 0), Zone);
        Require(due.Count == 1 && due[0].Kind == ReminderOccurrenceKind.Ask, "第三档：结束时仍会做完成询问");
        Require(due[0].Message.Contains("完成了吗"), "第三档：问句文案可读");
        MarkAll(evt, due, At(2, 16, 0));
        Require(ReminderSchedule.Evaluate(list, At(2, 16, 1), Zone).Count == 0, "第三档：完成询问不重复");
        evt.LastAskUtcTicks = 0;
        ReminderSchedule.Snooze(evt, At(2, 15, 55), 10);
        Require(ReminderSchedule.Evaluate(list, At(2, 16, 0), Zone).Count == 0, "稍后期间保留到点询问");
        due = ReminderSchedule.Evaluate(list, At(2, 16, 5), Zone);
        Require(due.Count == 1 && due[0].Kind == ReminderOccurrenceKind.Ask, "稍后期满时合并完成询问");
        MarkAll(evt, due, At(2, 16, 5));
        Require(ReminderSchedule.Evaluate(list, At(2, 16, 6), Zone).Count == 0, "恢复后只补一次询问");
        Console.WriteLine("PASS 第三档结束后询问一次，收到不吞掉询问");
    }

    private static void AskAtStart()
    {
        ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.RepeatWithAsk);
        evt.AskTiming = ReminderAskTiming.AtStart;
        evt.LeadMinutes = 0;
        var list = new List<ReminderEvent> { evt };
        List<ReminderOccurrence> due = ReminderSchedule.Evaluate(list, At(2, 15, 0), Zone);
        Require(due.Count == 1 && due[0].Kind == ReminderOccurrenceKind.Ask, "第三档：可选在开始时询问");
        Console.WriteLine("PASS 第三档完成询问时机可选开始或结束");
    }

    private static void RestartDoesNotRepeat()
    {
        ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.Repeat);
        var list = new List<ReminderEvent> { evt };
        List<ReminderOccurrence> due = ReminderSchedule.Evaluate(list, At(2, 13, 30), Zone);
        MarkAll(evt, due, At(2, 13, 30));
        ReminderEvent restored = RoundTrip(evt);
        var restarted = new List<ReminderEvent> { restored };
        Require(ReminderSchedule.Evaluate(restarted, At(2, 13, 31), Zone).Count == 0, "重启后不重复已经展示的提醒");
        due = ReminderSchedule.Evaluate(restarted, At(2, 14, 0), Zone);
        Require(due.Count == 1, "重启后仍能按计划继续");
        Console.WriteLine("PASS 提醒进度随事件持久化，重启不重复不丢失");
    }

    private static void ValidationRules()
    {
        var evt = EventAt(Local(2, 15, 0), Local(2, 14, 0), ReminderLevel.Repeat);
        Require(evt.Validate(Local(2, 9, 0)) != null, "结束早于开始应被拒绝");
        evt.LocalEnd = Local(3, 16, 0);
        Require(evt.Validate(Local(2, 9, 0)) != null, "超过一天的事件应被拒绝");
        evt.LocalEnd = Local(2, 16, 0);
        Require(evt.Validate(Local(2, 9, 0)) == null, "合法事件通过校验");
        foreach (ReminderLevel level in Enum.GetValues(typeof(ReminderLevel)))
        {
            var ended = EventAt(Local(2, 15, 0), Local(2, 16, 0), level);
            Require(ended.Validate(Local(2, 16, 0)) != null && ended.Validate(Local(2, 16, 5)) != null, "已结束的日程不能新建");
            var point = EventAt(Local(2, 16, 0), Local(2, 16, 0), level);
            Require(point.Validate(Local(2, 16, 0).AddSeconds(59)) == null && point.Validate(Local(2, 16, 1)) != null,
                "只允许当前分钟的瞬时日程");
        }
        var late = EventAt(Local(2,10,0),Local(2,11,0),ReminderLevel.AtTime);
        late.LocalRemindAt = Local(2,13,0);
        Require(late.Validate(Local(2,9,0)) != null && late.Validate(Local(2,9,0),late.Clone()) == null,"拒绝新建结束后定点，保留原有时刻");
        var quiet = new ReminderQuietHours { Enabled = true };
        Require(quiet.NextAllowed(At(2,22,5),Zone)==At(3,8,0) &&
            quiet.NextAllowed(At(3,8,0),Zone)==At(3,8,0),"跨日免打扰改到可提醒时刻");
        ReminderSchedule.Snooze(late,At(2,21,55),10);
        Require(late.StatusText(At(3,8,1).LocalDateTime)!="已稍后提醒","稍后点已过不保留旧状态");
        var overnight = EventAt(Local(2, 23, 50), Local(3, 0, 20), ReminderLevel.AtTime);
        overnight.LocalRemindAt = ReminderEvent.ResolveReminderTime(overnight.LocalStart, overnight.LocalEnd, TimeSpan.FromMinutes(20));
        Require(overnight.Validate(Local(3, 0, 10)) == null && overnight.LocalRemindAt == overnight.LocalEnd, "跨日结束点属于次日");
        Require(ReminderEvent.ResolveReminderTime(overnight.LocalStart, overnight.LocalEnd, TimeSpan.FromHours(22)) == Local(2, 22, 0),
            "跨日事件仍可当天提前提醒");
        evt.RepeatMinutes = 3000;
        Require(evt.Validate(Local(2, 9, 0)) != null, "超出范围的间隔应被拒绝");
        evt.RepeatMinutes = 30;
        evt.Title = " ";
        Require(evt.Validate(Local(2, 9, 0)) != null, "空标题应被拒绝");
        Console.WriteLine("PASS 标题、时段与档位参数校验");
    }

    private static void SlotCapAndMidnight()
    {
        ReminderEvent evt = EventAt(Local(2, 23, 40), Local(3, 0, 20), ReminderLevel.Repeat);
        evt.LeadMinutes = 120;
        evt.RepeatMinutes = 5;
        IList<DateTimeOffset> slots = ReminderSchedule.ReminderSlots(evt, Zone);
        Require(slots.Count > 20, "跨午夜的时间段应连续生成提醒点");
        Require(slots[0] == At(2, 21, 40), "跨午夜起点正确，实际 " + slots[0]);

        evt = EventAt(Local(2, 8, 0), Local(2, 8, 1), ReminderLevel.Repeat);
        evt.LeadMinutes = 2880;
        evt.RepeatMinutes = 5;
        slots = ReminderSchedule.ReminderSlots(evt, Zone);
        Require(slots.Count <= ReminderSchedule.MaxSlotsPerEvent && slots[slots.Count - 1] == At(2, 8, 0),
            "提前两天且每五分钟提醒，仍覆盖事件当天");
        evt.LeadMinutes = 365 * 1440;
        var first = At(2, 8, 0).AddDays(-365);
        var events = new[] { evt };
        Require(ReminderSchedule.Evaluate(events, first.AddMinutes(-1), Zone).Count == 0 &&
            ReminderSchedule.Evaluate(events, first, Zone).Single().Due == first, "一年提前量从约定日开始");
        var nearStart = At(2, 7, 59);
        Require(ReminderSchedule.Evaluate(events, nearStart, Zone).Single().Due == nearStart.AddMinutes(-4),
            "长期重复在事件当天仍补发最近的槽位");
        evt.LeadMinutes = 7 * 1440;
        evt.RepeatMinutes = 2 * 1440;
        first = At(2, 8, 0).AddDays(-7);
        var occurrence = ReminderSchedule.Evaluate(events, first, Zone).Single();
        ReminderSchedule.MarkShown(evt, occurrence, first);
        Require(ReminderSchedule.Evaluate(events, first.AddDays(2).AddMinutes(-1), Zone).Count == 0 &&
            ReminderSchedule.Evaluate(events, first.AddDays(2), Zone).Single().Due == first.AddDays(2), "每两天准点提醒");
        Console.WriteLine("PASS 跨午夜提醒连续，提醒点数量受上限保护");
    }

    private static void ArchiveHistory()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "archive-" + Guid.NewGuid().ToString("N"));
        var store = new ReminderStore(folder);
        var now = At(2, 16, 0);
        var asked = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.RepeatWithAsk);
        ReminderSchedule.Acknowledge(asked, now.AddMinutes(-10));
        var old = EventAt(Local(2, 12, 0).AddDays(-2), Local(2, 13, 0).AddDays(-2), ReminderLevel.Repeat);
        var future = EventAt(Local(3, 14, 0), Local(3, 15, 0), ReminderLevel.AtTime);
        var events = new List<ReminderEvent> { asked, old, future };
        Require(store.TrySave(events), "保存历史检查样例");
        try
        {
            File.WriteAllText(store.HistoryPath, "{broken");
            Require(!store.ArchiveEnded(events, null, now, Zone) && events.Count == 3 &&
                new ReminderStore(folder).Load().Count == 3 && File.ReadAllText(store.HistoryPath) == "{broken",
                "历史损坏时保留原历史和全部活动数据");
            File.Delete(store.HistoryPath);
            Require(store.ArchiveEnded(events, null, now, Zone), "归档可重试");
            var history = store.ReadHistory();
            Require(history.Count == 2 && history.All(entry => entry.Outcome == "完成情况未确认") &&
                history.Single(entry => entry.Event.Id == asked.Id).Event.Muted, "已收到和未回应均保留真实状态");
            Require(events.Count == 2 && !asked.IsCurrent(now, Zone) && future.IsCurrent(now, Zone), "已结束任务移出近期列表");
            var ask = ReminderSchedule.Evaluate(events, now, Zone).Single();
            Require(ask.Kind == ReminderOccurrenceKind.Ask && ask.Event == asked, "归档保留结束时询问");
            ReminderSchedule.MarkShown(asked, ask, now);
            ReminderSchedule.Snooze(asked, now, 10);
            Require(store.TrySave(events) && store.ArchiveEnded(events, null, now, Zone), "已归档事件可稍后");
            store = new ReminderStore(folder);
            events = store.Load();
            var snooze = ReminderSchedule.Evaluate(events, now.AddMinutes(10), Zone).Single();
            Require(snooze.Kind == ReminderOccurrenceKind.Snooze, "重启后保留已结束事件的稍后提醒");
            ReminderSchedule.Complete(snooze.Event, now.AddMinutes(10));
            Require(store.TrySave(events) && store.ArchiveEnded(events, null, now.AddMinutes(10), Zone), "存入实际完成结果");
            Require(store.ReadHistory().Count == 2 && store.ReadHistory().Single(e => e.Event.Id == asked.Id).Outcome == "已完成" &&
                events.Count == 1 && events[0].Id == future.Id, "历史按 ID 更新，待办释放空间");
            // 模拟历史已落盘、活动文件尚未移除记录时被中断。
            events.Add(old);
            Require(store.TrySave(events) && store.ArchiveEnded(events, null, now, Zone) && store.ReadHistory().Count == 2,
                "中断与重试不会重复归档");
            Console.WriteLine("PASS 历史归档、写入失败保全、重启去重、完成与未知区分，结束询问和稍后均保留");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void HistoryResults()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "outcomes-" + Guid.NewGuid().ToString("N"));
        var store = new ReminderStore(folder);
        var now = At(3,12,0);
        var evt = EventAt(Local(2,9,0),Local(2,10,0),ReminderLevel.AtTime);
        var active = new List<ReminderEvent> { evt };
        try
        {
            Require(store.TrySave(active) && store.ArchiveEnded(active,null,now,Zone), "昨日记录入库");
            var original = store.ReadHistory().Single();
            string json = File.ReadAllText(store.HistoryPath);
            original.Event.Recurrence = ReminderRecurrence.Start(evt.LocalStart,1,1,3);
            original.Event.Title = "testA";
            var fixture = new ReminderStore.HistoryDocument { Version = 1, Events = new List<ReminderStore.HistoryEntry> { original } };
            var data = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(fixture);
            File.WriteAllText(store.HistoryPath,data);
            var view = store.HistoryForDisplay().Single();
            view.Event.Recurrence.Number++;
            view.Event.Title = "edited";
            view.FollowedUp = true;
            var clean = store.ReadHistory().Single();
            Require(clean.Event.Recurrence.Number == 1 && clean.Event.Title == "testA" && !clean.FollowedUp,"历史快照不共享可变对象");
            var stamp = File.GetLastWriteTimeUtc(store.HistoryPath);
            File.WriteAllText(store.HistoryPath,data.Replace("testA","testB"));
            File.SetLastWriteTimeUtc(store.HistoryPath,stamp);
            Require(store.ReadHistory().Single().Event.Title == "testB","等长同时间外部修改仍可识别");
            File.WriteAllText(store.HistoryPath,json.Replace("\"AllowModelGreeting\":false","\"AllowModelGreeting\":\"true\""));
            var malformed = store.FindChatHint(active,now,Zone,false,true);
            Require(malformed != null && !malformed.AllowModel,"历史回访不把字符串视为用户许可");
            File.WriteAllText(store.HistoryPath,json);
            original = store.ReadHistory().Single();
            var hint = store.FindChatHint(active,now,Zone,false,true);
            Require(hint != null && !store.RecordResult(active,original,"未完成",At(2,9,59),Zone), "不能提前补记");
            using (File.Open(store.HistoryPath,FileMode.Open,FileAccess.Read,FileShare.Read))
                Require(!store.RecordResult(active,original,"未完成",now,Zone) &&
                    store.ReadHistory().Single().Outcome == original.Outcome,"写入失败不改变结果");
            Require(store.RecordResult(active,original,"未完成",now,Zone) &&
                !store.RecordResult(active,original,"已完成",now,Zone) && !store.TryClaimHint(active,hint,now,Zone) &&
                store.FindChatHint(active,now,Zone,false,true) == null, "未完成不回访，拒绝旧视图覆盖");
            store = new ReminderStore(folder);
            active = store.Load();
            var entry = store.ReadHistory().Single();
            Require(entry.Outcome == "未完成" && entry.ResultUtcTicks == now.UtcTicks &&
                entry.ArchivedUtcTicks == original.ArchivedUtcTicks && store.RecordResult(active,entry,"已完成",now.AddMinutes(1),Zone) &&
                store.RestorableEvents(active,At(2,9,0),Zone).Count == 0,"保留归档时间，补记不能恢复提醒");
            Require(store.RecordResult(active,store.ReadHistory().Single(),"完成情况未确认",now.AddMinutes(2),Zone) &&
                store.FindChatHint(active,now,Zone,false,true) != null, "允许改回未确认");
            var queued = EventAt(Local(3,11,0),Local(3,12,0),ReminderLevel.RepeatWithAsk);
            active.Add(queued);
            Require(store.TrySave(active) && store.ArchiveEnded(active,queued,now,Zone), "结束询问在队列中");
            entry = store.ReadHistory().Single(e=>e.Event.Id == queued.Id);
            ReminderSchedule.MarkShown(queued,ReminderSchedule.Evaluate(active,now,Zone).Single(),now);
            Require(store.TrySave(active),"气泡展示进度先于历史更新");
            using (File.Open(store.FilePath,FileMode.Open,FileAccess.Read,FileShare.Read))
                Require(!store.RecordResult(active,entry,"已完成",now,Zone) && active.Count == 1 &&
                    store.ReadHistory().Any(e=>e.Event.Id == queued.Id && e.Outcome == "完成情况未确认"), "双文件提交失败保全原状态");
            using (File.Open(store.HistoryPath,FileMode.Open,FileAccess.Read,FileShare.Read))
                Require(store.RecordResult(active,entry,"已完成",now,Zone) && active.Count == 0 &&
                    store.HistoryError != null, "提交后替换历史中断");
            store = new ReminderStore(folder);
            active = store.Load();
            Require(active.Count == 0 && store.ArchiveEnded(active,null,now,Zone) &&
                store.ReadHistory().Single(e=>e.Event.Id == queued.Id).Outcome == "已完成", "冷启动补完历史，无残留追提醒");
            Console.WriteLine("PASS 历史补记、更正、回访失效、陈旧写入保护及队列与历史跨文件中断恢复");
        }
        finally { Directory.Delete(folder,true); }
    }

    private static void RestoreBeforeEnd()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "restore-" + Guid.NewGuid().ToString("N"));
        var store = new ReminderStore(folder);
        var evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.RepeatWithAsk);
        var now = At(2, 15, 13);
        var end = At(2, 16, 0);
        var events = new List<ReminderEvent> { evt };
        try
        {
            ReminderSchedule.Complete(evt, now);
            Require(store.TrySave(events) && store.ArchiveEnded(events, null, now, Zone) && events.Count == 0, "完成立即归档");
            Require(ReminderSchedule.Evaluate(new[] { evt }, end, Zone).Count == 0, "完成后连结束询问也停止");
            store = new ReminderStore(folder);
            events = store.Load();
            Require(store.RestorableEvents(events, end.AddTicks(-1), Zone).Single().Id == evt.Id &&
                store.RestorableEvents(events, end, Zone).Count == 0 && !store.TryRestore(events, evt.Id, end, Zone) &&
                !store.TryRestore(events, evt.Id, end.AddMinutes(1), Zone), "只允许在结束前恢复，包括重启后的记录");
            using (File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                Require(!store.TryRestore(events, evt.Id, now, Zone) && events.Count == 0 && store.ReadHistory().Count == 1,
                    "活动文件写入失败后仍可重试");
            using (File.Open(store.HistoryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                Require(store.TryRestore(events, evt.Id, now, Zone) && events.Count == 1 && store.HistoryError != null &&
                    store.RestorableEvents(events, now, Zone).Count == 0, "历史暂时占用时，恢复记录已生效且不能恢复两次");
            store = new ReminderStore(folder);
            events = store.Load();
            Require(store.ArchiveEnded(events, null, now, Zone) && events.Count == 1 && store.ReadHistory().Count == 0 &&
                !store.TryRestore(events, evt.Id, now, Zone), "中断后自动清理旧完成记录，恢复保持同一 ID");
            Require(events[0].Id == evt.Id && events[0].IsCurrent(now, Zone) && !events[0].Muted &&
                ReminderSchedule.Evaluate(events, now, Zone).Count == 0 &&
                ReminderSchedule.Evaluate(events, At(2, 15, 30), Zone).Single().Kind == ReminderOccurrenceKind.Reminder &&
                ReminderSchedule.Evaluate(events, end, Zone).Single().Kind == ReminderOccurrenceKind.Ask, "恢复后沿用原重复节奏和结束询问");
            ReminderSchedule.Complete(events[0], end);
            Require(store.TrySave(events) && store.ArchiveEnded(events, null, end, Zone) &&
                store.ReadHistory().Single().Outcome == "已完成" && !store.TryRestore(events, evt.Id, end, Zone), "再次完成只归档一次");
            var fixedTime = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.AtTime);
            ReminderSchedule.Complete(fixedTime, now);
            ReminderSchedule.Restore(fixedTime, now, Zone);
            var repeatOnce = ReminderSchedule.Evaluate(new[] { fixedTime }, now, Zone).Single();
            ReminderSchedule.MarkShown(fixedTime, repeatOnce, now);
            Require(ReminderSchedule.Evaluate(new[] { fixedTime }, now.AddSeconds(10), Zone).Count == 0, "已响过的定点日程恢复后只补一次");
            Console.WriteLine("PASS 完成归档、严格恢复期限、重启与写入中断恢复、原定节奏和定点补发");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void StoreRoundTrip()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reminder-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var store = new ReminderStore(folder);
            ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.RepeatWithAsk);
            evt.Status = ReminderStatus.Pending;
            evt.AskTiming = ReminderAskTiming.AtEnd;
            evt.Muted = true;
            evt.LastFiredUtcTicks = At(2, 13, 0).UtcTicks;
            evt.LastAskUtcTicks = At(2, 16, 0).UtcTicks;
            evt.SnoozeUntilUtcTicks = At(2, 13, 10).UtcTicks;
            Require(store.TrySave(new[] { evt }), "存储写入成功");
            List<ReminderEvent> loaded = store.Load();
            Require(loaded.Count == 1, "存储读回一条事件");
            ReminderEvent back = loaded[0];
            Require(back.Id == evt.Id && back.Title == evt.Title, "标题和 ID 一致");
            Require(back.LocalStart == evt.LocalStart && back.LocalEnd == evt.LocalEnd && back.LocalRemindAt == evt.LocalRemindAt, "本地日期时间一致");
            Require(back.Level == evt.Level && back.AskTiming == evt.AskTiming && back.Muted == evt.Muted, "档位与询问时机一致");
            Require(back.LastFiredUtcTicks == evt.LastFiredUtcTicks && back.LastAskUtcTicks == evt.LastAskUtcTicks &&
                back.SnoozeUntilUtcTicks == evt.SnoozeUntilUtcTicks, "提醒进度一致");

            File.WriteAllText(store.FilePath, "{ 这不是合法 JSON ");
            Require(store.Load().Count == 0, "损坏文件返回空列表而不是抛异常");
            Require(store.ReadOnly && File.ReadAllText(store.FilePath) == "{ 这不是合法 JSON " && !store.TrySave(loaded),
                "异常原件只读保留，空列表不能覆盖原件");
            Require(Directory.GetFiles(Path.GetDirectoryName(store.FilePath), "events.json.bad-*").Length == 1, "损坏文件保留为 .bad 备份");
            Console.WriteLine("PASS 日程与提醒进度写入本地文件、重启可读，损坏文件被隔离");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static void DamagedRows()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "recovery-" + Guid.NewGuid().ToString("N"));
        var store = new ReminderStore(folder);
        try
        {
            var good = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.AtTime);
            var bad = EventAt(Local(3, 15, 0), Local(3, 16, 0), ReminderLevel.Repeat);
            Require(store.TrySave(new[] { good, bad }), "准备两条日程");
            string original = File.ReadAllText(store.FilePath);
            foreach (var damaged in new[] {
                original.Replace("\"Level\":2", "\"Level\":\"wrong\""),
                original.Replace(bad.LocalStart.ToString("yyyy-MM-dd HH:mm"),"2027-02-31 12:00") })
            {
                Require(damaged != original, "损坏场景生效");
                File.WriteAllText(store.FilePath,damaged);
                var usable = store.Load();
                Require(usable.Single().Id == good.Id && store.CanRepair && !store.TrySave(usable) &&
                    !store.SaveQuietHours(new ReminderQuietHours(),usable) &&
                    File.ReadAllText(store.FilePath) == damaged, "单条坏档隔离并保护原件");
                var another = new ReminderStore(folder);
                var stale = another.Load();
                Require(store.Repair(usable) && !another.Repair(stale) && !store.ReadOnly &&
                    store.Load().Single().Id == good.Id, "确认修复并阻止另一实例覆盖");
            }
            Require(Directory.GetFiles(Path.GetDirectoryName(store.FilePath),"events.json.bad-*").Length == 2,
                "同一坏档重启不重复复制");
            foreach (var value in new[] { "\"true\"", "1", "null" })
            {
                string forged = original.Replace("\"AllowModelGreeting\":false","\"AllowModelGreeting\":" + value);
                File.WriteAllText(store.FilePath,forged);
                var rows = store.Load();
                Require(rows.Count == 2 && !rows.Any(e => e.AllowModelGreeting) && store.CanRepair &&
                    File.ReadAllText(store.FilePath) == forged && store.Repair(rows) &&
                    !store.Load().Any(e => e.AllowModelGreeting),"非布尔授权默认关闭，保留日程和原件 " + value);
            }
            File.WriteAllText(store.FilePath,original.Replace(bad.Id, good.Id));
            Require(store.Load().Count == 0 && store.ReadOnly, "冲突编号不绑定错误的回应与授权");
            File.WriteAllText(store.FilePath,original.Replace("\"Version\":1","\"Version\":2"));
            bool refused = false;
            try { store.Load(); } catch (IOException) { refused = true; }
            Require(refused && !store.CanRepair && !store.TrySave(new[] { good }), "拒绝降级覆盖未来版本");
            Console.WriteLine("PASS 部分异常、格式转换、重复编号、重启去重、手动修复与旧实例保护");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder,true); }
    }

    private static void DayMirror()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reminder-day-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var store = new ReminderStore(folder);
            DateTime day1 = DateTime.Today.AddDays(2);
            string date = day1.ToString("yyyy-MM-dd");
            string nextDate = day1.AddDays(1).ToString("yyyy-MM-dd");
            ReminderEvent late = EventAt(day1.AddHours(15), day1.AddHours(16), ReminderLevel.Repeat);
            late.Title = "下午整理";
            ReminderEvent early = EventAt(day1.AddHours(9), day1.AddHours(10), ReminderLevel.AtTime);
            early.Title = "上午会议";
            ReminderEvent next = EventAt(day1.AddDays(1).AddHours(10), day1.AddDays(1).AddHours(11), ReminderLevel.RepeatWithAsk);
            next.Title = "次日事项";
            Require(store.TrySave(new[] { late, early, next }), "写入事件与镜像");

            string path = Path.Combine(store.DaysDirectory, date + ".txt");
            Require(File.Exists(path), "按天生成 txt 镜像");
            string text = File.ReadAllText(path);
            Require(text.Contains(date), "镜像头部含日期");
            Require(text.IndexOf("上午会议", StringComparison.Ordinal) < text.IndexOf("下午整理", StringComparison.Ordinal),
                "镜像按时间从早到晚排列，不依赖写入顺序");
            Require(text.Contains("第一档") && text.Contains("第二档"), "镜像包含档位说明");
            Require(text.Contains("状态：待提醒"), "镜像包含状态");
            Require(File.Exists(Path.Combine(store.DaysDirectory, nextDate + ".txt")), "不同日期分别成文件");

            Require(store.TrySave(new[] { early }), "删除后重新写入 " + store.SaveError);
            Require(!File.Exists(Path.Combine(store.DaysDirectory, nextDate + ".txt")), "没有事件的天不再保留 txt");
            Require(text != File.ReadAllText(path), "镜像随事件变化更新");
            var stale = new ReminderStore(folder);
            stale.Load();
            Require(store.TrySave(new[] { late }) && !stale.TrySave(new[] { early }), "拒绝覆盖另一实例已保存的修改");
            string notes = Path.Combine(store.DaysDirectory, "notes.txt");
            File.WriteAllText(notes, "keep");
            Require(store.TrySave(new ReminderEvent[0]) && File.Exists(notes), "清空日程仅删除日期镜像");
            var last = new DateTime(9999, 12, 31, 23, 59, 0);
            var distant = EventAt(last, last, ReminderLevel.Repeat);
            Require(store.TrySave(new[] { distant }) && store.Load().Single().LocalStart == last, "远期日程重启仍可读取");
            Require(ReminderSchedule.ReminderSlots(distant, Zone).Count > 0 &&
                ReminderSchedule.BuildChatHint(distant, At(2, 14, 0), Zone) == null, "日历末日的调度与提示无溢出");
            Console.WriteLine("PASS 按天 txt 镜像：排序、档位、状态与清理");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static void ChatHint()
    {
        ReminderEvent evt = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.Repeat);
        ReminderChatHint hint = ReminderSchedule.BuildChatHint(evt, At(2, 14, 40), Zone);
        Require(hint != null, "临近日程可交给聊天");
        Require(hint.Title == evt.Title && hint.EventId == evt.Id, "提示只带最少信息");
        Require(hint.Greeting.Contains("15:00") && hint.Greeting.Contains("整理实验记录"), "固定句式包含时刻与标题");

        hint = ReminderSchedule.BuildChatHint(evt, At(2, 12, 0), Zone);
        Require(hint == null, "太远的日程不打扰聊天");
        evt.Muted = true;
        Require(ReminderSchedule.BuildChatHint(evt, At(2, 14, 40), Zone) == null, "已确认的日程不进入聊天");
        evt.Muted = false;
        evt.Status = ReminderStatus.Done;
        Require(ReminderSchedule.BuildChatHint(evt, At(2, 14, 40), Zone) == null, "已完成的日程不进入聊天");

        ReminderEvent running = EventAt(Local(2, 15, 0), Local(2, 16, 0), ReminderLevel.Repeat);
        hint = ReminderSchedule.BuildChatHint(running, At(2, 15, 30), Zone);
        Require(hint != null && hint.Greeting.Contains("时间到了"), "进行中的日程用进行中句式");
        Console.WriteLine("PASS 聊天只读接口：临近才给、句式固定、已确认/完成不打扰");
    }

    private static void MarkAll(ReminderEvent evt, IEnumerable<ReminderOccurrence> due, DateTimeOffset now)
    {
        foreach (ReminderOccurrence occurrence in due) ReminderSchedule.MarkShown(evt, occurrence, now);
    }

    /// <summary>模拟写入本地存储再读回：只保留需要的字段。</summary>
    private static ReminderEvent RoundTrip(ReminderEvent evt)
    {
        return ReminderStore.ReminderRecord.FromEvent(evt).ToEvent();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("FAILED: " + message);
    }
}
