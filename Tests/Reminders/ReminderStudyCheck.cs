using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
internal static class ReminderStudyCheck
{
    static void Require(bool ok,string test) { if (!ok) throw new Exception(test); }
    [STAThread]
    static int Main()
    {
        var root=Path.Combine(Path.GetTempPath(),"PetStudy-"+Guid.NewGuid().ToString("N"));
        var store=new ReminderStore(root);
        var active=store.Load();
        var zone=TimeZoneInfo.Utc;
        var date=new DateTime(2027,1,5);
        string key="日/2027-01-05";
        var plan=new Dictionary<string,string>{{key,"08:00-09:00 数学(已完成)|09:00-10:00 数学|10:00-11:00 机动|12:00-13:30 光谱|15:00-17:00 高流|18:00-20:00 考试"}};
        var manual=new ReminderEvent {Title="保留",LocalStart=date.AddDays(1),LocalEnd=date.AddDays(1),LocalRemindAt=date.AddDays(1)};
        active.Add(manual);
        Require(store.ApplyStudy(active,plan,date) && active.Count==4,"count");
        Require(!store.ApplyStudy(active,plan,date),"idempotence");
        Require(active[1].Level==ReminderLevel.AtTime && active[2].LeadMinutes==45,"short");
        var e=active[3];
        var t=ReminderSchedule.ToUtc(date.AddHours(16),zone);
        var list=new[]{e};
        Require(ReminderSchedule.Evaluate(list,t.AddMinutes(-1),zone).Count==0,"early");
        var pause=ReminderSchedule.Evaluate(list,t,zone).Single();
        Require(pause.Heading=="中场休息","break");
        ReminderSchedule.MarkShown(e,pause,t);
        e.Muted=true;
        Require(ReminderSchedule.Evaluate(list,t.AddMinutes(30),zone).Count==0,"repeated");
        Require(ReminderSchedule.Evaluate(list,t.AddHours(1),zone).Single().Heading=="本节时间到","end");
        Require(ReminderSchedule.Evaluate(list,t.AddHours(2),zone).Count==0,"stale");
        active.RemoveAt(1);
        Require(store.TrySave(active),"manual removal");
        store=new ReminderStore(root);
        active=store.Load();
        Require(!store.ApplyStudy(active,plan,date) && active.Count==3,"restore");
        plan[key]="15:30-17:30 高流";
        Require(store.ApplyStudy(active,plan,date) && active.Count==2 && active[0].Id==manual.Id,"reschedule");
        plan["完成/2027-01-05/15:30"]="done";
        Require(store.ApplyStudy(active,plan,date) && active.Count==1,"done");
        var late = new Dictionary<string,string>{{key,"15:00-17:00 高流"}};
        store.ApplyStudy(active,late,date.AddHours(16.5));
        Require(active.Last().Level==ReminderLevel.AtTime,"skip missed break");
        string stateKey="状态/2027-01-05/15:00";
        late[stateKey]="实际开始 15:40";
        store.ApplyStudy(active,late,date.AddHours(15).AddMinutes(40));
        Require(active.Last().LeadMinutes==40,"rebase break");
        late[stateKey]="暂停至 16:00 · 15:40 开始休息";
        store.ApplyStudy(active,late,date.AddHours(15).AddMinutes(40));
        Require(active.Last().SnoozeUntilUtcTicks>0,"resume notification");
        late[stateKey]="已恢复 15:50";
        store.ApplyStudy(active,late,date.AddHours(15).AddMinutes(50));
        Require(active.Last().SnoozeUntilUtcTicks==0 && active.Last().LeadMinutes==35,"resume now");
        late[stateKey]="已取消 16:00";
        store.ApplyStudy(active,late,date.AddHours(16));
        Require(active.Count==1,"cancel clears");
        var path=Environment.GetEnvironmentVariable("PET_TEST_DB");
        if (!string.IsNullOrEmpty(path))
        {
            var state=ReminderStore.ReadStudy(path,DateTime.Today);
            Console.WriteLine("SQLite today: "+state["日/"+DateTime.Today.ToString("yyyy-MM-dd")]);
        }
        Console.WriteLine("Study reminders OK");
        return 0;
    }
}
