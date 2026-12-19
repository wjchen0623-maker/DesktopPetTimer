using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

internal static class ReminderBackupCheck
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026,12,20,8,0,0,TimeSpan.Zero);
    private static void Require(bool valid, string description)
    {
        if (!valid) throw new InvalidOperationException(description);
    }

    private static ReminderEvent Example(string title,int hours)
    {
        var start = Now.DateTime.AddHours(hours);
        return new ReminderEvent { Title = title, LocalStart = start, LocalEnd = start.AddHours(1),
            LocalRemindAt = start, AllowModelGreeting = true, Important = true };
    }

    [STAThread] private static void Main()
    {
        var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"backup-tests");
        Directory.CreateDirectory(folder);
        var source = new ReminderStore(Path.Combine(folder,"source"));
        var target = new ReminderStore(Path.Combine(folder,"target"));
        var file = Path.Combine(folder,"sample.json");
        var pending = Example("提前重复",4);
        pending.Level = ReminderLevel.RepeatWithAsk;
        pending.LocalRemindAt = DateTime.MinValue;
        pending.LeadMinutes = 1440 * 2;
        pending.RepeatMinutes = 1440;
        pending.UpcomingMentioned = true;
        pending.PendingCard = ReminderOccurrenceKind.Reminder;
        pending.LastFiredUtcTicks = Now.AddDays(-1).UtcTicks;
        var conflict = Example("冲突",5);
        var later = Example("稍后",1);
        ReminderSchedule.Snooze(later,Now,15);
        var study = Example("来自学习台账",2);
        study.Id = "finals-2026-12-20-0900-1000";
        var historical = Example("=SUM(1,2)\"备注",-50);
        var early = Example("提前完成",7);
        ReminderSchedule.Complete(early,Now);
        var all = new List<ReminderEvent> { pending,conflict,later,study,historical,early };
        var quiet = new ReminderQuietHours { Enabled = true, StartMinute = 1320, EndMinute = 480 };
        Require(source.SaveQuietHours(quiet,all) && source.ArchiveEnded(all,null,Now,Zone),"准备原始日程");
        var entry = source.ReadHistory().Single(row=>row.Event.Id == historical.Id);
        Require(source.RecordResult(all,entry,"未完成",Now,Zone),"准备历史补记");
        Require(!source.ExportBackup(source.FilePath,all,Now) && !source.ExportBackup(source.HistoryPath,all,Now),
            "不能覆盖本地权威文件");
        Require(source.ExportBackup(file,all,Now),"导出失败 "+source.SaveError);
        var csv = Path.Combine(folder,"history.csv");
        ReminderStore.ExportHistory(csv,source.ReadHistory().Where(row=>row.Event.Id == historical.Id));
        string text = File.ReadAllText(csv,Encoding.UTF8);
        Require(text.Contains("\"'=SUM(1,2)\"\"备注\"") && text.Contains("未完成") && !text.Contains("提前完成"),"CSV 筛选及公式安全");
        var local = conflict.Clone();
        local.Title = "本机新版";
        var active = new List<ReminderEvent> { local };
        Require(target.TrySave(active),"准备目标");
        string before = File.ReadAllText(target.FilePath);
        var plan = target.PreviewBackup(file,active,Now,Zone);
        Require(plan != null && plan.Active.Count == 2 && plan.History.Count == 2 && plan.Skipped == 1 &&
            !File.Exists(target.HistoryPath) && File.ReadAllText(target.FilePath) == before,"预览只读，排除学习台账的活动项");
        Require(!target.MergeBackup(plan,active,false,Now.AddHours(2),Zone) && active.Count == 1,"预览后日程过期必须重新确认");
        using (File.Open(target.FilePath,FileMode.Open,FileAccess.Read,FileShare.Read))
            Require(!target.MergeBackup(plan,active,true,Now,Zone) && File.ReadAllText(target.FilePath) == before &&
                !File.Exists(target.HistoryPath) && active.Count == 1 && !target.QuietHours.Enabled,"活动文件被占用时回滚");
        Require(target.MergeBackup(plan,active,true,Now,Zone) && active.Count == 3 &&
            active.First() == local && local.Title == "本机新版" && target.QuietHours.Enabled,"合并只添加缺失项");
        target = new ReminderStore(Path.Combine(folder,"target"));
        active = target.Load();
        var resumed = active.Single(item=>item.Id == pending.Id);
        Require(resumed.PendingCard.HasValue && resumed.UpcomingMentioned && resumed.Important && !resumed.AllowModelGreeting &&
            resumed.RepeatMinutes == 1440 && active.Single(item=>item.Id == later.Id).SnoozeUntilUtcTicks == Now.AddMinutes(15).UtcTicks &&
            target.RestorableEvents(active,Now,Zone).Single().Id == early.Id &&
            target.ReadHistory().Single(row=>row.Event.Id == historical.Id).Outcome == "未完成" &&
            target.ReadHistory().All(row=>!row.Event.AllowModelGreeting) && Directory.GetFiles(target.DaysDirectory).Length != 0,
            "重启保留进度、提前完成、补记及镜像，拒绝通过文件授权");
        plan = target.PreviewBackup(file,active,Now,Zone);
        Require(plan.Skipped == 5 && target.MergeBackup(plan,active,false,Now,Zone) && active.Count == 3 &&
            target.ReadHistory().Count == 2, "重复合并幂等");
        Console.WriteLine("PASS 备份往返、按 ID 合并、CSV、免打扰、队列和学习隔离、授权重置、文件锁与重复导入");
        var other = new ReminderStore(Path.Combine(folder,"other"));
        var empty = other.Load();
        plan = other.PreviewBackup(file,empty,Now.AddDays(1),Zone);
        Require(plan.Active.Count == 0 && plan.Expired == 3 && other.MergeBackup(plan,empty,false,Now.AddDays(1),Zone) &&
            empty.Count == 0 && other.ReadHistory().Count == 5 && !other.QuietHours.Enabled,"已过期只进历史，默认不覆盖免打扰");
        var capacity = new ReminderStore(Path.Combine(folder,"full"));
        var full = Enumerable.Range(0,ReminderStore.MaxEvents).Select(i=>Example("日程"+i,10)).ToList();
        Require(capacity.TrySave(full) && capacity.PreviewBackup(file,full,Now,Zone) == null &&
            capacity.Load().Count == ReminderStore.MaxEvents && !File.Exists(capacity.HistoryPath),"不能静默截断超限合并");
        var json = new JavaScriptSerializer();
        string original = File.ReadAllText(file);
        foreach (Action<ReminderStore.BackupDocument> change in new Action<ReminderStore.BackupDocument>[] {
            d=>d.Version=9, d=>d.Active.Add(d.Active.First()), d=>d.Active[0].Start="bad", d=>d.History[0].Outcome="未知",
            d=>d.Active[0].Id="finals-fake", d=>d.Active[0].Repeat=0, d=>d.QuietHours.StartMinute=-2, d=>d.History.Add(null) })
        {
            var doc = json.Deserialize<ReminderStore.BackupDocument>(original);
            change(doc);
            File.WriteAllText(file,json.Serialize(doc));
            Require(target.PreviewBackup(file,active,Now,Zone) == null,"拒绝无效备份");
        }
        foreach (string raw in new[] { "", "{broken", "null", "{\"Version\":\"bad\"}", "[]", "{\"Active\":[false]}" })
        {
            File.WriteAllText(file,raw);
            Require(target.PreviewBackup(file,active,Now,Zone) == null,"拒绝破损备份");
        }
        Require(target.Load().Count == 3 && target.ReadHistory().Count == 2,"拒绝时两份原始数据不变");
        Console.WriteLine("PASS 到期转历史、预览时效、容量、损坏文件、非法时间、结果、版本和重复项校验");
    }
}
