using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal sealed class ChatOpeningEvent
{
    public string Id { get; set; }
    public string CharacterId { get; set; }
    public string ConversationId { get; set; }
    public string TopicId { get; set; }
    public string SubjectKey { get; set; }
    public int Angle { get; set; }
    public long ShownUtcTicks { get; set; }
    public string Outcome { get; set; }
    public long OutcomeUtcTicks { get; set; }
    public string TextKey { get; set; }
    public List<string> TextTerms { get; set; }
}

internal sealed class ChatOpeningEngagement
{
    public long LastInteractionUtcTicks { get; set; }
    public List<ChatOpeningEvent> Offers { get; set; }
    public ChatOpeningEngagement() { Offers = new List<ChatOpeningEvent>(); }

    internal IList<ChatOpeningEvent> Recent(DateTimeOffset now)
    {
        long cutoff = now.UtcDateTime.AddDays(-14).Ticks;
        return Offers.Where(item => item.ShownUtcTicks >= cutoff).OrderByDescending(item => item.ShownUtcTicks).ToList();
    }

    internal bool CanOffer(DateTimeOffset now, ChatProactiveSettings settings)
    {
        long ticks = now.UtcDateTime.Ticks;
        long interval = TimeSpan.FromMinutes(settings.IntervalMinutes).Ticks;
        var recent = Recent(now);
        var last = recent.FirstOrDefault();
        if (last != null && ticks - last.ShownUtcTicks < interval) return false;
        if (!settings.GentlePacing) return true;
        if (LastInteractionUtcTicks > 0 && ticks - LastInteractionUtcTicks < interval) return false;
        if (last == null || LastInteractionUtcTicks >= last.ShownUtcTicks) return true;
        int skipped = recent.TakeWhile(item => item.ShownUtcTicks > LastInteractionUtcTicks && item.Outcome != "accepted").Count();
        if (skipped == 0) return true;
        int multiplier = 1 << Math.Min(3, skipped);
        long delay = TimeSpan.FromMinutes(Math.Min(720, settings.IntervalMinutes * multiplier)).Ticks;
        return ticks - Math.Max(last.ShownUtcTicks, last.OutcomeUtcTicks) >= delay;
    }

    internal bool RejectedRecently(string topic, DateTimeOffset now)
    {
        return Recent(now).Any(item => item.TopicId == topic && item.Outcome == "rejected" &&
            now.UtcDateTime.Ticks - item.OutcomeUtcTicks < TimeSpan.FromHours(24).Ticks);
    }

    internal bool SubjectRecent(string key, DateTimeOffset now)
    {
        return key != null && Recent(now).Any(item => item.SubjectKey == key &&
            now.UtcDateTime.Ticks - item.ShownUtcTicks < TimeSpan.FromHours(48).Ticks);
    }

    internal bool Repeats(string text, DateTimeOffset now)
    {
        string exact = ChatOpeningJournal.TextKey(text);
        var terms = new HashSet<string>(ChatOpeningJournal.TextTerms(text), StringComparer.Ordinal);
        foreach (var item in Recent(now).Where(item => now.UtcDateTime.Ticks - item.ShownUtcTicks < TimeSpan.FromHours(48).Ticks).Take(12))
        {
            if (item.TextKey == exact) return true;
            var previous = new HashSet<string>(item.TextTerms ?? new List<string>(), StringComparer.Ordinal);
            int intersection = terms.Count(previous.Contains);
            int union = terms.Count + previous.Count - intersection;
            if (intersection >= 4 && union > 0 && (double)intersection / union >= .7) return true;
        }
        return false;
    }
}

// Device-local timing and topic fingerprints only. No conversation text is written to this file.
internal sealed class ChatOpeningJournal
{
    internal const string FileName = "proactive-engagement.json";
    private readonly ChatStorage storage;

    internal ChatOpeningJournal(ChatStorage storage) { this.storage = storage; }

    internal ChatOpeningEngagement Load()
    {
        var state = storage.Read<ChatOpeningEngagement>(FileName, true) ?? new ChatOpeningEngagement();
        if (state.Offers == null || state.Offers.Count > 128 || state.LastInteractionUtcTicks < 0 ||
            state.Offers.Any(item => item == null || !ChatBackupArchive.IsId(item.Id) || item.ShownUtcTicks <= 0 ||
                item.OutcomeUtcTicks < 0 || item.Angle < 0 || item.Angle >= ChatOpeningPlanner.Angles.Length ||
                !ChatTopic.All.Any(topic => topic.Id == item.TopicId) || !ChatBackupArchive.IsId(item.TextKey) ||
                item.TextTerms == null || item.TextTerms.Count > 160 || item.TextTerms.Any(key => !ChatBackupArchive.IsId(key)) ||
                !new[] { "pending", "accepted", "later", "rejected", "ignored" }.Contains(item.Outcome)))
            throw new ChatException("主动搭话反馈记录无法读取。");
        return state;
    }

    internal string MarkShown(ChatOpeningPlan plan, string role, string conversation, string text, DateTimeOffset now, ChatProactiveSettings settings)
    {
        using (storage.OpenProactiveJournalLock())
        {
            var state = Load();
            if (!state.CanOffer(now, settings) || state.Repeats(text, now) ||
                state.SubjectRecent(plan.SubjectKey, now) || state.RejectedRecently(plan.Topic.Id, now)) return null;
            var entry = new ChatOpeningEvent { Id = Guid.NewGuid().ToString("N"), CharacterId = role, ConversationId = conversation,
                TopicId = plan.Topic.Id, SubjectKey = plan.SubjectKey, Angle = plan.Angle, ShownUtcTicks = now.UtcDateTime.Ticks,
                Outcome = "pending", TextKey = TextKey(text), TextTerms = TextTerms(text) };
            state.Offers.Add(entry);
            Save(state, now);
            return entry.Id;
        }
    }

    internal void Resolve(string id, string outcome, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(id)) return;
        using (storage.OpenProactiveJournalLock())
        {
            var state = Load();
            var entry = state.Offers.FirstOrDefault(item => item.Id == id);
            if (entry == null || entry.Outcome != "pending") return;
            entry.Outcome = outcome; entry.OutcomeUtcTicks = Math.Max(entry.ShownUtcTicks, now.UtcDateTime.Ticks);
            if (outcome == "accepted") state.LastInteractionUtcTicks = Math.Max(state.LastInteractionUtcTicks, entry.OutcomeUtcTicks);
            Save(state, now);
        }
    }

    internal void ObserveInteraction(DateTimeOffset now)
    {
        using (storage.OpenProactiveJournalLock())
        {
            var state = Load();
            state.LastInteractionUtcTicks = Math.Max(state.LastInteractionUtcTicks, now.UtcDateTime.Ticks);
            Save(state, now);
        }
    }

    private void Save(ChatOpeningEngagement state, DateTimeOffset now)
    {
        state.Offers = state.Recent(now).Take(128).OrderBy(item => item.ShownUtcTicks).ToList();
        storage.Write(FileName, ChatStorage.Json().Serialize(state));
    }

    internal static string TextKey(string text) { return ChatBackupArchive.DerivedId("opening-text\n" + Normalize(text)); }

    internal static List<string> TextTerms(string text)
    {
        string value = Normalize(text);
        var terms = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i + 3 <= value.Length; i++) terms.Add(ChatBackupArchive.DerivedId("opening-term\n" + value.Substring(i, 3)));
        return terms.ToList();
    }

    private static string Normalize(string text)
    {
        text = (text ?? "").ToLowerInvariant();
        try { text = text.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { }
        return new string(text.Where(char.IsLetterOrDigit).ToArray());
    }
}
