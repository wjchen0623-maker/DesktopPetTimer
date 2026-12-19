using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

internal sealed partial class ReminderStore
{
    private string pendingHistory;
    private string PendingPath { get { return Path.Combine(directory, "history.pending.json"); } }

    // 同时修改活动日程和历史时，先暂存完整历史，再用 events.json 的批次号提交。
    // 中断发生在提交前，旧历史仍有效。提交后读者按批次读取，后续写入前完成替换。
    private void SaveHistoryBatchLocked(List<ReminderEvent> active, List<HistoryEntry> history, ReminderQuietHours quiet = null)
    {
        var doc = new HistoryDocument { Version = 1, Batch = Guid.NewGuid().ToString("N"),
            Events = history.OrderBy(entry => entry.ArchivedUtcTicks).ToList() };
        WriteAtomic(PendingPath, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(doc));
        try { SaveLocked(active, null, quiet, doc.Batch); }
        finally
        {
            if (pendingHistory != doc.Batch) File.Delete(PendingPath);
        }
        HistoryRevision++;
        try { FinishHistoryBatchLocked(); HistoryError = null; }
        catch (IOException error) { HistoryError = error.Message; }
        catch (UnauthorizedAccessException error) { HistoryError = error.Message; }
    }

    private void FinishHistoryBatchLocked()
    {
        ReadHistory(); // 校验批次，不能用上次未提交的暂存文件覆盖历史。
        if (File.Exists(PendingPath))
        {
            if (File.Exists(HistoryPath)) File.Replace(PendingPath, HistoryPath, null);
            else File.Move(PendingPath, HistoryPath);
        }
        var doc = Json().Deserialize<ReminderDocument>(loadedJson);
        doc.PendingHistory = null;
        string json = Json().Serialize(doc);
        WriteAtomic(file, json);
        loadedJson = json;
        pendingHistory = null;
    }

    internal bool RecordResult(List<ReminderEvent> active, HistoryEntry original, string result,
        DateTimeOffset now, TimeZoneInfo zone)
    {
        if (result != "已完成" && result != "未完成" && result != "完成情况未确认")
        { SaveError = "请选择有效结果。"; return false; }
        return WithWriteLock(delegate {
            var history = ReadHistory();
            var entry = history.Find(row => row.Event.Id == original.Event.Id);
            if (entry == null || entry.ResultUtcTicks != original.ResultUtcTicks || entry.Outcome != original.Outcome ||
                entry.Event.Updated != original.Event.Updated || entry.ArchivedUtcTicks != original.ArchivedUtcTicks)
            { SaveError = "这项历史已变化，请查看最新结果。"; return false; }
            var evt = entry.Event.ToEvent();
            var queued = active.Find(item => item.Id == entry.Event.Id);
            if (evt == null || evt.Status == ReminderStatus.Cancelled || ReminderSchedule.ToUtc(evt.LocalEnd,zone) > now ||
                (queued != null && (queued.IsCurrent(now,zone) || queued.Status != evt.Status ||
                    queued.Title != evt.Title || !evt.HasSameSchedule(ReminderRecord.FromEvent(queued).ToEvent()))))
            { SaveError = "仅能补记已结束且未取消的日程。"; return false; }
            if (entry.Outcome == result) return true;
            // 到期气泡刚刚弹出时，活动记录的提醒进度可能比归档快一轮。
            if (queued != null) entry.Event = ReminderRecord.FromEvent(queued);
            if (entry.Event.Recurrence != null) entry.Event.Recurrence.Closed = true;
            entry.Outcome = result;
            entry.ResultUtcTicks = now.UtcTicks;
            entry.Event.Status = (int)(result == "已完成" ? ReminderStatus.Done : ReminderStatus.Pending);
            entry.Event.Updated = now.UtcTicks;
            entry.Event.PendingCard = 0;
            entry.Event.Snooze = 0;
            if (queued == null) WriteHistory(history);
            else
            {
                var remaining = active.Where(item => item != queued).ToList();
                var next = queued.Recurrence == null ? null : queued.Recurrence.Next(queued);
                if (next != null) remaining.Add(next);
                SaveHistoryBatchLocked(remaining, history);
                active.Remove(queued);
                if (next != null) active.Add(next);
                archivedProgress.Remove(evt.Id);
            }
            return true;
        });
    }
}
