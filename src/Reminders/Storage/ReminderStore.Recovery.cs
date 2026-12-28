using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

internal sealed partial class ReminderStore
{
    // Keep raw rows separate. One field conversion failure must not discard other reminders.
    private sealed class RawDocument
    {
        public int Version { get; set; }
        public object[] Events { get; set; }
        public string[] StudyIds { get; set; }
        public string RestoredHistoryId { get; set; }
        public string PendingHistory { get; set; }
        public ReminderQuietHours QuietHours { get; set; }
    }

    private byte[] recoveryOriginal;
    internal bool ReadOnly { get { return readFailed; } }
    internal bool CanRepair { get { return readFailed && recoveryOriginal != null; } }
    internal string RecoveryNotice { get; private set; }

    private int DecodeEvents(List<ReminderEvent> events, out bool invalidGrant)
    {
        invalidGrant = false;
        var json = Json();
        var doc = json.Deserialize<RawDocument>(loadedJson);
        if (doc == null) throw new ArgumentException("日程文件为空。");
        if (doc.Version != 1) throw new IOException("无法读取此版本的日程。");
        pendingHistory = doc.PendingHistory;
        restoredHistoryId = doc.RestoredHistoryId;
        studyIds = doc.StudyIds ?? new string[0];
        if (doc.QuietHours != null && doc.QuietHours.Valid) QuietHours = doc.QuietHours;
        if (doc.Events == null) throw new ArgumentException("日程文件缺少 Events。");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        foreach (object row in doc.Events)
        {
            try
            {
                if (row == null) continue;
                var record = json.ConvertToType<ReminderRecord>(row);
                if (record == null || record.Level < 1 || record.Level > 3 || record.Status < 0 ||
                    record.Status > 2 || record.AskTiming < 0 || record.AskTiming > 2 ||
                    !ValidTicks(record.LastFired) || !ValidTicks(record.LastAsk) ||
                    !ValidTicks(record.Created) || !ValidTicks(record.Updated)) continue;
                invalidGrant |= record.InvalidGrant;
                var item = record.ToEvent();
                if (item == null) continue;
                if (!ids.Add(item.Id)) duplicates.Add(item.Id);
                else events.Add(item);
            }
            catch (Exception error)
            {
                if (!IsJsonReadError(error)) throw;
            }
        }
        // A response or a model permission must never be attached to an ambiguous ID.
        events.RemoveAll(item => duplicates.Contains(item.Id));
        if (events.Count > MaxEvents) throw new IOException("活动日程超过容量。");
        if (doc.QuietHours != null && !doc.QuietHours.Valid)
            throw new ArgumentException("免打扰时段异常。");
        return doc.Events.Length - events.Count;
    }

    private void BlockAccess()
    {
        readFailed = true;
        recoveryOriginal = null;
        RecoveryNotice = "日程已只读保护。请检查文件版本、容量和读取权限，再重新打开桌宠。";
    }

    private void ProtectOriginal(byte[] original, string reason)
    {
        readFailed = true;
        RecoveryNotice = reason + "现为只读，提醒回应暂时无法保存。";
        if (pendingHistory != null || restoredHistoryId != null || File.Exists(PendingPath))
            RecoveryNotice += "存在未完成的历史写入，请先核对原文件和历史批次。";
        else recoveryOriginal = original;
        try { PreserveOriginal(original); }
        catch (IOException) { RecoveryNotice += "原件仍在，复制失败，请检查磁盘后重试。"; }
        catch (UnauthorizedAccessException) { RecoveryNotice += "原件仍在，请检查写入权限。"; }
    }

    // Restarting on the same damaged file does not make a new copy each time.
    private void PreserveOriginal(byte[] original)
    {
        string path;
        using (var hash = SHA256.Create())
            path = file + ".bad-" + BitConverter.ToString(hash.ComputeHash(original), 0, 12).Replace("-", "");
        if (!File.Exists(path))
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(original, 0, original.Length);
                output.Flush(true);
            }
        if (!File.ReadAllBytes(path).SequenceEqual(original))
            throw new IOException("异常日程副本校验失败，未覆盖原文件。");
    }

    internal string RecoveryDirectory { get { return Path.Combine(directory, "Recovery"); } }

    // Use the existing merge preview. Never restore a raw events.json over live history or grants.
    private void Snapshot(ReminderDocument document)
    {
        if (readFailed) return;
        try
        {
            var active = document.Events.Where(r => r.Status == (int)ReminderStatus.Pending &&
                !r.Id.StartsWith(StudyPrefix, StringComparison.Ordinal)).ToList();
            if (active.Count == 0) return;
            // These are detached records. The original JSON was already committed.
            foreach (var row in active) row.AllowModelGreeting = false;
            var backup = new BackupDocument { Format = BackupFormat, Version = 2,
                ExportedUtcTicks = DateTime.UtcNow.Ticks, QuietHours = document.QuietHours,
                Active = active, History = new List<HistoryEntry>() };
            CheckBackup(backup);
            Directory.CreateDirectory(RecoveryDirectory);
            string path = Path.Combine(RecoveryDirectory, "active-" + Guid.NewGuid().ToString("N") + ".json");
            WriteAtomic(path, Json().Serialize(backup));
            foreach (var old in Directory.GetFiles(RecoveryDirectory, "active-*.json")
                .Where(name => name != path && System.Text.RegularExpressions.Regex.IsMatch(
                    Path.GetFileName(name), @"\Aactive-[0-9a-f]{32}\.json\z"))
                .OrderByDescending(File.GetLastWriteTimeUtc).Skip(2))
                File.Delete(old);
            RecoveryNotice = null;
        }
        catch (IOException) { RecoveryNotice = "日程已保存，本机恢复副本未能更新，请检查磁盘。"; }
        catch (UnauthorizedAccessException) { RecoveryNotice = "日程已保存，请检查恢复目录的写入权限。"; }
    }

    internal bool Repair(IList<ReminderEvent> events)
    {
        return WithWriteLock(delegate {
            SaveLocked(events);
            recoveryOriginal = null;
            RecoveryNotice = null;
            readFailed = false;
            return true;
        }, true);
    }
}
