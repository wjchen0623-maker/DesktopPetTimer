using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

/// <summary>
/// 日程与提醒进度单独持久化，和 preferences.txt、聊天记录分开。
/// 写入采用临时文件替换。异常文件保留原件并进入只读状态，恢复逻辑见 ReminderStore.Recovery。
/// </summary>
internal sealed partial class ReminderStore
{
    internal const int MaxEvents = 200;
    private const string TimeFormat = "yyyy-MM-dd HH:mm";
    private readonly string directory;
    private readonly string file;
    private readonly string daysDirectory;
    private string loadedJson;
    private string restoredHistoryId;
    private bool readFailed;

    internal ReminderStore(string folder)
    {
        directory = Path.Combine(folder, "Reminders");
        file = Path.Combine(directory, "events.json");
        daysDirectory = Path.Combine(directory, "Days");
    }

    internal string FilePath { get { return file; } }
    internal ReminderQuietHours QuietHours = new ReminderQuietHours();

    internal string DaysDirectory { get { return daysDirectory; } }
    internal string SaveError { get; private set; }

    internal List<ReminderEvent> Load()
    {
        readFailed = false;
        recoveryOriginal = null;
        RecoveryNotice = null;
        studyIds = new string[0];
        QuietHours = new ReminderQuietHours();
        restoredHistoryId = pendingHistory = loadedJson = null;
        var events = new List<ReminderEvent>();
        try
        {
            byte[] original = File.ReadAllBytes(file);
            try
            {
                loadedJson = BackupEncoding.GetString(original).TrimStart('\uFEFF');
                bool invalidGrant;
                int rejected = DecodeEvents(events, out invalidGrant);
                if (rejected != 0 || invalidGrant)
                    ProtectOriginal(original, (rejected == 0 ? "" : "有 " + rejected + " 条异常日程未载入。") +
                        (invalidGrant ? "格式异常的模型问候授权已关闭。" : ""));
            }
            catch (Exception ex)
            {
                if (!IsJsonReadError(ex)) throw;
                ProtectOriginal(original, "日程文件格式异常。");
            }
        }
        catch (FileNotFoundException) { loadedJson = null; }
        catch (DirectoryNotFoundException) { loadedJson = null; }
        catch (IOException) { BlockAccess(); throw; }
        catch (UnauthorizedAccessException) { BlockAccess(); throw; }
        return events;
    }

    internal bool TrySave(IEnumerable<ReminderEvent> events)
    {
        return WithWriteLock(delegate { return SaveLocked(events); });
    }

    internal bool SaveQuietHours(ReminderQuietHours value, IEnumerable<ReminderEvent> events)
    {
        if (value == null || !value.Valid) return false;
        return WithWriteLock(delegate { return SaveLocked(events, null, value); });
    }

