using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

internal sealed partial class ReminderStore
{
    internal sealed class HistoryEntry
    {
        public ReminderRecord Event { get; set; }
        public long ArchivedUtcTicks { get; set; }
        public string Outcome { get; set; }
        public bool FollowedUp { get; set; }
        public long ResultUtcTicks { get; set; }

        internal HistoryEntry Copy()
        {
            var copy = (HistoryEntry)MemberwiseClone();
            copy.Event = Event.Copy();
            return copy;
        }
    }

    internal sealed class HistoryDocument
    {
        public int Version { get; set; }
        public List<HistoryEntry> Events { get; set; }
        public string Batch { get; set; }
    }

    private readonly Dictionary<string, long> archivedProgress = new Dictionary<string, long>();
    internal string HistoryPath { get { return Path.Combine(directory, "history.json"); } }
    internal string HistoryError { get; private set; }
    internal long HistoryRevision { get; private set; }

    // 每次仍读取原文来识别外部替换。只复用完全相同的解析结果，编辑和失败回滚不共享对象。
    private Tuple<string, HistoryDocument> historyCache;

    // 供本地历史读取。原始时段、是否收到与用户明确标记的完成状态均保留。
    internal List<HistoryEntry> ReadHistory()
    {
        string json;
        try { json = File.ReadAllText(pendingHistory != null && File.Exists(PendingPath) ? PendingPath : HistoryPath, Encoding.UTF8); }
        catch (FileNotFoundException) { if (pendingHistory != null) throw; return new List<HistoryEntry>(); }
        catch (DirectoryNotFoundException) { if (pendingHistory != null) throw; return new List<HistoryEntry>(); }
        var cached = historyCache;
        if (cached != null && cached.Item1 == json && (pendingHistory == null || pendingHistory == cached.Item2.Batch))
            return cached.Item2.Events.Select(row => row.Copy()).ToList();

        var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        try
        {
            var doc = serializer.Deserialize<HistoryDocument>(json);
            if (doc == null || doc.Version != 1 || doc.Events == null || (pendingHistory != null && doc.Batch != pendingHistory) ||
                doc.Events.Any(entry => entry == null || entry.Event == null || string.IsNullOrEmpty(entry.Event.Id)) ||
                doc.Events.Select(entry => entry.Event.Id).Distinct().Count() != doc.Events.Count)
                throw new IOException("日程历史格式无法识别。");
            historyCache = Tuple.Create(json, doc);
            return doc.Events.Select(row => row.Copy()).ToList();
        }
        catch (Exception error)
        {
            if (!IsJsonReadError(error)) throw;
            throw new IOException("日程历史解析失败。", error);
        }
    }

    private void WriteHistory(IEnumerable<HistoryEntry> entries)
    {
        var doc = new HistoryDocument { Version = 1, Events = entries.OrderBy(entry => entry.ArchivedUtcTicks).ToList() };
        string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(doc);
        WriteAtomic(HistoryPath, json);
        doc.Events = doc.Events.Select(row => row.Copy()).ToList();
        historyCache = Tuple.Create(json, doc);
        HistoryRevision++;
    }

    internal List<HistoryEntry> HistoryForDisplay()
    {
        var entries = ReadHistory();
        if (restoredHistoryId != null) entries.RemoveAll(item => item.Event.Id == restoredHistoryId);
        return entries;
    }

    internal List<ReminderEvent> RestorableEvents(IEnumerable<ReminderEvent> active, DateTimeOffset now, TimeZoneInfo zone)
    {
        return RestorableEvents(HistoryForDisplay(), active, now, zone);
    }

    internal static List<ReminderEvent> RestorableEvents(IEnumerable<HistoryEntry> history,
        IEnumerable<ReminderEvent> active, DateTimeOffset now, TimeZoneInfo zone)
    {
        var activeIds = new HashSet<string>(active.Select(evt => evt.Id));
        return history.Where(entry => entry.ResultUtcTicks == 0 && entry.Event.Status == (int)ReminderStatus.Done && !activeIds.Contains(entry.Event.Id))
            .Select(entry => entry.Event.ToEvent()).Where(evt => evt != null && ReminderSchedule.ToUtc(evt.LocalEnd, zone) > now)
            .OrderBy(evt => evt.LocalEnd).ToList();
    }

