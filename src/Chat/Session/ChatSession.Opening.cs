using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class ChatSession
{
    internal ChatTopicSelection FindTopicMaterial(ChatTopic topic)
    {
        if (topic == null) return null;
        try { return TopicLibrary.Select(topic, Settings.Endpoint(false).IsLoopback, Now); }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal async Task RefreshDueTopicFeedAsync(CancellationToken token)
    {
        try
        {
            string id = TopicLibrary.DueFeed(Now);
            if (id != null) using (var client = new ChatTopicFeedClient()) await TopicLibrary.RefreshFeedAsync(id, client, Now, token);
        }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (OperationCanceledException) { }
    }

    internal ChatTopic ChooseOpeningTopic(ChatProactiveSettings settings, string previous)
    {
        var plan = PlanOpening(settings, previous, false);
        return plan == null ? ChatTopic.Next(settings, previous) : plan.Topic;
    }

    internal ChatOpeningPlan PlanOpening(ChatProactiveSettings settings, string previous, bool automatic = true)
    {
        if (automatic && CurrentOptions.BlockOrdinaryOpenings) return null;
        try
        {
            var engagement = openingJournal.Load();
            var feedback = storage.Read<Dictionary<string, int>>("topic-feedback.json", true) ?? new Dictionary<string, int>();
            var recent = settings.UseRecentConversationForOpenings ? AuthorizedHistory().Where(turn => turn.IncludedInModelHistory && !turn.IsOpening)
                .Reverse().Take(2).Select(turn => LimitContext(turn.User)).ToList() : null;
            return ChatOpeningPlanner.Choose(settings, previous, engagement, Now, feedback,
                topic => PreviewKnowledge(ChatOpeningPlanner.SearchQuery(topic, settings), false), recent, automatic, Character.Id, CurrentConversation.Id);
        }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal bool CanOfferOpening()
    {
        if (CurrentOptions.BlockOrdinaryOpenings) return false;
        try { return openingJournal.Load().CanOffer(Now, Settings.Proactive); }
        catch (ChatException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal string RecordOpeningShown(ChatOpeningPlan plan, string text)
    {
        try { return openingJournal.MarkShown(plan, Character.Id, CurrentConversation.Id, text, Now, Settings.Proactive); }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal void RecordOpeningOutcome(string id, string outcome)
    {
        try { openingJournal.Resolve(id, outcome, Now, Settings.Proactive.PersonalizedOpenings); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void RecordOpeningFollowUp(string text, DateTimeOffset time)
    {
        if (!Settings.Proactive.PersonalizedOpenings || string.IsNullOrWhiteSpace(text)) return;
        var opener = history.AsEnumerable().Reverse().FirstOrDefault(turn => turn.IsOpening);
        DateTimeOffset shown;
        if (opener == null || string.IsNullOrEmpty(opener.ProactiveOfferId) ||
            !DateTimeOffset.TryParse(opener.TimeUtc, out shown) || time < shown || time - shown > TimeSpan.FromMinutes(30) ||
            history.Count - history.IndexOf(opener) > 3) return;
        string clean = ChatPersonalFact.Clean(text);
        bool negative = new[] { "这个话题没意思", "不想聊这个", "这个问法太简单", "问题太笼统", "换个角度", "换个话题", "别聊这个" }.Any(clean.Contains);
        bool substantive = clean.Length >= 4 && !new[] { "不知道", "不太清楚", "好的好的", "谢谢你", "哈哈哈哈", "算了吧", "明白了", "我知道了", "谢谢你的分享", "嗯嗯谢谢", "好的谢谢", "那好吧", "原来如此" }.Contains(clean) ||
            new[] { "为什么", "怎么说", "举个例子" }.Contains(clean);
        int feedback = negative ? -1 : substantive ? 1 : 0;
        if (feedback == 0) return;
        try { openingJournal.RecordFollowUp(opener.ProactiveOfferId, Character.Id, CurrentConversation.Id, feedback, time); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void ObserveOpeningInteraction(DateTimeOffset time)
    {
        if (!Settings.Proactive.Enabled || !Settings.Proactive.GentlePacing) return;
        try { openingJournal.ObserveInteraction(time); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal void RecordTopicFeedback(string topicId, bool accepted)
    {
        if (!Settings.Proactive.PersonalizedOpenings || string.IsNullOrEmpty(topicId)) return;
        try
        {
            var feedback = storage.Read<Dictionary<string, int>>("topic-feedback.json", true) ?? new Dictionary<string, int>();
            int count;
            feedback.TryGetValue(topicId, out count);
            feedback[topicId] = Math.Min(5, Math.Max(-5, count + (accepted ? 1 : -2)));
            storage.Write("topic-feedback.json", ChatStorage.Json().Serialize(feedback));
        }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private IList<string> RecentOpeningContext(IList<ChatTurn> authorized, ICollection<string> publicKeys, ICollection<string> profileKeys, ChatOpeningPlan plan = null)
    {
        var recent = authorized.Where(turn => turn.IncludedInModelHistory && !turn.IsOpening).Reverse().Take(2).Reverse().ToList();
        if (plan != null)
            recent = recent.Where(turn => ChatOpeningPlanner.Relevant(plan, turn.User, focused: true) ||
                ChatOpeningPlanner.Relevant(plan, turn.Assistant, focused: true)).ToList();
        foreach (var turn in recent.Where(turn => turn.PublicMemoryKeys != null))
            foreach (string key in turn.PublicMemoryKeys) publicKeys.Add(key);
        foreach (var turn in recent.Where(turn => turn.ProfileMemoryKeys != null))
            foreach (string key in turn.ProfileMemoryKeys) profileKeys.Add(key);
        return recent.Select(turn => "用户：" + LimitContext(turn.User) + "\n角色：" + LimitContext(turn.Assistant)).ToList();
    }

    private static string LimitContext(string value)
    {
        value = value ?? "";
        return value.Length > 250 ? value.Substring(0, 250) : value;
    }

    internal void RecordChatActivity(DateTimeOffset time)
    {
        if (!Settings.Proactive.AdaptiveTiming) return;
        try
        {
            sharedStorage.ObserveChatActivity(time.ToLocalTime());
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ChatException) { }
    }

    internal int AdaptiveOpeningDelay()
    {
        if (!Settings.Proactive.AdaptiveTiming) return 0;
        try { return (sharedStorage.Read<ChatActivityHabit>("chat-activity.json", true) ?? new ChatActivityHabit()).SuggestedDelay(Now.ToLocalTime()); }
        catch (ChatException) { return 0; }
    }

    private ChatTopicReference ActiveTopicMaterial(ChatSettings settings)
    {
        if (settings.HistoryRounds == 0 || history.Count == 0) return null;
        var reference = history[history.Count - 1].TopicMaterial;
        if (reference == null) return null;
        try { return TopicLibrary.CanContinue(reference, settings.Endpoint(false).IsLoopback) ? reference : null; }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private void NoteTopicUsed(ChatTopicSelection material)
    {
        if (material == null) return;
        try { TopicLibrary.MarkUsed(material, Now); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal async Task<string> GenerateOpeningAsync(ChatTopic topic, CancellationToken cancellation, ReminderChatHint hint = null,
        ChatTopicSelection material = null, ChatOpeningPlan plan = null)
    {
        ChatSettings settings = ConversationSettings();
        if (disposed || Busy || BackupBusy || !settings.Proactive.Enabled || cancellation.IsCancellationRequested) return null;
        if (hint == null ? topic == null || !settings.Proactive.Includes(topic.Id) || !CanOfferOpening() :
            CurrentOptions.BlockReminderOpenings || !settings.AllowsReminder(hint) || !settings.ReminderModelGreetings || !hint.AllowModel) return null;
        string conversation = CurrentConversation.Id;
        int connectionVersion = ModelConnectionVersion;
        try
        {
            if (hint == null && plan == null)
            {
                var single = settings.Proactive.Snapshot(); single.Topics = new[] { topic.Id };
                plan = PlanOpening(single, null, false);
                if (plan == null) return null;
            }
            settings.Validate(true);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(settings.ActiveTimeout));
                var knowledge = hint == null && settings.Proactive.PersonalizedOpenings ? PreviewKnowledge(plan.Query, false) : null;
                var profileLines = knowledge == null ? new List<ChatProfileMemoryLine>() : knowledge.SelectedProfile.Where(line =>
                    line.Field == "PreferredName" || line.Field == "Communication" || ChatOpeningPlanner.Relevant(plan, line.Text, line.Field, true))
                    .OrderByDescending(line => line.Field == "PreferredName" || line.Field == "Communication").Take(5).ToList();
                var profile = knowledge == null ? null : ChatProfileMemory.BuildProfile(profileLines);
                var publicKeys = new HashSet<string>(StringComparer.Ordinal);
                var profileKeys = new HashSet<string>(profileLines.Select(line => line.Key), StringComparer.Ordinal);
                var selected = knowledge == null ? new List<ChatMemoryNote>() : knowledge.Memory.SelectedNotes
                    .Where(note => note.Text.Length <= 240 && ChatOpeningPlanner.Relevant(plan, note.Text, focused: true)).Take(3).ToList();
                var memories = selected.Where(note => note.PublicMemoryKey == null).Select(note => note.Text).ToList();
                var publicNotes = selected.Where(note => note.PublicMemoryKey != null).ToList();
                if (publicNotes != null) foreach (var note in publicNotes) publicKeys.Add(note.PublicMemoryKey);
                var recent = hint == null && settings.Proactive.UseRecentConversationForOpenings ? RecentOpeningContext(knowledge == null ? AuthorizedHistory() : knowledge.AuthorizedHistory, publicKeys, profileKeys, plan) : null;
                if (hint == null && !string.IsNullOrWhiteSpace(plan.Subject))
                {
                    var authorized = profileLines.Select(line => line.Text).Concat(knowledge == null ? Enumerable.Empty<string>() :
                        knowledge.Memory.SelectedNotes.Select(note => note.Text));
                    if (settings.Proactive.UseRecentConversationForOpenings)
                        authorized = authorized.Concat((knowledge == null ? AuthorizedHistory() : knowledge.AuthorizedHistory)
                            .Where(turn => turn.IncludedInModelHistory && !turn.IsOpening).Reverse().Take(2).Select(turn => LimitContext(turn.User)));
                    // Recheck the selected seed against the current permissions. Revocation between planning and request costs no tokens.
                    if (!authorized.Any(value => value.IndexOf(plan.Subject, StringComparison.OrdinalIgnoreCase) >= 0)) return null;
                }
                var messages = hint == null ? ChatContext.BuildOpening(settings, topic, Character.IdentityPrompt, material, profile, memories, recent,
                    publicNotes.Select(note => note.Text).ToList(), plan) :
                    ChatContext.BuildReminderOpening(settings, hint, Character.IdentityPrompt);
                if (timeout.IsCancellationRequested || hint == null && !CanOfferOpening() ||
                    !sharedStorage.TryReserveProactiveRequest(topic, Now.ToLocalTime(), hint)) return null;
                var text = await WaitForReply(model.ReplyAsync(settings, messages, timeout.Token), timeout.Token);
                text = (text ?? "").Trim();
                if (timeout.IsCancellationRequested || CurrentConversation.Id != conversation || connectionVersion != ModelConnectionVersion ||
                    text.Length == 0 || text.Length > (hint == null ? 80 : 160)) return null;
                if (hint == null)
                {
                    if (!Settings.Proactive.Enabled || CurrentOptions.BlockOrdinaryOpenings ||
                        settings.Proactive.PersonalizedOpenings && !Settings.Proactive.PersonalizedOpenings ||
                        settings.Proactive.UseRecentConversationForOpenings && !Settings.Proactive.UseRecentConversationForOpenings ||
                        openingJournal.Load().Repeats(text, Now)) return null;
                    string improved = ChatOpeningContent.Improve(text, plan);
                    if (improved != text && openingJournal.Load().Repeats(improved, Now)) return null;
                    text = improved;
                    if (publicKeys.Count > 0 || profileKeys.Count > 0 || selected.Any(note => note.PublicMemoryKey == null))
                    {
                        var current = PreviewKnowledge(plan.Query, false);
                        if (publicKeys.Any(key => !current.AllowedPublicKeys.Contains(key)) ||
                            profileKeys.Any(key => !current.AuthorizedProfile.Any(line => line.Key == key)) ||
                            selected.Any(note => note.PublicMemoryKey == null && !Memory.Notes.Any(item => item.Id == note.Id &&
                                item.Text == note.Text && item.IsEnabled(conversation) && !Memory.IsSuspended(item, conversation)))) return null;
                    }
                }
                publicOpeningText = text; publicOpeningConversation = conversation;
                publicOpeningKeys = publicKeys.Count == 0 ? null : publicKeys.OrderBy(key => key).ToList();
                profileOpeningKeys = profileKeys.Count == 0 ? null : profileKeys.OrderBy(key => key).ToList();
                NoteTopicUsed(material);
                return text;
            }
        }
        catch (OperationCanceledException) { return null; }
        catch (ChatException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal void AcceptOpening(string text, bool localOnly = false, ChatTopicReference material = null, string offerId = null)
    {
        if (disposed || Busy || string.IsNullOrWhiteSpace(text)) return;
        SaveTurn(new ChatTurn { User = "", Assistant = text, IsOpening = true, LocalOnlyOpening = localOnly, TopicMaterial = material, ProactiveOfferId = offerId,
            TimeUtc = Now.ToUniversalTime().ToString("o"), PublicMemoryKeys = publicOpeningText == text && publicOpeningConversation == CurrentConversation.Id ? publicOpeningKeys : null,
            ProfileMemoryKeys = publicOpeningText == text && publicOpeningConversation == CurrentConversation.Id ? profileOpeningKeys : null });
        publicOpeningText = publicOpeningConversation = null; publicOpeningKeys = profileOpeningKeys = null;
        Reply = Error = ErrorSummary = LastInput = "";
        ReplyStickerId = LastInputStickerId = null;
        State = ChatState.Ready;
        Notify();
    }
}