    private bool WithWriteLock(Func<bool> write, bool repair = false)
    {
        try
        {
            Directory.CreateDirectory(directory);
            SaveError = null;
            if (readFailed && !repair) { SaveError = RecoveryNotice; return false; }
            using (var writeLock = new FileStream(file + ".lock", FileMode.OpenOrCreate,
                FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                if (repair)
                {
                    if (!CanRepair || !File.ReadAllBytes(file).SequenceEqual(recoveryOriginal))
                    { SaveError = "原文件已变化，请重新打开桌宠核对日程。"; return false; }
                    PreserveOriginal(recoveryOriginal);
                    return write();
                }
                string current = File.Exists(file) ? File.ReadAllText(file, Encoding.UTF8) : null;
                if (current != loadedJson) { SaveError = "其他实例已修改日程，请重新打开桌宠后再试。"; return false; }
                if (pendingHistory != null) FinishHistoryBatchLocked();
                if (restoredHistoryId != null) FinishRestoreLocked();
                return write();
            }
        }
        catch (IOException error) { SaveError = error.Message; }
        catch (UnauthorizedAccessException error) { SaveError = error.Message; }
        return false;
    }

    private bool SaveLocked(IEnumerable<ReminderEvent> events, string restoredId = null, ReminderQuietHours quietHours = null,
        string historyBatch = null)
    {
        var document = new ReminderDocument { Version = 1, Events = new List<ReminderRecord>(), RestoredHistoryId = restoredId };
        if (events != null)
            foreach (ReminderEvent evt in events)
            {
                if (evt == null || document.Events.Count >= MaxEvents)
                    throw new IOException("日程为空或超过容量，未覆盖原文件。");
                document.Events.Add(ReminderRecord.FromEvent(evt));
            }
        document.StudyIds = studyIds;
        document.PendingHistory = historyBatch;
        document.QuietHours = quietHours ?? QuietHours;
        string json = Json().Serialize(document);
        WriteAtomic(file, json);
        loadedJson = json;
        QuietHours = document.QuietHours;
        restoredHistoryId = restoredId;
        pendingHistory = historyBatch;
        Snapshot(document);
        try { RefreshMirrors(events); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return true;
    }

    private static void WriteAtomic(string path, string json)
    {
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, json, new UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
    }

    /// <summary>按天生成只读的 .txt 镜像，方便用户按天查看；权威数据仍是 events.json。</summary>
    internal void RefreshMirrors(IEnumerable<ReminderEvent> events)
    {
        var byDay = new Dictionary<DateTime, List<ReminderEvent>>();
        if (events != null)
        {
            foreach (ReminderEvent evt in events)
            {
                if (evt == null) continue;
                DateTime day = evt.LocalStart.Date;
                List<ReminderEvent> list;
                if (!byDay.TryGetValue(day, out list)) { list = new List<ReminderEvent>(); byDay.Add(day, list); }
                list.Add(evt);
            }
        }
        if (byDay.Count == 0 && !Directory.Exists(daysDirectory)) return;
        Directory.CreateDirectory(daysDirectory);
        DateTime now = DateTime.Now;
        foreach (KeyValuePair<DateTime, List<ReminderEvent>> pair in byDay)
        {
            string path = Path.Combine(daysDirectory, pair.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt");
            File.WriteAllText(path, BuildDayText(pair.Value, pair.Key, now), new UTF8Encoding(false));
        }
        foreach (string existing in Directory.GetFiles(daysDirectory, "*.txt"))
        {
            DateTime day;
            if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(existing), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) continue;
            if (!byDay.ContainsKey(day.Date)) File.Delete(existing);
        }
    }

    /// <summary>一天的人读文本：按时间从早到晚排列，不依赖写入顺序。</summary>
    internal static string BuildDayText(IList<ReminderEvent> dayEvents, DateTime day, DateTime nowLocal)
    {
        var text = new StringBuilder();
        text.Append(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        text.Append("  ");
        text.Append(day.ToString("dddd", CultureInfo.CurrentCulture));
        text.Append("\r\n\r\n");
        foreach (ReminderEvent evt in dayEvents.OrderBy(item => item.LocalStart))
        {
            text.Append(FormatRange(evt));
            text.Append("  ");
            text.Append(evt.Title);
            text.Append("\r\n   ");
            text.Append(LevelDetail(evt));
            text.Append("  状态：");
            text.Append(evt.StatusText(nowLocal));
            text.Append("\r\n\r\n");
        }
        return text.ToString().TrimEnd('\r', '\n') + "\r\n";
    }

    private static string FormatRange(ReminderEvent evt)
    {
        string start = evt.LocalStart.ToString("H:mm", CultureInfo.CurrentCulture);
        if (evt.LocalEnd <= evt.LocalStart) return start;
        string end = evt.LocalEnd.ToString("H:mm", CultureInfo.CurrentCulture);
        return evt.LocalEnd.Date == evt.LocalStart.Date ? start + "–" + end : start + "–次日 " + end;
    }

    internal static string LevelDetail(ReminderEvent evt)
    {
        return AlertDetail(evt) + (evt.Recurrence == null ? "" : " · " + evt.Recurrence.Label);
    }

    private static string AlertDetail(ReminderEvent evt)
    {
        if (evt.Level == ReminderLevel.AtTime)
            return "第一档（定点提醒 " + (evt.LocalRemindAt.Date > evt.LocalStart.Date ? "次日 " : "") +
                evt.LocalRemindAt.ToString("H:mm", CultureInfo.CurrentCulture) + "）";
        if (Study(evt))
            return "中场休息 " + evt.LocalStart.AddMinutes(-evt.LeadMinutes).ToString("HH:mm") +
                " · 收尾 " + evt.LocalEnd.ToString("HH:mm");
        bool daily = ReminderEvent.IsDayInterval(evt.RepeatMinutes);
        string lead = evt.LeadMinutes > 0 ? "提前 " + (daily ? evt.LeadMinutes / ReminderEvent.MinutesPerDay + " 天" : evt.LeadMinutes + " 分钟") : "从开始时刻";
        string interval = daily ? evt.RepeatMinutes / ReminderEvent.MinutesPerDay + " 天" : evt.RepeatMinutes + " 分钟";
        string text = (evt.Level == ReminderLevel.Repeat ? "第二档" : "第三档") + "（" + lead + "，每 " + interval + "提醒";
        if (evt.Level == ReminderLevel.RepeatWithAsk)
            text += evt.AskTiming == ReminderAskTiming.BeforeStart ? "；开始前 " + evt.AskLeadMinutes + " 分钟询问）" :
                evt.AskTiming == ReminderAskTiming.AtStart ? "；开始时询问）" : "；结束时询问）";
        else text += "）";
        return text;
    }

    // JavaScriptSerializer 的数字转换器有时会将格式错误包装成普通 Exception。
    private static bool IsJsonReadError(Exception error)
    {
        var cause = error.GetBaseException();
        return error is ArgumentException || error is InvalidOperationException || cause is FormatException ||
            cause is InvalidOperationException || cause is IndexOutOfRangeException ||
            cause is OverflowException || cause is InvalidCastException || cause is NotSupportedException ||
            cause is ArgumentException;
    }

    private static JavaScriptSerializer Json()
    {
        return new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
    }

    internal sealed class ReminderDocument
    {
        public int Version { get; set; }
        public string[] StudyIds { get; set; }
        public List<ReminderRecord> Events { get; set; }
        public string RestoredHistoryId { get; set; }
        public string PendingHistory { get; set; }
        public ReminderQuietHours QuietHours { get; set; }
    }

    internal sealed class ReminderRecord
    {
        public string Id { get; set; }
        public string StudyState { get; set; }
        public ReminderRecurrence Recurrence { get; set; }
        public string Title { get; set; }
        public string Start { get; set; }
        public string End { get; set; }
        public string RemindAt { get; set; }
        public int Level { get; set; }
        public int Status { get; set; }
        public int AskTiming { get; set; }
        public int AskLead { get; set; }
        public bool Important { get; set; }
        // 保留 JSON 原始类型，防止 JavaScriptSerializer 把字符串 "true" 转成用户许可。
        internal bool ModelAuthorized { get; private set; }
        internal bool InvalidGrant { get; private set; }
        public object AllowModelGreeting
        {
            get { return ModelAuthorized; }
            set
            {
                InvalidGrant = !(value is bool);
                ModelAuthorized = !InvalidGrant && (bool)value;
            }
        }
        public bool UpcomingMentioned { get; set; }
        public int Lead { get; set; }
        public int Repeat { get; set; }
        public bool Muted { get; set; }
        public int PendingCard { get; set; }
        public long LastFired { get; set; }
        public long LastAsk { get; set; }
        public long Snooze { get; set; }
        public long Created { get; set; }
        public long Updated { get; set; }

        internal ReminderRecord Copy()
        {
            var copy = (ReminderRecord)MemberwiseClone();
            if (Recurrence != null) copy.Recurrence = Recurrence.Copy();
            return copy;
        }

        internal static ReminderRecord FromEvent(ReminderEvent evt)
        {
            return new ReminderRecord
            {
                StudyState = evt.StudyState,
                Recurrence = evt.Recurrence == null ? null : evt.Recurrence.Copy(),
                Id = evt.Id,
                Title = evt.Title,
                Start = evt.LocalStart.ToString(TimeFormat, CultureInfo.InvariantCulture),
                End = evt.LocalEnd.ToString(TimeFormat, CultureInfo.InvariantCulture),
                RemindAt = evt.LocalRemindAt.ToString(TimeFormat, CultureInfo.InvariantCulture),
                Level = (int)evt.Level,
                Status = (int)evt.Status,
                AskTiming = (int)evt.AskTiming,
                AskLead = evt.AskLeadMinutes,
                Important = evt.Important,
                AllowModelGreeting = evt.AllowModelGreeting,
                UpcomingMentioned = evt.UpcomingMentioned,
                Lead = evt.LeadMinutes,
                Repeat = evt.RepeatMinutes,
                Muted = evt.Muted,
                // 保留消费过的提醒点，避免重启后回拨把一次性补发卡恢复为普通待处理卡。
                PendingCard = evt.PendingCard.HasValue && !evt.TerminalCard ? (int)evt.PendingCard.Value + 1 : 0,
                LastFired = evt.LastFiredUtcTicks,
                LastAsk = evt.LastAskUtcTicks,
                Snooze = evt.SnoozeUntilUtcTicks,
                Created = evt.CreatedUtcTicks,
                Updated = evt.UpdatedUtcTicks
            };
        }

        internal ReminderEvent ToEvent()
        {
            DateTime start, end, remindAt;
            if (!DateTime.TryParseExact(Start, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out start) ||
                !DateTime.TryParseExact(End, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out end) ||
                !DateTime.TryParseExact(RemindAt, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out remindAt))
                return null;
            if (string.IsNullOrWhiteSpace(Id)) return null;
            if (Recurrence != null && (!Recurrence.Valid || Id.StartsWith(StudyPrefix,StringComparison.Ordinal))) return null;
            if (string.IsNullOrWhiteSpace(Title) || end < start || (end - start).TotalDays > ReminderEvent.MaxDurationDays ||
                Lead < 0 || Lead > ReminderEvent.MaxLeadMinutes || Repeat < 0 ||
                (Repeat > ReminderEvent.MaxRepeatMinutes && !ReminderEvent.IsDayInterval(Repeat)) ||
                (ReminderEvent.IsDayInterval(Repeat) && Lead % ReminderEvent.MinutesPerDay != 0) ||
                Snooze < 0 || Snooze > DateTime.MaxValue.Ticks) return null;
            var evt = new ReminderEvent
            {
                StudyState = StudyState,
                Recurrence = Recurrence == null ? null : Recurrence.Copy(),
                Id = Id,
                Title = Title ?? "",
                LocalStart = start,
                LocalEnd = end,
                LocalRemindAt = remindAt,
                LeadMinutes = Lead,
                Important = Important,
                AllowModelGreeting = ModelAuthorized,
                UpcomingMentioned = UpcomingMentioned,
                RepeatMinutes = Repeat,
                Muted = Muted,
                LastFiredUtcTicks = LastFired,
                LastAskUtcTicks = LastAsk,
                SnoozeUntilUtcTicks = Snooze,
                CreatedUtcTicks = Created,
                UpdatedUtcTicks = Updated
            };
            long pendingSlot = PendingCard == (int)ReminderOccurrenceKind.Ask + 1 ? LastAsk : LastFired;
            if (PendingCard >= 1 && PendingCard <= 3 && pendingSlot > 0 && pendingSlot <= DateTime.MaxValue.Ticks)
                evt.PendingCard = (ReminderOccurrenceKind)(PendingCard - 1);
            evt.Level = Level == 1 ? ReminderLevel.AtTime : Level == 2 ? ReminderLevel.Repeat :
                Level == 3 ? ReminderLevel.RepeatWithAsk : ReminderLevel.AtTime;
            evt.Status = Status == 1 ? ReminderStatus.Done : Status == 2 ? ReminderStatus.Cancelled : ReminderStatus.Pending;
            evt.AskTiming = AskTiming == 0 ? ReminderAskTiming.AtStart : AskTiming == 2 ? ReminderAskTiming.BeforeStart : ReminderAskTiming.AtEnd;
            if (evt.AskTiming == ReminderAskTiming.BeforeStart && (AskLead < 1 || AskLead > ReminderEvent.MaxLeadMinutes)) return null;
            evt.AskLeadMinutes = AskLead > 0 ? AskLead : 30;
            return evt;
        }
    }
}
