using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
internal static class StudyBridgeProbe
{
    [STAThread]
    static int Main()
    {
        var home=Environment.GetEnvironmentVariable("FINALS_HOME");
        if (String.IsNullOrEmpty(home) || !File.Exists(Path.Combine(home,"isolated.test"))) throw new Exception("Missing isolation");
        var store=new ReminderStore(home);
        var events=store.Load();
        Func<ReminderEvent> reload=delegate{
            var state=ReminderStore.ReadStudy(Path.Combine(home,"study.db"),DateTime.Today);
            store.ApplyStudy(events,state,DateTime.Now);
            return events.FirstOrDefault();
        };
        var first=reload();
        foreach(var op in new[]{"start","pause10","resume","extend15","stop"})
        {
            var evt=reload();
            var err=PetWindow.SubmitStudyAction(evt,op);
            if(err!=null)throw new Exception(op+" "+err);
            if(op=="start" && PetWindow.SubmitStudyAction(first,"finish")==null) throw new Exception("stale write accepted");
            Console.WriteLine("PASS "+op);
        }
        if(reload()!=null)throw new Exception("not withdrawn");
        return 0;
    }
}
