using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class ReminderCycleCheck
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;
    private static readonly DateTime First = new DateTime(2027,1,31,23,45,0);

    [STAThread]
    private static void Main()
    {
        Calendar();
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"cycles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Lifecycle(new ReminderStore(Path.Combine(root,"history")));
            Overlap(new ReminderStore(Path.Combine(root,"overlap")));
            AdvanceLimit(new ReminderStore(Path.Combine(root,"limit")));
            Backup(root);
            MergeProgress(root);
            WakeAndBackup(root);
        }
        finally { Directory.Delete(root,true); }
        Console.WriteLine("ReminderCycleCheck passed");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static ReminderEvent Sample(int unit = 1, int every = 1, int total = 0)
    {
        return new ReminderEvent {
            Id = Guid.NewGuid().ToString("N"), Title = "夜间观测", Level = ReminderLevel.AtTime,
            LocalStart = First, LocalEnd = First.AddHours(1), LocalRemindAt = First.AddMinutes(20),
            Recurrence = ReminderRecurrence.Start(First,unit,every,total),
            Important = true, AllowModelGreeting = true
        };
    }

    private static readonly DateTimeOffset Now = new DateTimeOffset(First,TimeSpan.Zero);

    private static void Lifecycle(ReminderStore store)
    {
        var first = Sample(1,1,2);
        var active = new List<ReminderEvent> { first };
        ReminderSchedule.Complete(first,Now);
        Require(store.TrySave(active), "save");
        using (File.Open(store.FilePath + ".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None))
            Require(!store.ArchiveEnded(active,null,Now,Zone) && active.Single() == first &&
                first.Recurrence.HasNext, "locked write rollback");
        Require(store.ArchiveEnded(active,null,Now,Zone) && active.Single().Recurrence.Number == 2 &&
            store.ReadHistory().Single().Event.Recurrence.Closed, "complete advances once");
        active = store.Load();
        Require(store.TryRestore(active,first.Id,Now,Zone) && active.Count == 2, "restore just first");
        ReminderSchedule.Complete(active.Single(item => item.Id == first.Id),Now);
        Require(store.ArchiveEnded(active,null,Now,Zone) && active.Count == 1, "no branch after restore");
        ReminderSchedule.Cancel(active.Single(),Now);
        Require(store.ArchiveEnded(active,null,Now,Zone) && !store.Load().Any() &&
            store.ReadHistory().Count == 2, "cancel final");
        active.Add(Sample());
        Require(store.ArchiveEnded(active,null,Now.AddDays(5),Zone) && store.ReadHistory().Count == 6 &&
            active.Count == 2 && active.Last().Recurrence.Number == 6 &&
            ReminderSchedule.Evaluate(active,Now.AddDays(5),Zone).Single().Event.Recurrence.Number == 5,
            "sleep only recent catchup");
        active = store.Load();
        Require(store.ArchiveEnded(active,null,Now.AddDays(5),Zone) && active.Count == 2 &&
            store.ReadHistory().Count == 7, "restart stable");
    }

    private static void Overlap(ReminderStore store)
    {
        var first = Sample();
        first.Level = ReminderLevel.RepeatWithAsk;
        first.LeadMinutes = 2880;
        first.Muted = true;
        var list = new List<ReminderEvent> { first };
        while (list.Count < ReminderStore.MaxEvents) list.Add(new ReminderEvent {
            Title = "保留", LocalStart = First.AddDays(4), LocalEnd = First.AddDays(5), LocalRemindAt = First.AddDays(4) });
        Require(store.TrySave(list) && store.ArchiveEnded(list,first,Now,Zone) &&
            first.Recurrence.HasNext && store.Load().Count == ReminderStore.MaxEvents, "no truncation");
        var full = store.Load();
        var terminal = full[0];
        terminal.AskTiming = ReminderAskTiming.AtEnd;
        Require(store.ArchiveEnded(full,terminal,Now.AddHours(1),Zone) && terminal.Recurrence.HasNext &&
            store.RecordResult(full,store.ReadHistory().Single(),"已完成",Now.AddHours(1),Zone) &&
            full.Count == ReminderStore.MaxEvents && full.Last().Recurrence.Number == 2 &&
            store.ReadHistory().Single().Event.Recurrence.Closed, "full terminal result keeps successor");
        first.Id = Guid.NewGuid().ToString("N");
        first.Recurrence = ReminderRecurrence.Start(First,1,1,0);
        list.RemoveRange(1,list.Count-1);
        Require(store.ArchiveEnded(list,first,Now,Zone) && list.Count == 3 && first == list.First() &&
            first.Recurrence.Closed && list.Last().Recurrence.HasNext &&
            ReminderSchedule.Evaluate(list,Now,Zone).Count == 2, "early overlapping alerts");
        var after = store.Load();
        Require(store.ArchiveEnded(after,null,Now,Zone) && after.Count == 3 &&
            after.Select(item => item.Id).Distinct().Count() == 3, "overlap restart");
        var ask = Sample();
        ask.Level = ReminderLevel.RepeatWithAsk;
        ask.AskTiming = ReminderAskTiming.BeforeStart;
        ask.AskLeadMinutes = 1440;
        after.Add(ask);
        Require(store.ArchiveEnded(after,null,Now,Zone) && after.Count == 5, "prepare before next start");
    }

    private static void AdvanceLimit(ReminderStore store)
    {
        var first = Sample();
        first.Level = ReminderLevel.Repeat;
        first.LeadMinutes = 365 * 1440;
        first.RepeatMinutes = 1440;
        var live = new List<ReminderEvent> { first };
        var instant = Now.AddDays(-1);
        Require(store.TrySave(live) && store.ArchiveEnded(live,null,instant,Zone) &&
            live.Count == ReminderStore.SeriesWindow && live.Last().Recurrence.HasNext,"limit advance window");
        live = store.Load();
        Require(store.ArchiveEnded(live,null,instant,Zone) && live.Count == ReminderStore.SeriesWindow,"stable after restart");
        ReminderSchedule.Complete(live[0],instant);
        Require(store.ArchiveEnded(live,null,instant,Zone) && store.ArchiveEnded(live,null,instant,Zone) &&
            live.Count == ReminderStore.SeriesWindow && live.Last().Recurrence.Number == ReminderStore.SeriesWindow + 1,
            "release one position and refill without losing the sequence");
    }

    // 跨日唤醒后，活动文件已保存用户回应，下一轮归档还没有执行。
    private static void WakeAndBackup(string root)
    {
        var source = new ReminderStore(Path.Combine(root,"wake"));
        var target = new ReminderStore(Path.Combine(root,"wake-restore"));
        string path = Path.Combine(root,"wake.json");
        var live = Enumerable.Range(0,8).Select(i => Sample(1,1,5)).ToList();
        var wake = Now.AddDays(3).AddMinutes(65);
        Require(source.TrySave(live), "save before sleep");
        live = source.Load();
        var queue = new ReminderQueue();
        Require(source.ArchiveEnded(live,null,wake,Zone,queue) &&
            source.ArchiveEnded(live,null,wake,Zone,queue), "advance after sleep");
        var due = queue.Pending(live,wake,Zone,null);
        Require(due.Count == 8 && due.All(c => c.Event.Recurrence.Number == 4) &&
            source.ReadHistory().Count == 32, "只补发第 4 次，早期记录各归档一次");
        bool resumed;
        var done = queue.Select(live,null,wake,Zone,null,out resumed);
        ReminderSchedule.MarkShown(done.Event,done,wake);
        ReminderSchedule.Complete(done.Event,wake.AddSeconds(1));
        var later = queue.Select(live,null,wake.AddSeconds(2),Zone,null,out resumed);
        ReminderSchedule.MarkShown(later.Event,later,wake.AddSeconds(2));
        ReminderSchedule.Snooze(later.Event,wake.AddSeconds(3),10);
        var exportAt = wake.AddSeconds(4);
        Require(source.TrySave(live),"save both replies");
        var historyBefore = File.ReadAllBytes(source.HistoryPath);
        Require(source.ExportBackup(path,live,exportAt),"export before next poll");
        var restored = target.Load();
        var plan = target.PreviewBackup(path,restored,exportAt,Zone);
        Require(plan != null && plan.Active.Count == 8 && plan.Active.All(e => e.Recurrence.Number == 5)
            && plan.History.Count == 32,"每组仅保留第 5 次续排");
        var completed = plan.History.Single(h => h.Event.Id == done.Event.Id);
        Console.WriteLine("跨日立即导出，完成结果=" + completed.Outcome + "，过期稍后提示数=" + plan.SkippedSnoozes);
        Require(completed.Outcome == "已完成" && completed.Event.Status == (int)ReminderStatus.Done &&
            plan.SkippedSnoozes == 1 && plan.History.Single(h => h.Event.Id == later.Event.Id).Event.Snooze == later.Event.SnoozeUntilUtcTicks,
            "立即导出保留完成状态和稍后提示");
        Require(completed.ArchivedUtcTicks == wake.UtcTicks &&
            File.ReadAllBytes(source.HistoryPath).SequenceEqual(historyBefore),"保留原归档时间且不改写来源历史");
        Require(target.MergeBackup(plan,restored,false,exportAt,Zone),"restore exported cycle");
        var again = target.PreviewBackup(path,restored,exportAt,Zone);
        Require(again != null && again.Active.Count == 0 && again.History.Count == 0,"再次导入不重复续排或归档");
        restored = target.Load();
        Require(!ReminderSchedule.Evaluate(restored,exportAt.AddMinutes(10),Zone).Any() &&
            target.ReadHistory().Count(h => h.Outcome == "已完成") == 1,"恢复不重放已归档的稍后提醒");

        // 下次同时到点，不手动回应。按真实轮询顺序让每条卡片占用一分钟。
        queue = new ReminderQueue();
        ReminderOccurrence showing = null;
        var shown = new HashSet<string>();
        for (int i = 0; i < 8; i++)
        {
            var tick = wake.AddDays(1).AddMinutes(i);
            Require(target.ArchiveEnded(restored,showing == null ? null : showing.Event,tick,Zone,queue),"轮换归档");
            showing = queue.Select(restored,showing,tick,Zone,null,out resumed);
            Require(showing != null && !resumed && shown.Add(showing.Event.Id),"同一时刻每组均轮到一次");
            ReminderSchedule.MarkShown(showing.Event,showing,tick);
        }
        Require(target.TrySave(restored) && target.ArchiveEnded(restored,null,wake.AddDays(1).AddMinutes(9),Zone,queue)
            && target.Load().Count == 0 && target.ReadHistory().Count == 40,"八组共四十次，无重复或遗漏");
        Console.WriteLine("PASS 跨日补发、轮询间隙导出、恢复后 8 组同刻轮换与期满去重");
    }

    private static void MergeProgress(string root)
    {
        var source = new ReminderStore(Path.Combine(root,"newer"));
        var target = new ReminderStore(Path.Combine(root,"older"));
        var first = Sample(1,1,5);
        var newer = new List<ReminderEvent> { first };
        var older = new List<ReminderEvent> { first.Clone() };
        string path = Path.Combine(root,"different-progress.json");
        Require(target.TrySave(older),"existing local series");
        ReminderSchedule.Complete(first,Now);
        Require(source.ArchiveEnded(newer,null,Now,Zone),"complete first");
        ReminderSchedule.Cancel(newer.Single(),Now);
        Require(source.ArchiveEnded(newer,null,Now,Zone) && newer.Single().Recurrence.Number==3,"skip second");
        var instant = Sample();
        instant.Recurrence = null;
        instant.LocalStart = instant.LocalRemindAt = instant.LocalEnd = First;
        ReminderSchedule.Snooze(instant,Now,10);
        newer.Add(instant);
        Require(source.ArchiveEnded(newer,null,Now,Zone) && source.ExportBackup(path,newer,Now),"snapshot");
        var plan = target.PreviewBackup(path,older,Now,Zone);
        Require(plan != null && plan.SkippedSnoozes == 1 && plan.Active.Count == 0 &&
            target.MergeBackup(plan,older,false,Now,Zone),"merge skips duplicate series, warns about snooze");
        older = target.Load();
        foreach (int expected in new[] { 1,3,4,5 })
        {
            Require(older.Single().Recurrence.Number == expected,"continue after skipped occurrence");
            ReminderSchedule.Complete(older[0],Now);
            Require(target.ArchiveEnded(older,null,Now,Zone),"advance merged calendar");
            older = target.Load();
        }
        Require(older.Count == 0 && target.ReadHistory().Count(h => h.Outcome=="已跳过")==1,
            "stop only at actual end, preserve skip");
        Console.WriteLine("PASS 跨进度合并后按 1、3、4、5 续排，保留跳过记录并预告过期稍后项");
    }

    private static void Backup(string root)
    {
        var store = new ReminderStore(Path.Combine(root,"export"));
        var target = new ReminderStore(Path.Combine(root,"restore"));
        var file = Path.Combine(root,"cycle.json");
        var list = new List<ReminderEvent> { Sample() };
        Require(store.ExportBackup(file,list,Now), "export");
        var active = target.Load();
        var later = Now.AddDays(3);
        var plan = target.PreviewBackup(file,active,later,Zone);
        Require(plan != null && plan.Expired == 3 && plan.History.All(e => e.Event.Recurrence.Closed)
            && plan.Active.Single().Recurrence.Number == 4 && !plan.Active.Single().AllowModelGreeting, "expired backup");
        Require(target.MergeBackup(plan,active,false,later,Zone) && target.Load().Count == 1, "merge");
        plan = target.PreviewBackup(file,active,later,Zone);
        Require(plan.Skipped == 1 && plan.Active.Count == 0 && plan.History.Count == 0, "reimport");
        var raw = File.ReadAllText(file);
        File.WriteAllText(file,raw.Replace("\"Every\":1","\"Every\":0"));
        Require(target.PreviewBackup(file,active,later,Zone) == null, "malformed cycle");
    }

    private static void Calendar()
    {
        var evt = Sample(3,1,3);
        evt.Muted = evt.UpcomingMentioned = true;
        evt.Status = ReminderStatus.Done;
        evt.PendingCard = ReminderOccurrenceKind.Ask;
        evt.LastFiredUtcTicks = evt.LastAskUtcTicks = evt.SnoozeUntilUtcTicks = First.Ticks;
        var feb = evt.Recurrence.Next(evt);
        var mar = feb.Recurrence.Next(feb);
        Require(feb.LocalStart == First.AddDays(28) && mar.LocalStart == First.AddMonths(2) &&
            feb.LocalRemindAt == new DateTime(2027,3,1,0,5,0) && feb.LocalEnd == feb.LocalStart.AddHours(1),
            "short month and overnight");
        Require(mar.Recurrence.Next(mar) == null && mar.Recurrence.Number == 3 && feb.Id != evt.Id &&
            feb.Id == evt.Recurrence.Next(evt).Id && feb.Recurrence.Key == evt.Recurrence.Key, "stable finite series");
        Require(feb.Important && feb.AllowModelGreeting && !feb.UpcomingMentioned && !feb.Muted &&
            feb.Status == ReminderStatus.Pending && feb.PendingCard == null && feb.LastFiredUtcTicks == 0 &&
            feb.LastAskUtcTicks == 0 && feb.SnoozeUntilUtcTicks == 0, "clean progress");
        Require(evt.Recurrence.NextDate(First.AddYears(1)).Value.Day == 29 &&
            Sample(1,2).Recurrence.NextDate(First) == First.AddDays(2) &&
            Sample(2,2).Recurrence.NextDate(First.AddMonths(11)) == First.AddMonths(11).AddDays(14), "intervals");
        var record = ReminderStore.ReminderRecord.FromEvent(feb);
        Require(record.ToEvent().Recurrence.Next(feb).Id == mar.Id &&
            ReminderStore.LevelDetail(feb).Contains("每月"), "record and mirror");
        var clone = feb.Clone();
        clone.Recurrence.Closed = true;
        Require(!clone.Recurrence.HasNext && feb.Recurrence.HasNext, "independent clone");
        record.Recurrence.Every = 0;
        Require(record.ToEvent() == null && Sample(1,366).Validate(First.AddDays(-1)) != null &&
            Sample(3).Recurrence.NextDate(DateTime.MaxValue) == null, "invalid rule");
        record.Recurrence = null;
        Require(record.ToEvent().Recurrence == null, "legacy event");
    }
}