    internal bool TryRestore(List<ReminderEvent> active, string id, DateTimeOffset now, TimeZoneInfo zone)
    {
        ReminderEvent restored = null;
        bool saved = WithWriteLock(delegate
        {
            if (active.Count >= MaxEvents) { SaveError = "日程已满，请先腾出一项再恢复。"; return false; }
            restored = RestorableEvents(active, now, zone).FirstOrDefault(evt => evt.Id == id);
            if (restored == null) { SaveError = "这项日程已结束或已恢复。"; return false; }
            if (restored.Recurrence != null) restored.Recurrence.Closed = true;
            ReminderSchedule.Restore(restored, now, zone);
            return SaveLocked(active.Concat(new[] { restored }), id);
        });
        if (!saved) return false;
        active.Add(restored);
        // 活动事件和待清理的历史 ID 已一起落盘。即使随后退出，也能在下次写入前完成清理。
        HistoryError = WithWriteLock(delegate { return true; }) ? null : SaveError;
        return true;
    }

    private void FinishRestoreLocked()
    {
        var history = ReadHistory();
        if (history.RemoveAll(entry => entry.Event.Id == restoredHistoryId) != 0) WriteHistory(history);
        var doc = Json().Deserialize<ReminderDocument>(loadedJson);
        doc.RestoredHistoryId = null;
        string json = Json().Serialize(doc);
        WriteAtomic(file, json);
        loadedJson = json;
        restoredHistoryId = null;
    }

    // 在同一写锁内先更新历史，再精简活动文件。中断后可按稳定 ID 重试。
    internal bool ArchiveEnded(List<ReminderEvent> events, ReminderEvent showing, DateTimeOffset now, TimeZoneInfo zone,
        ReminderQueue queue = null)
    {
        var ended = events.Where(evt => !evt.IsCurrent(now, zone)).ToList();
        var rolling = events.Where(evt => ShouldAdvance(evt,now,zone,events)).ToList();
        if (ended.Count == 0 && rolling.Count == 0)
        {
            bool ready = (restoredHistoryId == null && pendingHistory == null) || WithWriteLock(delegate { return true; });
            HistoryError = ready ? null : SaveError;
            return ready;
        }
        var due = new HashSet<ReminderEvent>(ReminderSchedule.Evaluate(ended, now, zone, QuietHours).Select(item => item.Event));
        var retired = new HashSet<ReminderEvent>();
        var changed = new List<ReminderEvent>();
        foreach (var evt in ended)
        {
            long version;
            if (!archivedProgress.TryGetValue(evt.Id, out version) || version != evt.UpdatedUtcTicks) changed.Add(evt);
            bool laterAlert = evt.Status == ReminderStatus.Pending && (evt.SnoozeUntilUtcTicks > now.UtcTicks ||
                (!evt.Muted && evt.Level == ReminderLevel.AtTime && ReminderSchedule.ToUtc(evt.LocalRemindAt, zone) > now));
            if (evt != showing && !laterAlert && !due.Contains(evt) && (queue == null || !queue.KeepTerminal(evt, now)))
                retired.Add(evt);
        }
        if (changed.Count == 0 && retired.Count == 0 && rolling.Count == 0) return true;
        foreach (var evt in retired) if (!changed.Contains(evt)) changed.Add(evt);
        var added = new List<ReminderEvent>();
        var closed = new List<ReminderEvent>();
        bool saved = WithWriteLock(delegate
        {
            if (rolling.Count > 0)
                return AdvanceLocked(events,rolling,retired,changed,added,closed,now,zone);
            if (changed.Count != 0)
            {
                var history = new Dictionary<string, HistoryEntry>();
                foreach (var old in ReadHistory()) history[old.Event.Id] = old;
                foreach (var evt in changed) ArchiveOne(history,evt,now);
                WriteHistory(history.Values);
            }
            return retired.Count == 0 || SaveLocked(events.Where(evt => !retired.Contains(evt)).ToList());
        });
        HistoryError = saved ? null : SaveError;
        if (!saved) return false;
        foreach (var evt in changed) archivedProgress[evt.Id] = evt.UpdatedUtcTicks;
        foreach (var evt in retired) archivedProgress.Remove(evt.Id);
        events.RemoveAll(retired.Contains);
        foreach (var evt in closed) evt.Recurrence.Closed = true;
        events.AddRange(added);
        return true;
    }
}
