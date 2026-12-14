using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

// 本机选择启用。只读 finals-sync，原有 ReminderStore 仍是唯一日程写入者。
internal sealed partial class ReminderStore
{
    private const string StudyPrefix = "finals-";
    private string[] studyIds = new string[0];
    private DateTime lastStudyRead;
    private DateTime studyDay;
    private DateTime lastStudyWrite;
    private long studyLength;

    internal static bool Study(ReminderEvent e)
    {
        return e != null && e.Id != null && e.Id.StartsWith(StudyPrefix, StringComparison.Ordinal);
    }

    internal bool RefreshStudy(List<ReminderEvent> events, DateTime now)
    {
        if (now >= lastStudyRead && now - lastStudyRead < TimeSpan.FromSeconds(9)) return false;
        lastStudyRead = now;
        try
        {
            if (!File.Exists(Path.Combine(directory, "finals-sync.enabled"))) return false;
            var home = Environment.GetEnvironmentVariable("FINALS_HOME");
            if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".finals-sync");
            var db = new FileInfo(Path.Combine(home, "study.db"));
            if (!db.Exists || (studyDay == now.Date && db.LastWriteTimeUtc == lastStudyWrite && db.Length == studyLength)) return false;
            var state = ReadStudy(db.FullName, now);
            bool saved = ApplyStudy(events, state, now);
            studyDay = now.Date;
            lastStudyWrite = db.LastWriteTimeUtc;
            studyLength = db.Length;
            return saved;
        }
        catch (Exception ex)
        {
            // 文件正处于写入、宿主缺少 SQLite 或课表格式错误时保留原事件，下轮重试。
            System.Diagnostics.Trace.WriteLine(ex.Message);
            return false;
        }
    }

    internal bool ApplyStudy(List<ReminderEvent> events, Dictionary<string,string> state, DateTime now)
    {
        string date = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string plan;
        state.TryGetValue("日/" + date, out plan);
        var next = new List<ReminderEvent>();
        var keys = new List<string>();
        DateTime previous = now.Date;
        foreach (string part in (plan ?? "").Split(new[]{'|'}, StringSplitOptions.RemoveEmptyEntries))
        {
            string item = part.Trim();
            if (item.Length < 13 || item[5] != '-' || !char.IsWhiteSpace(item[11])) throw new FormatException();
            string start = item.Substring(0,5), end = item.Substring(6,5);
            var a = DateTime.ParseExact(date+" "+start, TimeFormat, CultureInfo.InvariantCulture);
            var b = DateTime.ParseExact(date+" "+end, TimeFormat, CultureInfo.InvariantCulture);
            if (a < previous || b <= a) throw new FormatException();
            previous = b;
            string task = item.Substring(12).Trim();
            string done;
            if (new[]{"考试","休息","自留","机动","不可用","午餐","晚餐","不提醒","已完成","已取消"}.Any(task.Contains)
                || (state.TryGetValue("完成/"+date+"/"+start, out done) && !string.IsNullOrEmpty(done))) continue;
            string id = StudyPrefix + date + "-" + start.Replace(":","") + "-" + end.Replace(":","");
            keys.Add(id);
            var existing = events.Find(e => e.Id == id);
            string title = start+"–"+end+" "+task;
            if (title.Length > ReminderEvent.TitleLimit) title = title.Substring(0,ReminderEvent.TitleLimit-1).TrimEnd() + "…";
            if (existing != null)
            {
                if (existing.Title == title) next.Add(existing);
                else { var copy = existing.Clone(); copy.Title = title; next.Add(copy); }
                continue;
            }
            // 用户主动删除或在桌宠中点过完成的时段不要重新创建。
            if (studyIds.Contains(id) || b <= now) continue;
            int duration = (int)(b-a).TotalMinutes;
            int lead = duration <= 60 ? 0 : Math.Min(60, duration/2);
            if (b.AddMinutes(-lead) < now.AddMinutes(-1)) lead = 0;
            long ticks = DateTime.UtcNow.Ticks;
            next.Add(new ReminderEvent {
                Id=id, Title=title, LocalStart=b, LocalEnd=b, LocalRemindAt=b,
                Level=lead==0 ? ReminderLevel.AtTime : ReminderLevel.RepeatWithAsk,
                LeadMinutes=lead, RepeatMinutes=ReminderEvent.MaxRepeatMinutes,
                AskTiming=ReminderAskTiming.AtEnd, CreatedUtcTicks=ticks, UpdatedUtcTicks=ticks
            });
        }
        var merged = events.Where(e => !Study(e) || e.LocalEnd.Date != now.Date).Concat(next).ToList();
        if (merged.Count > MaxEvents) throw new IOException("日程已满");
        if (studyIds.SequenceEqual(keys) && events.SequenceEqual(merged)) return false;
        var old = studyIds;
        studyIds = keys.ToArray();
        if (!TrySave(merged)) { studyIds = old; throw new IOException(SaveError); }
        events.Clear();
        events.AddRange(merged);
        return true;
    }

    // Windows 系统 SQLite，按版本倒序取当天的最终值，不读取聊天或学习资料。
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] name, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int n, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text16(IntPtr statement, int col);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);

    internal static Dictionary<string,string> ReadStudy(string path, DateTime now)
    {
        var result = new Dictionary<string,string>();
        IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
        string date = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        try
        {
            if (sqlite3_open_v2(System.Text.Encoding.UTF8.GetBytes(path+"\0"),out db,1,IntPtr.Zero)!=0)
                throw new IOException("无法只读打开复习台账");
            string sql = "SELECT changes FROM log WHERE instr(changes,'"+date+"')>0 ORDER BY v DESC";
            if (sqlite3_prepare16_v2(db,sql,-1,out stmt,IntPtr.Zero)!=0) throw new IOException("读取台账失败");
            int rc;
            var parser = Json();
            while ((rc=sqlite3_step(stmt))==100)
            {
                var row = parser.Deserialize<Dictionary<string,string>>(Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0)));
                foreach (var pair in row)
                    if ((pair.Key=="日/"+date || pair.Key.StartsWith("完成/"+date+"/", StringComparison.Ordinal))
                        && !result.ContainsKey(pair.Key)) result.Add(pair.Key,pair.Value);
            }
            if (rc!=101) throw new IOException("台账忙");
            return result;
        }
        finally
        {
            if (stmt!=IntPtr.Zero) sqlite3_finalize(stmt);
            if (db!=IntPtr.Zero) sqlite3_close(db);
        }
    }
}
