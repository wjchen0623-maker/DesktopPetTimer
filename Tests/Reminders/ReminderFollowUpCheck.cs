using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class ReminderFollowUpCheck
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2027,3,1,10,0,0,TimeSpan.Zero);
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;

    [STAThread]
    private static void Main()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"follow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            CheckHistory(folder);
            Console.WriteLine("ReminderFollowUpCheck passed");
        }
        finally { Directory.Delete(folder,true); }
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    private static ReminderEvent Sample(DateTime start)
    {
        return new ReminderEvent { Title = "整理观测记录", LocalStart = start, LocalEnd = start.AddHours(1),
            LocalRemindAt = start, Muted = false, UpdatedUtcTicks = Now.AddDays(-3).UtcTicks };
    }

    private static void CheckHistory(string folder)
    {
        var store = new ReminderStore(folder);
        var first = Sample(Now.Date.AddDays(-2).AddHours(23).AddMinutes(30));
        first.Recurrence = ReminderRecurrence.Start(first.LocalStart,2,1,3);
        var other = Sample(first.LocalStart);
        var skipped = Sample(first.LocalStart);
        ReminderSchedule.Cancel(skipped,Now);
        var active = new List<ReminderEvent> { first,other,skipped };
        Require(store.ArchiveEnded(active,null,Now,Zone) && active.Single().Recurrence.Number == 2,"续排单次");
        var rows = store.ReadHistory();
        var row = rows.Single(item => item.Event.Id == first.Id);
        var manual = store.FollowHistory(row);
        Require(store.FollowHistory(rows.Single(item => item.Event.Id == skipped.Id)) == null &&
            manual.Summary.Contains("2027-02-28 00:30") && manual.Summary.Contains("第 1/3 次") &&
            manual.CanRecord(Now,Zone) && !row.FollowedUp,"手动跟进、跨日与跳过");
        var hint = store.FindChatHint(active,Now,Zone,false,true,first.Id);
        Require(hint != null && store.FollowInvitation(active,hint,Now,Zone) == null &&
            store.TryClaimHint(active,hint,Now,Zone),"仅接受已领取邀请");
        var invited = store.FollowInvitation(active,hint,Now,Zone);
        Require(store.FollowUpCurrent(invited,active,Now,Zone) &&
            !store.FollowUpCurrent(invited,active,Now.AddDays(1),Zone),"昨日回访到期");
        Require(store.RecordResult(active,invited.History,"已完成",Now,Zone) &&
            !store.FollowUpCurrent(invited,active,Now,Zone) && !store.FollowUpCurrent(manual,active,Now,Zone) &&
            !store.RecordResult(active,manual.History,"未完成",Now,Zone),"拒绝旧窗口覆盖");
        store = new ReminderStore(folder);
        active = store.Load();
        rows = store.ReadHistory();
        Require(active.Single().Recurrence.Number == 2 && rows.Single(item => item.Event.Id == first.Id).Outcome == "已完成" &&
            rows.Single(item => item.Event.Id == other.Id).Outcome == "完成情况未确认","结果重启保留且不影响同名和后续");
        var upcoming = Sample(Now.DateTime.AddMinutes(10));
        active.Add(upcoming);
        var soon = store.FindChatHint(active,Now,Zone,true,false);
        Require(store.TryClaimHint(active,soon,Now,Zone),"领取临近邀请");
        var before = store.FollowInvitation(active,soon,Now,Zone);
        Require(!before.CanRecord(Now,Zone) && !before.Summary.Contains("已完成"),"不推断结果");
        upcoming.Title = "已改期";
        Require(!store.FollowUpCurrent(before,active,Now,Zone),"改动后邀请失效");
        Console.WriteLine("PASS 单次回访、跨午夜、过期、同名隔离、重启和旧窗口保护");
    }
}
