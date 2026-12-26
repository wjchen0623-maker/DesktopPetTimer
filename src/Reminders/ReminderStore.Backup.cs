using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

internal sealed partial class ReminderStore
{
    internal sealed class BackupDocument
    {
        public string Format { get; set; }
        public int Version { get; set; }
        public long ExportedUtcTicks { get; set; }
        public ReminderQuietHours QuietHours { get; set; }
        public List<ReminderRecord> Active { get; set; }
        public List<HistoryEntry> History { get; set; }
    }

    internal sealed class BackupPlan
    {
        internal BackupDocument Source;
        internal readonly List<ReminderEvent> Active = new List<ReminderEvent>();
        internal readonly List<HistoryEntry> History = new List<HistoryEntry>();
        internal int Skipped, Expired, SkippedSnoozes;
    }

    private const string BackupFormat = "DesktopPetTimer.Reminders";
    private const int BackupLimit = 32 * 1024 * 1024;
    private static readonly UTF8Encoding BackupEncoding = new UTF8Encoding(false, true);

    private static bool ValidTicks(long value) { return value >= 0 && value <= DateTime.MaxValue.Ticks; }

    // ToEvent 兼容旧档时允许部分默认值。导入的独立文件必须先满足当前格式，不能静默丢弃坏记录。
    private static void CheckBackupRecord(ReminderRecord record, HashSet<string> ids)
    {
        if (record == null || !System.Text.RegularExpressions.Regex.IsMatch(record.Id ?? "", @"\A[a-zA-Z0-9_-]{1,100}\z") ||
            !ids.Add(record.Id) || string.IsNullOrWhiteSpace(record.Title) || record.Title.Length > ReminderEvent.TitleLimit ||
            record.Title.Any(char.IsControl) || record.Level < 1 || record.Level > 3 || record.Status < 0 || record.Status > 2 ||
            record.AskTiming < 0 || record.AskTiming > 2 || record.PendingCard < 0 || record.PendingCard > 3 ||
            record.AskLead < 0 || record.AskLead > ReminderEvent.MaxLeadMinutes ||
            !ValidTicks(record.LastFired) || !ValidTicks(record.LastAsk) || !ValidTicks(record.Updated) || !ValidTicks(record.Created) ||
            (record.Level > 1 && record.Repeat < ReminderEvent.MinRepeatMinutes))
            throw new IOException("备份中存在重复编号或无效日程。");
        var evt = record.ToEvent();
        if (evt == null || (record.PendingCard != 0 && !evt.PendingCard.HasValue) ||
            (evt.Level == ReminderLevel.AtTime && evt.LocalRemindAt == DateTime.MinValue))
            throw new IOException("备份中的时间或提醒进度无效。");
    }

    private static void CheckBackup(BackupDocument doc)
    {
        if (doc == null || doc.Format != BackupFormat || (doc.Version != 1 && doc.Version != 2) || doc.Active == null || doc.History == null ||
            doc.Active.Count > MaxEvents || !ValidTicks(doc.ExportedUtcTicks) || doc.ExportedUtcTicks == 0 ||
            doc.QuietHours == null || !doc.QuietHours.Valid)
            throw new IOException("请选择桌宠导出的日程 JSON 备份，文件格式或版本不匹配。");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var tails = new HashSet<string>();
        foreach (var record in doc.Active)
        {
            CheckBackupRecord(record,ids);
            if (record.Recurrence != null && (doc.Version < 2 ||
                (!record.Recurrence.Closed && !tails.Add(record.Recurrence.Key))))
                throw new IOException("备份中的周期日程重复或版本不匹配。");
            if (Study(record.ToEvent()) || record.Status != (int)ReminderStatus.Pending)
                throw new IOException("备份中含有无效的活动日程。");
        }
        foreach (var item in doc.History)
        {
            if (item == null || !ValidTicks(item.ArchivedUtcTicks) || !ValidTicks(item.ResultUtcTicks))
                throw new IOException("备份中的归档时间无效。");
            CheckBackupRecord(item.Event,ids);
            if (item.Event.Recurrence != null && (doc.Version < 2 || !item.Event.Recurrence.Closed))
                throw new IOException("历史日程不能继续生成新日程。");
            bool valid = item.Event.Status == (int)ReminderStatus.Done ? item.Outcome == "已完成" :
                item.Event.Status == (int)ReminderStatus.Cancelled ? item.Outcome == "已取消" ||
                    (item.Event.Recurrence != null && item.Outcome == "已跳过") :
                item.Outcome == "完成情况未确认" || item.Outcome == "未完成";
            if (!valid) throw new IOException("备份中的完成情况无效。");
        }
    }

