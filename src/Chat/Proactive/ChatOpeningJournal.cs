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
    public string DirectionId { get; set; }
    public long ShownUtcTicks { get; set; }
    public string Outcome { get; set; }
    public long OutcomeUtcTicks { get; set; }
    public string TextKey { get; set; }
    public List<string> TextTerms { get; set; }
    public int FollowUpFeedback { get; set; }
    public long FollowUpUtcTicks { get; set; }
}

internal sealed class ChatOpeningPreference
{
    public string CharacterId { get; set; }
    public string ConversationId { get; set; }
    public string TopicId { get; set; }
    public string Dimension { get; set; }
    public string Key { get; set; }
    public int Score { get; set; }
    public long UpdatedUtcTicks { get; set; }
}

internal sealed class ChatOpeningEngagement
{
    public long LastInteractionUtcTicks { get; set; }
    public List<ChatOpeningEvent> Offers { get; set; }
    public List<ChatOpeningPreference> Preferences { get; set; }
    public ChatOpeningEngagement() { Offers = new List<ChatOpeningEvent>(); Preferences = new List<ChatOpeningPreference>(); }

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

    internal bool DirectionRejectedRecently(string direction, string role, string conversation, DateTimeOffset now)
    {
        return Recent(now).Any(item => item.DirectionId == direction && item.CharacterId == role && item.ConversationId == conversation &&
            (item.Outcome == "direction-rejected" || item.FollowUpFeedback < 0) &&
            now.UtcDateTime.Ticks - Math.Max(item.OutcomeUtcTicks, item.FollowUpUtcTicks) < TimeSpan.FromHours(48).Ticks);
    }

    internal int PreferenceScore(string dimension, string key, string topic, string role, string conversation, DateTimeOffset now)
    {
        if (key == null || role == null) return 0;
        var matches = Preferences.Where(item => item.Dimension == dimension && item.Key == key && item.TopicId == topic &&
            item.CharacterId == role).ToList();
        var local = matches.FirstOrDefault(item => item.ConversationId == conversation);
        var others = matches.Where(item => item.ConversationId != conversation).ToList();
        return (local == null ? 0 : DecayedScore(local, now)) +
            (others.Count == 0 ? 0 : (int)Math.Round(others.Average(item => DecayedScore(item, now)) / 2.0));
    }

    internal static int DecayedScore(ChatOpeningPreference item, DateTimeOffset now)
    {
        double days = Math.Max(0, (now.UtcDateTime.Ticks - item.UpdatedUtcTicks) / (double)TimeSpan.TicksPerDay);
        return Math.Sign(item.Score) * Math.Max(0, Math.Abs(item.Score) - (int)(days / 30));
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
        if (state.Preferences == null) state.Preferences = new List<ChatOpeningPreference>();
        if (state.Offers == null || state.Offers.Count > 128 || state.LastInteractionUtcTicks < 0 ||
            state.Offers.Any(item => item == null || !ChatBackupArchive.IsId(item.Id) || item.ShownUtcTicks <= 0 ||
                item.OutcomeUtcTicks < 0 || item.Angle < 0 || item.Angle >= ChatOpeningPlanner.Angles.Length ||
                item.DirectionId != null && !ChatOpeningContent.IsDirection(item.DirectionId) || item.FollowUpFeedback < -1 || item.FollowUpFeedback > 1 ||
                !ChatTopic.All.Any(topic => topic.Id == item.TopicId) || !ChatBackupArchive.IsId(item.TextKey) ||
                item.TextTerms == null || item.TextTerms.Count > 160 || item.TextTerms.Any(key => !ChatBackupArchive.IsId(key)) ||
                !new[] { "pending", "accepted", "later", "rejected", "ignored", "direction-rejected" }.Contains(item.Outcome)) ||
            state.Preferences.Count > 512 || state.Preferences.Any(item => item == null || string.IsNullOrWhiteSpace(item.CharacterId) ||
                string.IsNullOrWhiteSpace(item.ConversationId) || !ChatTopic.All.Any(topic => topic.Id == item.TopicId) ||
                (item.Dimension == "direction" ? !ChatOpeningContent.IsDirection(item.Key) : item.Dimension != "subject" || !ChatBackupArchive.IsId(item.Key)) ||
                item.Score < -8 || item.Score > 8 || item.UpdatedUtcTicks <= 0))
            throw new ChatException("主动搭话反馈记录无法读取。");
        return state;
    }

