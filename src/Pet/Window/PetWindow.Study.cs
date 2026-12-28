using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;

internal sealed partial class PetWindow
{
    private bool studyBusy;
    private void AttachStudyMenu(ContextMenu menu)
    {
        var section = new MenuItem { Header="本节学习" };
        menu.Items.Add(section);
        menu.Opened += delegate {
            section.Items.Clear();
            var now = DateTime.Now;
            var item = reminderEvents.FirstOrDefault(e => ReminderStore.Study(e) &&
                now < e.LocalEnd && e.Title.Length >= 5 &&
                String.CompareOrdinal(e.Title.Substring(0,5), now.ToString("HH:mm")) <= 0);
            section.Visibility = item == null || item.StudyToken == null ? Visibility.Collapsed : Visibility.Visible;
            if (item == null) return;
            section.Items.Add(new MenuItem { Header=item.Title, IsEnabled=false });
            bool paused=(item.StudyState??"").StartsWith("暂停至");
            if (string.IsNullOrEmpty(item.StudyState)) AddStudyChoice(section,item,"现在开始","start");
            if (paused) AddStudyChoice(section,item,"恢复学习","resume");
            else {
                AddStudyChoice(section,item,"休息 10 分钟","pause10");
                AddStudyChoice(section,item,"休息 20 分钟","pause20");
            }
            AddStudyChoice(section,item,"延长 15 分钟","extend15");
            AddStudyChoice(section,item,"延长 30 分钟","extend30");
            AddStudyChoice(section,item,"本节完成","finish");
            AddStudyChoice(section,item,"先停待续","stop");
        };
    }

    private void AddStudyChoice(MenuItem parent,ReminderEvent evt,string text,string op)
    {
        var button=new MenuItem { Header=text };
        button.Click += delegate { RunStudyAction(evt,op); };
        parent.Items.Add(button);
    }

    private void BubbleStudyAction(string op)
    {
        if (reminderOccurrence != null) RunStudyAction(reminderOccurrence.Event,op);
    }

    internal static string SubmitStudyAction(ReminderEvent evt,string op)
    {
        // Only pass a timestamp and fingerprint. Task text never enters a shell.
        if (!ReminderStore.Study(evt) || !Regex.IsMatch(evt.Id, @"\Afinals-\d{4}-\d\d-\d\d-\d{4}-\d{4}\z") ||
            !Regex.IsMatch(evt.StudyToken??"", @"\A[a-f0-9]{64}\z") ||
            !Regex.IsMatch(op, @"\A(start|resume|finish|stop|pause10|pause20|extend15|extend30)\z"))
            return "请刷新学习日程。";
        var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".dsh","skills","finals-sync","scripts","sync.py");
        var time=evt.Id.Substring(18,2)+":"+evt.Id.Substring(20,2)+"-"+evt.Id.Substring(23,2)+":"+evt.Id.Substring(25,2);
        var args="-I -X utf8 \""+path+"\" --source DesktopPet act "+evt.Id.Substring(7,10)+" "+time+" "+op+" "+evt.StudyToken;
        var info=new ProcessStartInfo(@"C:\Python314\python.exe",args) {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true, RedirectStandardOutput=true,
            StandardErrorEncoding=System.Text.Encoding.UTF8
        };
        using (var child=Process.Start(info))
        {
            var errors=child.StandardError.ReadToEndAsync();
            var output=child.StandardOutput.ReadToEndAsync();
            child.WaitForExit();
            output.Wait();
            if(child.ExitCode==0) return null;
            return errors.Result.Trim().Split('\n').Last();
        }
    }

    private async void RunStudyAction(ReminderEvent evt,string op)
    {
        if(studyBusy || !File.Exists(Path.Combine(ReminderFolder,"Reminders","finals-sync.enabled"))) return;
        studyBusy=true;
        string error=null;
        try { error=await Task.Run(()=>SubmitStudyAction(evt,op)); }
        catch(Exception ex) { error=ex.Message; }
        finally { studyBusy=false; }
        if (!IsLoaded) return;
        if (error==null)
        {
            if (reminderOccurrence!=null && reminderOccurrence.Event==evt) EndReminder();
            reminderStore.ForceStudyRefresh();
            CheckReminders();
        }
        if (error!=null && reminderBubble!=null) reminderBubble.ShowSaveError(error);
        else tray.ShowBalloonTip(2500,"本节学习",error??"已同步到复习台账。",System.Windows.Forms.ToolTipIcon.Info);
    }
}