    internal bool ExportBackup(string path, IList<ReminderEvent> active, DateTimeOffset now)
    {
        return WithWriteLock(delegate {
            var history = ReadHistory();
            var archived = history.ToDictionary(entry => entry.Event.Id);
            var doc = new BackupDocument { Format = BackupFormat, Version = 1, ExportedUtcTicks = now.UtcTicks,
                QuietHours = QuietHours, Active = new List<ReminderRecord>(), History = history };
            foreach (var item in active)
            {
                // 结束询问和稍后卡片可以同时出现在活动与历史中，备份只保留一个逻辑事件。
                if (Study(item)) continue;
                HistoryEntry previous;
                if (archived.TryGetValue(item.Id, out previous) || item.Status != ReminderStatus.Pending)
                {
                    // 完成已写入、归档尚未执行的短暂窗口也须保留下一次。
                    if (item.Recurrence != null && item.Recurrence.HasNext)
                    {
                        var next = NextAvailable(item, archived.ContainsKey, active);
                        if (next != null) doc.Active.Add(ReminderRecord.FromEvent(next));
                    }
                    if (previous != null)
                    {
                        // 回应先保存到活动文件。轮询前导出时只刷新备份中的旧副本，保留手动补记和归档时刻。
                        if (previous.ResultUtcTicks == 0 && item.UpdatedUtcTicks >= previous.Event.Updated)
                            ArchiveOne(archived,item,now);
                        continue;
                    }
                }
                var record = ReminderRecord.FromEvent(item);
                if (item.Status == ReminderStatus.Pending) doc.Active.Add(record);
                else
                {
                    if (record.Recurrence != null) record.Recurrence.Closed = true;
                    history.Add(new HistoryEntry { Event = record, ArchivedUtcTicks = now.UtcTicks,
                        Outcome = item.Status == ReminderStatus.Done ? "已完成" : item.Recurrence == null ? "已取消" : "已跳过" });
                }
            }
            if (doc.Active.Any(evt => evt.Recurrence != null) || history.Any(row => row.Event.Recurrence != null))
                doc.Version = 2;
            CheckBackup(doc);
            string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(doc);
            if (BackupEncoding.GetByteCount(json) > BackupLimit) throw new IOException("备份超过 32 MB。");
            WriteExport(path,json,false);
            return true;
        });
    }

    private static BackupDocument ReadBackup(string path)
    {
        using (var stream = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            if (stream.Length <= 0 || stream.Length > BackupLimit) throw new IOException("备份为空或超过 32 MB。");
            try
            {
                using (var reader = new StreamReader(stream,BackupEncoding,false))
                {
                    var json = new JavaScriptSerializer { MaxJsonLength = BackupLimit, RecursionLimit = 16 };
                    var doc = json.Deserialize<BackupDocument>(reader.ReadToEnd().TrimStart('\uFEFF'));
                    CheckBackup(doc);
                    return doc;
                }
            }
            catch (Exception ex)
            {
                if (!IsJsonReadError(ex)) throw;
                throw new IOException("备份解析失败，请检查文件是否完整。",ex);
            }
        }
    }

    private static BackupPlan Plan(BackupDocument source, IList<ReminderEvent> active, List<HistoryEntry> history,
        DateTimeOffset now, TimeZoneInfo zone)
    {
        var plan = new BackupPlan { Source = source };
        var ids = new HashSet<string>(active.Select(item => item.Id).Concat(history.Select(item => item.Event.Id)));
        foreach (var old in source.History)
        {
            if (!ids.Add(old.Event.Id)) { plan.Skipped++; continue; }
            if (old.Event.Snooze > now.UtcTicks) plan.SkippedSnoozes++;
            plan.History.Add(old);
        }
        var localSeries = new HashSet<string>(active.Where(e => e.Recurrence != null && !e.Recurrence.Closed)
            .Select(e => e.Recurrence.Key));
        foreach (var record in source.Active)
        {
            if (record.Recurrence != null && !record.Recurrence.Closed && localSeries.Contains(record.Recurrence.Key))
            { plan.Skipped++; continue; }
            var evt = record.ToEvent();
            evt.AllowModelGreeting = false;
            while (evt != null)
            {
                if (!ids.Add(evt.Id)) { plan.Skipped++; break; }
                if (evt.IsCurrent(now,zone)) { plan.Active.Add(evt); break; }
                if (++plan.Expired > 10000) throw new IOException("备份需补记超过一万次过期日程，请选择较新的备份。");
                var next = NextAvailable(evt,ids.Contains,active);
                if (evt.SnoozeUntilUtcTicks > now.UtcTicks) plan.SkippedSnoozes++;
                if (evt.Recurrence != null) evt.Recurrence.Closed = true;
                evt.PendingCard = null;
                evt.SnoozeUntilUtcTicks = 0;
                plan.History.Add(new HistoryEntry { Event = ReminderRecord.FromEvent(evt),
                    ArchivedUtcTicks = now.UtcTicks, Outcome = "完成情况未确认" });
                evt = next;
            }
        }
        if (active.Count + plan.Active.Count > MaxEvents)
            throw new IOException("合并后活动日程会超过 " + MaxEvents + " 项，请先腾出空间。");
        return plan;
    }