    internal string MarkShown(ChatOpeningPlan plan, string role, string conversation, string text, DateTimeOffset now, ChatProactiveSettings settings)
    {
        using (storage.OpenProactiveJournalLock())
        {
            var state = Load();
            if (!state.CanOffer(now, settings) || state.Repeats(text, now) ||
                state.SubjectRecent(plan.SubjectKey, now) || state.RejectedRecently(plan.Topic.Id, now) ||
                plan.Direction != null && state.DirectionRejectedRecently(plan.Direction.Id, role, conversation, now)) return null;
            var entry = new ChatOpeningEvent { Id = Guid.NewGuid().ToString("N"), CharacterId = role, ConversationId = conversation,
                TopicId = plan.Topic.Id, SubjectKey = plan.SubjectKey, Angle = plan.Angle, DirectionId = plan.Direction == null ? null : plan.Direction.Id, ShownUtcTicks = now.UtcDateTime.Ticks,
                Outcome = "pending", TextKey = TextKey(text), TextTerms = TextTerms(text) };
            state.Offers.Add(entry);
            Save(state, now);
            return entry.Id;
        }
    }

    internal void Resolve(string id, string outcome, DateTimeOffset now, bool learn = true)
    {
        if (string.IsNullOrEmpty(id)) return;
        using (storage.OpenProactiveJournalLock())
        {
            var state = Load();
            var entry = state.Offers.FirstOrDefault(item => item.Id == id);
            if (entry == null || entry.Outcome != "pending") return;
            entry.Outcome = outcome; entry.OutcomeUtcTicks = Math.Max(entry.ShownUtcTicks, now.UtcDateTime.Ticks);
            if (outcome == "accepted") state.LastInteractionUtcTicks = Math.Max(state.LastInteractionUtcTicks, entry.OutcomeUtcTicks);
            if (learn)
            {
                if (outcome == "accepted") { Adjust(state, entry, "direction", entry.DirectionId, 1, now); Adjust(state, entry, "subject", entry.SubjectKey, 1, now); }
                else if (outcome == "direction-rejected") Adjust(state, entry, "direction", entry.DirectionId, -3, now);
                else if (outcome == "rejected") { Adjust(state, entry, "direction", entry.DirectionId, -2, now); Adjust(state, entry, "subject", entry.SubjectKey, -2, now); }
            }
            Save(state, now);
        }
    }

    internal void RecordFollowUp(string id, string role, string conversation, int feedback, DateTimeOffset now)
    {
        if (feedback != 1 && feedback != -1) return;
        using (storage.OpenProactiveJournalLock())
        {
            var state = Load();
            var entry = state.Offers.FirstOrDefault(item => item.Id == id && item.CharacterId == role && item.ConversationId == conversation);
            if (entry == null || entry.Outcome != "accepted" || entry.FollowUpFeedback != 0 ||
                now.UtcDateTime.Ticks - entry.OutcomeUtcTicks > TimeSpan.FromMinutes(30).Ticks || now.UtcDateTime.Ticks < entry.OutcomeUtcTicks) return;
            entry.FollowUpFeedback = feedback; entry.FollowUpUtcTicks = now.UtcDateTime.Ticks;
            Adjust(state, entry, "direction", entry.DirectionId, feedback * 2, now);
            Adjust(state, entry, "subject", entry.SubjectKey, feedback > 0 ? 2 : -1, now);
            Save(state, now);
        }
    }

    private static void Adjust(ChatOpeningEngagement state, ChatOpeningEvent entry, string dimension, string key, int delta, DateTimeOffset now)
    {
        if (key == null) return;
        var preference = state.Preferences.FirstOrDefault(item => item.CharacterId == entry.CharacterId && item.ConversationId == entry.ConversationId &&
            item.TopicId == entry.TopicId && item.Dimension == dimension && item.Key == key);
        if (preference == null)
        {
            preference = new ChatOpeningPreference { CharacterId = entry.CharacterId, ConversationId = entry.ConversationId, TopicId = entry.TopicId,
                Dimension = dimension, Key = key, UpdatedUtcTicks = now.UtcDateTime.Ticks };
            state.Preferences.Add(preference);
        }
        preference.Score = Math.Max(-8, Math.Min(8, ChatOpeningEngagement.DecayedScore(preference, now) + delta));
        preference.UpdatedUtcTicks = Math.Max(preference.UpdatedUtcTicks, now.UtcDateTime.Ticks);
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
        state.Preferences = state.Preferences.Where(item => now.UtcDateTime.Ticks - item.UpdatedUtcTicks < TimeSpan.FromDays(180).Ticks)
            .OrderByDescending(item => item.UpdatedUtcTicks).Take(512).ToList();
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