    internal BackupPlan PreviewBackup(string path, IList<ReminderEvent> active, DateTimeOffset now, TimeZoneInfo zone)
    {
        BackupPlan plan = null;
        BackupDocument source;
        try { source = ReadBackup(path); }
        catch (IOException error) { SaveError = error.Message; return null; }
        catch (UnauthorizedAccessException error) { SaveError = error.Message; return null; }
        // 模型授权只对原设备的原记录有效，不能通过文件给新事件授权。
        foreach (var item in source.History) item.Event.AllowModelGreeting = false;
        WithWriteLock(delegate {
            plan = Plan(source,active,ReadHistory(),now,zone);
            return true;
        });
        return plan;
    }

    internal bool MergeBackup(BackupPlan preview, IList<ReminderEvent> active, bool restoreQuiet,
        DateTimeOffset now, TimeZoneInfo zone)
    {
        return WithWriteLock(delegate {
            var history = ReadHistory();
            // 只使用用户看过的文件快照。预览期间可能有新提醒或日程到期，须重算并比对实际新增项。
            var plan = Plan(preview.Source,active,history,now,zone);
            if (plan.SkippedSnoozes != preview.SkippedSnoozes ||
                !plan.Active.Select(e=>e.Id).SequenceEqual(preview.Active.Select(e=>e.Id)) ||
                !plan.History.Select(e=>e.Event.Id).SequenceEqual(preview.History.Select(e=>e.Event.Id)))
            { SaveError = "预览后日程已变化，请重新选择备份核对。"; return false; }
            var merged = active.Concat(plan.Active).ToList();
            var quiet = restoreQuiet ? plan.Source.QuietHours : QuietHours;
            history.AddRange(plan.History);
            if (plan.History.Count > 0 && (plan.Active.Count > 0 || restoreQuiet)) SaveHistoryBatchLocked(merged,history,quiet);
            else if (plan.History.Count > 0) WriteHistory(history);
            else if (plan.Active.Count > 0 || restoreQuiet) SaveLocked(merged,null,quiet);
            foreach (var item in plan.Active) active.Add(item);
            return true;
        });
    }

    // CSV 是可阅读的筛选结果。文本字段按字面值输出，阻止表格软件把标题解释为公式。
    private static string Cell(string value)
    {
        string text = value ?? "";
        string trimmed = text.TrimStart();
        if (trimmed.Length != 0 && "=+-@＝＋－＠".IndexOf(trimmed[0]) >= 0) text = "'" + text;
        return "\"" + text.Replace("\"","\"\"") + "\"";
    }

    private static string LocalStamp(long ticks)
    {
        return ticks > 0 && ValidTicks(ticks) ? new DateTime(ticks,DateTimeKind.Utc).ToLocalTime().ToString(TimeFormat) : "";
    }

    internal static void ExportHistory(string path, IEnumerable<HistoryEntry> matches)
    {
        var output = new StringBuilder("标题,开始,结束,结果,重要日程,提醒规则,归档时间,补记时间\r\n");
        foreach (var row in matches)
        {
            var evt = row.Event.ToEvent();
            var values = new[] { row.Event.Title, row.Event.Start, row.Event.End, row.Outcome,
                row.Event.Important ? "是" : "否", evt == null ? "" : LevelDetail(evt),
                LocalStamp(row.ArchivedUtcTicks), LocalStamp(row.ResultUtcTicks) };
            output.Append(string.Join(",",values.Select(Cell))).Append("\r\n");
        }
        WriteExport(path,output.ToString(),true);
    }

    private static void WriteExport(string path, string data, bool csv)
    {
        string name = Path.GetFileName(path);
        if (!string.Equals(Path.GetExtension(path),csv ? ".csv" : ".json",StringComparison.OrdinalIgnoreCase) ||
            new[] { "events.json", "history.json", "history.pending.json" }.Contains(name,StringComparer.OrdinalIgnoreCase))
            throw new IOException("请使用正确的文件扩展名，并避开日程数据文件名。");
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)),Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using (var stream = File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (var writer = new StreamWriter(stream,new UTF8Encoding(csv))) writer.Write(data);
            if (File.Exists(path)) File.Replace(temp,path,null);
            else File.Move(temp,path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
