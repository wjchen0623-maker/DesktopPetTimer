using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class ChatMemoryNote
{
    public string Id { get; set; }
    public string Text { get; set; }
    public List<string> ConversationIds { get; set; }
    public bool RetrieveWhenRelevant { get; set; }
    public bool Automatic { get; set; }
    public string SourceConversationId { get; set; }
    public string SourceTurnId { get; set; }
    public string SourceEvidence { get; set; }
    public string SourceObservedUtc { get; set; }
    public Dictionary<string, string> ReplacedBy { get; set; }
    public Dictionary<string, string> ScopeObservedUtc { get; set; }
    public Dictionary<string, string> ScopeSourceTurns { get; set; }
    public int? ImportanceOverride { get; set; }
    public Dictionary<string, ChatMemoryArchive> OrganizedScopes { get; set; }
    public List<string> OrganizationProtectedScopes { get; set; }
    internal string PublicMemoryKey { get; set; }

    internal bool IsEnabled(string conversationId)
    {
        return ConversationIds != null && ConversationIds.Contains(conversationId, StringComparer.OrdinalIgnoreCase);
    }

    internal bool IsRetiredEverywhere { get { return ReplacedBy != null && ReplacedBy.Count > 0 && (ConversationIds == null || ConversationIds.Count == 0); } }

    internal ChatMemoryArchive ArchiveIn(string conversationId)
    {
        ChatMemoryArchive archive;
        return OrganizedScopes != null && OrganizedScopes.TryGetValue(conversationId, out archive) ? archive : null;
    }

    internal ChatMemoryNote Copy()
    {
        var copy = (ChatMemoryNote)MemberwiseClone();
        copy.ConversationIds = new List<string>(ConversationIds ?? new List<string>());
        copy.ReplacedBy = new Dictionary<string, string>(ReplacedBy ?? new Dictionary<string, string>());
        copy.ScopeObservedUtc = new Dictionary<string, string>(ScopeObservedUtc ?? new Dictionary<string, string>());
        copy.ScopeSourceTurns = new Dictionary<string, string>(ScopeSourceTurns ?? new Dictionary<string, string>());
        copy.OrganizedScopes = new Dictionary<string, ChatMemoryArchive>(OrganizedScopes ?? new Dictionary<string, ChatMemoryArchive>());
        copy.OrganizationProtectedScopes = new List<string>(OrganizationProtectedScopes ?? new List<string>());
        return copy;
    }

    internal string ObservedIn(string conversationId)
    {
        string value;
        return ScopeObservedUtc != null && ScopeObservedUtc.TryGetValue(conversationId, out value) ? value : SourceObservedUtc;
    }

    internal string TurnIn(string conversationId)
    {
        string value;
        return ScopeSourceTurns != null && ScopeSourceTurns.TryGetValue(conversationId, out value) ? value : SourceConversationId == conversationId ? SourceTurnId : null;
    }

    internal void Observe(string conversationId, string observed, string turnId)
    {
        if (ScopeObservedUtc == null) ScopeObservedUtc = new Dictionary<string, string>();
        if (ScopeSourceTurns == null) ScopeSourceTurns = new Dictionary<string, string>();
        ScopeObservedUtc[conversationId] = string.IsNullOrWhiteSpace(observed) ? ObservedIn(conversationId) : observed;
        ScopeSourceTurns[conversationId] = turnId;
    }
}

internal sealed class ChatMemoryCandidate
{
    public string Id { get; set; }
    public string Text { get; set; }
    public string ConversationId { get; set; }
    public string TurnId { get; set; }
    public string Evidence { get; set; }
    public string ObservedUtc { get; set; }
    public List<ChatRevisionTarget> RevisionTargets { get; set; }
    public bool Resolved { get; set; }
}

internal sealed class ChatMemoryLibrary
{
    internal const int TextLimit = 400;
    internal const int ContextBudget = 1800;
    private readonly ChatStorage storage;
    private ChatMemorySearch search;
    private IList<ChatMemoryNote> indexedNotes;
    private IList<ChatMemoryNote> indexedPublic;
    internal IList<ChatMemoryNote> Notes { get; private set; }
    internal IList<ChatMemoryCandidate> Candidates { get; private set; }

    internal ChatMemoryLibrary(ChatStorage storage)
    {
        this.storage = storage;
        Notes = storage.LoadMemory().AsReadOnly();
        Candidates = storage.LoadMemoryCandidates().AsReadOnly();
    }

    internal void Add(string text, string conversationId = null)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || text.Length > TextLimit)
            throw new ChatException("请填写一条记忆，最多 " + TextLimit + " 字。");
        var ids = new List<string>();
        if (conversationId != null) ids.Add(conversationId);
        var updated = new List<ChatMemoryNote>(Notes)
        {
            new ChatMemoryNote { Id = Guid.NewGuid().ToString("N"), Text = text, ConversationIds = ids, SourceObservedUtc = DateTimeOffset.UtcNow.ToString("o") }
        };
        if (conversationId != null) ValidateBudget(updated, conversationId);
        Save(updated);
    }

    internal void SetEnabled(string noteId, string conversationId, bool enabled)
    {
        var updated = new List<ChatMemoryNote>(Notes);
        int index = updated.FindIndex(item => item.Id == noteId);
        if (index < 0) throw new ChatException("找不到这条记忆。");
        var note = updated[index];
        if (note.IsEnabled(conversationId) == enabled) return;
        if (enabled && note.ReplacedBy != null && note.ReplacedBy.ContainsKey(conversationId)) throw new ChatException("这是已更正的旧版本，请使用「恢复旧版」。");
        if (enabled && note.ArchiveIn(conversationId) != null) throw new ChatException("该记忆已整理归档，请使用「恢复归档」。");
        var copy = note.Copy();
        if (enabled)
        {
            copy.ConversationIds.Add(conversationId); copy.Observe(conversationId, DateTimeOffset.UtcNow.ToString("o"), null);
            if (!copy.OrganizationProtectedScopes.Contains(conversationId, StringComparer.OrdinalIgnoreCase)) copy.OrganizationProtectedScopes.Add(conversationId);
        }
        else copy.ConversationIds.RemoveAll(id => string.Equals(id, conversationId, StringComparison.OrdinalIgnoreCase));
        updated[index] = copy;
        if (enabled) ValidateBudget(updated, conversationId);
        Save(updated);
    }

    internal void Remove(string noteId)
    {
        Save(Notes.Where(note => note.Id != noteId).ToList());
    }

    internal ChatMemoryOrganization PreviewOrganization(string conversationId, DateTimeOffset now)
    {
        var targets = PendingTargets(conversationId);
        return ChatMemoryQuality.Plan(Notes, conversationId, now, note => targets[note.Id].Any(target => target.Matches(note.Id, note.Text, note.ObservedIn(conversationId))));
    }

    internal ChatMemoryOrganization Organize(string conversationId, DateTimeOffset now)
    {
        var plan = PreviewOrganization(conversationId, now);
        if (plan.Items.Count == 0) return plan;
        var proposals = plan.Items.ToDictionary(item => item.Note.Id);
        Save(Notes.Select(note => proposals.ContainsKey(note.Id) ? Archive(note, conversationId, now, proposals[note.Id].Reason, proposals[note.Id].DuplicateOf) : note).ToList());
        return plan;
    }

    internal void ArchiveMemory(string noteId, string conversationId, DateTimeOffset now)
    {
        var note = Notes.FirstOrDefault(item => item.Id == noteId);
        if (note == null || !note.IsEnabled(conversationId) || IsSuspended(note, conversationId))
            throw new ChatException("当前记忆不可归档，请先处理待更正资料。");
        Save(Notes.Select(item => item == note ? Archive(note, conversationId, now, "用户手动归档", null) : item).ToList());
    }

    private static ChatMemoryNote Archive(ChatMemoryNote note, string conversationId, DateTimeOffset now, string reason, string duplicateOf)
    {
        var copy = note.Copy();
        copy.ConversationIds.RemoveAll(id => string.Equals(id, conversationId, StringComparison.OrdinalIgnoreCase));
        copy.OrganizedScopes[conversationId] = new ChatMemoryArchive { ArchivedUtc = now.ToUniversalTime().ToString("o"), Reason = reason, DuplicateOf = duplicateOf };
        return copy;
    }

    internal void RestoreOrganized(string noteId, string conversationId, DateTimeOffset now)
    {
        var note = Notes.FirstOrDefault(item => item.Id == noteId);
        if (note == null || note.ArchiveIn(conversationId) == null) throw new ChatException("找不到归档记忆。");
        var fact = ChatPersonalFact.ParseStored(note.Text);
        if (Notes.Any(item => item.IsEnabled(conversationId) && (ActiveRevisionReplaces(item, fact) ||
            ChatPersonalFact.Conflicts(fact, ChatPersonalFact.ParseStored(item.Text)))) ||
            Candidates.Any(item => !item.Resolved && item.ConversationId == conversationId &&
                (CandidateReplaces(item, fact) || ChatPersonalFact.Conflicts(fact, CandidateFact(item)))))
            throw new ChatException("归档内容与本会话当前记忆冲突，请先核对当前状态。");
        var copy = note.Copy(); copy.OrganizedScopes.Remove(conversationId);
        if (!copy.IsEnabled(conversationId)) copy.ConversationIds.Add(conversationId);
        if (!copy.OrganizationProtectedScopes.Contains(conversationId, StringComparer.OrdinalIgnoreCase)) copy.OrganizationProtectedScopes.Add(conversationId);
        copy.Observe(conversationId, now.ToUniversalTime().ToString("o"), null);
        var updated = Notes.Select(item => item == note ? copy : item).ToList();
        ValidateBudget(updated, conversationId);
        Save(updated);
    }

    internal void Update(string noteId, string text)
    {
        Update(noteId, text, null, false);
    }

    internal void Update(string noteId, string text, int? importance, bool changeImportance = true)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 || text.Length > TextLimit) throw new ChatException("请填写有效的记忆内容。");
        var updated = new List<ChatMemoryNote>(Notes);
        int index = updated.FindIndex(note => note.Id == noteId);
        if (index < 0) throw new ChatException("找不到这条记忆。");
        var previous = updated[index];
        if (importance.HasValue && (importance < ChatMemoryQuality.Low || importance > ChatMemoryQuality.Important)) throw new ChatException("请选择有效的重要程度。");
        var copy = previous.Copy();
        if (text != previous.Text || !changeImportance)
        {
            copy.Text = text; copy.Automatic = false; copy.SourceObservedUtc = DateTimeOffset.UtcNow.ToString("o");
            foreach (string conversation in copy.ConversationIds) copy.Observe(conversation, copy.SourceObservedUtc, null);
        }
        if (changeImportance) copy.ImportanceOverride = importance;
        updated[index] = copy;
        foreach (string conversation in previous.ConversationIds ?? new List<string>()) ValidateBudget(updated, conversation);
        Save(updated);
    }

    internal int ImportConfirmed(IEnumerable<ChatMemoryNote> incoming)
    {
        var updated = new List<ChatMemoryNote>(Notes);
        foreach (var note in incoming)
        {
            if (updated.Any(existing => existing.Text == note.Text)) continue;
            string id = note.Id;
            if (updated.Any(existing => existing.Id == id)) id = ChatBackupArchive.DerivedId("memory\n" + note.Id + "\n" + note.Text);
            if (updated.Any(existing => existing.Id == id)) continue;
            updated.Add(new ChatMemoryNote { Id = id, Text = note.Text, RetrieveWhenRelevant = note.RetrieveWhenRelevant, ConversationIds = new List<string>() });
        }
        int count = updated.Count - Notes.Count;
        if (count != 0) Save(updated);
        return count;
    }

    internal IList<string> ForConversation(string conversationId) { return ForConversation(Notes, conversationId); }

    internal int Inherit(string source, string target)
    {
        if (source == target) return 0;
        var eligible = Notes.Where(note => note.IsEnabled(source) && !IsSuspended(note, source) &&
            note.ArchiveIn(source) == null && ReplacedBy(note, source) == null).ToList();
        var selected = new HashSet<ChatMemoryNote>(eligible.Where(note => !note.IsEnabled(target) && note.ArchiveIn(target) == null && ReplacedBy(note, target) == null));
        if (selected.Count == 0) return 0;
        var updated = Notes.Select(note =>
        {
            if (!selected.Contains(note)) return note;
            var copy = note.Copy();
            copy.ConversationIds.Add(target);
            copy.Observe(target, note.ObservedIn(source), null);
            copy.OrganizationProtectedScopes.Add(target);
            return copy;
        }).ToList();
        ValidateBudget(updated, target);
        Save(updated);
        return selected.Count;
    }

    internal IList<string> ForRequest(string conversationId, string query, bool allowBroadRecall = true,
        int level = ChatMemorySearch.Balanced, IEnumerable<string> recent = null)
    {
        return RetrieveForRequest(conversationId, query, allowBroadRecall, level, recent).Items;
    }

    internal ChatMemoryRetrieval RetrieveForRequest(string conversationId, string query, bool allowBroadRecall = true,
        int level = ChatMemorySearch.Balanced, IEnumerable<string> recent = null, IList<ChatMemoryNote> publicNotes = null)
    {
        if (!ReferenceEquals(indexedNotes, Notes) || !ReferenceEquals(indexedPublic, publicNotes))
        {
            search = new ChatMemorySearch(publicNotes == null ? Notes : Notes.Concat(publicNotes).ToList());
            indexedNotes = Notes;
            indexedPublic = publicNotes;
        }
        var changes = allowBroadRecall ? ChatFactRevision.StatedFacts(query) : new List<ChatFactRevision>();
        var targets = PendingTargets(conversationId);
        var allowed = Notes.Where(note => note.IsEnabled(conversationId) &&
            !targets[note.Id].Any(target => target.Matches(note.Id, note.Text, note.ObservedIn(conversationId))) &&
            !changes.Any(change => change.Replaces(ChatPersonalFact.ParseStored(note.Text)))).ToList();
        if (publicNotes != null && publicNotes.Count > 0)
        {
            var localFacts = allowed.Select(note => new { Note = note, Fact = ScopedFact(note.Text) }).ToList();
            var pendingChanges = Candidates.Where(candidate => !candidate.Resolved && candidate.ConversationId == conversationId)
                .Select(candidate => ChatFactRevision.Parse(candidate.Evidence) ?? ChatFactRevision.DirectConflict(candidate.Evidence)).Where(change => change != null).ToList();
            var localTexts = new HashSet<string>(allowed.Select(note => ChatPersonalFact.Clean(note.Text)), StringComparer.OrdinalIgnoreCase);
            allowed.AddRange(publicNotes.Where(note =>
            {
                if (localTexts.Contains(ChatPersonalFact.Clean(note.Text))) return false;
                var fact = ScopedFact(note.Text);
                return !changes.Any(change => change.Replaces(fact)) && !pendingChanges.Any(change => change.Replaces(fact)) &&
                    !localFacts.Any(local => ChatPersonalFact.Equivalent(local.Fact, fact) || ChatPersonalFact.Conflicts(local.Fact, fact) || ActiveRevisionReplaces(local.Note, fact));
            }));
        }
        bool broadRecall = allowBroadRecall && IsPersonalRecall(query);
        return search.Retrieve(allowed, conversationId, query, broadRecall, allowBroadRecall ? recent : null, level);
    }

    internal static ChatPersonalFact ScopedFact(string text)
    {
        return ChatPersonalFact.ParseStored(text) ?? (text.Contains("代号是") || text.Contains("编号是") ? ChatPersonalFact.Parse("请记住，" + text) : null);
    }

    internal bool IsSuspended(ChatMemoryNote note, string conversationId)
    {
        return Candidates.Any(candidate => !candidate.Resolved && candidate.ConversationId == conversationId && candidate.RevisionTargets != null &&
            candidate.RevisionTargets.Any(target => target.Matches(note.Id, note.Text, note.ObservedIn(conversationId))));
    }

    private ILookup<string, ChatRevisionTarget> PendingTargets(string conversationId)
    {
        return Candidates.Where(candidate => !candidate.Resolved && candidate.ConversationId == conversationId && candidate.RevisionTargets != null)
            .SelectMany(candidate => candidate.RevisionTargets).Where(target => target != null && target.Id != null).ToLookup(target => target.Id);
    }

    internal bool ConflictsWithMessage(string conversationId, string message)
    {
        var facts = ChatFactRevision.StatedFacts(message);
        return facts.Any(fact => Notes.Any(note => note.IsEnabled(conversationId) && fact.Replaces(ChatPersonalFact.ParseStored(note.Text))));
    }

    internal bool HasPendingRevision(string conversationId, string turnId)
    {
        return Candidates.Any(candidate => !candidate.Resolved && candidate.ConversationId == conversationId && candidate.TurnId == turnId &&
            candidate.RevisionTargets != null && candidate.RevisionTargets.Count > 0);
    }

    internal string ReplacedBy(ChatMemoryNote note, string conversationId)
    {
        string id;
        return note.ReplacedBy != null && note.ReplacedBy.TryGetValue(conversationId, out id) ? id : null;
    }

    internal void RestoreVersion(string noteId, string conversationId)
    {
        var source = Notes.SingleOrDefault(note => note.Id == noteId);
        if (source == null || ReplacedBy(source, conversationId) == null) throw new ChatException("找不到可恢复的旧版本。");
        var updated = new List<ChatMemoryNote>(Notes);
        var chain = new HashSet<string>();
        var nextId = ReplacedBy(source, conversationId);
        while (nextId != null && chain.Add(nextId))
        {
            var next = updated.FirstOrDefault(note => note.Id == nextId);
            if (next == null) break;
            if (next.IsEnabled(conversationId))
            {
                updated[updated.IndexOf(next)] = Retire(next, conversationId, noteId);
                break;
            }
            nextId = ReplacedBy(next, conversationId);
        }
        var restored = source.Copy(); restored.ReplacedBy.Remove(conversationId);
        if (!restored.IsEnabled(conversationId)) restored.ConversationIds.Add(conversationId);
        restored.Observe(conversationId, DateTimeOffset.UtcNow.ToString("o"), null);
        updated[updated.IndexOf(source)] = restored;
        ValidateBudget(updated, conversationId);
        Save(updated);
    }

    private static bool IsPersonalRecall(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return false;
        if (query.Contains("我"))
        {
            bool recall = new[] { "记得", "记不记得", "记没记", "回忆", "想起", "了解", "知道", "印象", "说过", "提过", "告诉过" }.Any(query.Contains);
            bool personal = new[] { "喜好", "偏好", "兴趣", "爱好", "习惯", "个人", "关于我", "对我的", "我的信息", "我的事情", "我以前", "我之前", "我曾经", "我说过", "我提过", "我告诉", "我跟你", "我喜欢", "我不喜欢", "我叫什么", "我是谁", "我的昵称", "我的称呼", "我的研究方向", "我的科研方向", "我的背景", "我的长期目标", "我们聊过", "记得我吗", "记不记得我" }.Any(query.Contains);
            return recall && personal || new[] { "我喜欢什么", "我的喜好是什么", "我有什么爱好", "我有哪些偏好", "我的习惯是什么", "我叫什么名字" }.Any(query.Contains);
        }
        string english = query.ToLowerInvariant();
        return new[] { "remember", "recall", "know", "learned" }.Any(english.Contains) &&
            new[] { "about me", "my preferences", "my interests", "my hobbies", "my habits", "i told you" }.Any(english.Contains);
    }

    internal void AddAnalysisCandidates(string conversationId, ChatMemoryAnalysisBatch batch, ChatMemoryAnalysisReply result)
    {
        var correctionTurns = batch.Turns.Where(turn => ChatFactRevision.FromMessage(turn.User).Count > 0).ToList();
        if (correctionTurns.Count > 0) CollectCandidates(conversationId, correctionTurns);
        var updated = new List<ChatMemoryCandidate>(Candidates);
        foreach (var item in result.Candidates)
        {
            string text = item.Text.Trim();
            var turn = batch.Turns[batch.Keys.IndexOf(item.Key)];
            if (!string.IsNullOrWhiteSpace(item.Evidence) && ((turn.User ?? "").IndexOf(item.Evidence, StringComparison.Ordinal) < 0 || item.Evidence.Length > TextLimit)) continue;
            if (ChatFactRevision.FromMessage(turn.User).Any(change => change.Replaces(ChatPersonalFact.ParseStored(text)))) continue;
            string evidence = string.IsNullOrWhiteSpace(item.Evidence) ? null : item.Evidence.Trim();
            var revision = ChatFactRevision.Parse(evidence);
            if (revision != null && ChatPersonalFact.Sentences(turn.User).Any(sentence => ChatPersonalFact.Clean(sentence) == ChatPersonalFact.Clean(evidence))) continue;
            if (!ChatMemoryQuality.ShouldSuggestSemantic(text, evidence)) continue;
            var proposedFact = ChatPersonalFact.Parse(evidence) ?? ChatPersonalFact.ParseStored(text);
            if (updated.Any(candidate => candidate.ConversationId == conversationId && (candidate.Text == text ||
                ChatPersonalFact.Equivalent(proposedFact, CandidateFact(candidate)) ||
                evidence != null && candidate.TurnId == (turn.Id ?? item.Key) && ChatPersonalFact.SameEvidence(candidate.Evidence, evidence))) ||
                Notes.Any(note => note.IsEnabled(conversationId) && (note.Text == text || ChatPersonalFact.Equivalent(proposedFact, ChatPersonalFact.ParseStored(note.Text))))) continue;
            updated.Add(new ChatMemoryCandidate { Id = Guid.NewGuid().ToString("N"), Text = text, ConversationId = conversationId,
                TurnId = turn.Id ?? item.Key, Evidence = evidence, ObservedUtc = ChatFactRevision.Observed(turn) });
        }
        if (updated.Count != Candidates.Count) SaveCandidates(updated);
    }

    // Initial local extractor. Only explicit first-person preferences or requests to remember become candidates.
    internal void CollectCandidates(string conversationId, IEnumerable<ChatTurn> turns, bool autoSave = false, bool live = false)
    {
        var records = turns.ToList();
        var order = ChatFactRevision.HistoryOrder(records);
        var updated = new List<ChatMemoryCandidate>(Candidates);
        var direct = new List<ChatMemoryCandidate>();
        var observedNotes = new List<ChatMemoryNote>(Notes);
        bool evidenceChanged = false;
        foreach (var turn in records)
        {
            if (turn == null || !turn.IncludedInModelHistory || turn.IsOpening || string.IsNullOrWhiteSpace(turn.User)) continue;
            foreach (string sentence in ChatPersonalFact.Sentences(turn.User))
            {
                var revision = ChatFactRevision.Parse(sentence);
                string text = revision == null ? ChatPersonalFact.Clean(sentence) : revision.Current.Evidence;
                if (text.Length == 0 || text.Length > TextLimit || !ChatPersonalFact.PotentialMemory(text)) continue;
                var fact = revision == null ? ChatPersonalFact.Parse(sentence) : revision.Current;
                var active = observedNotes.FirstOrDefault(note => note.IsEnabled(conversationId) && fact != null && ChatPersonalFact.Equivalent(fact, ChatPersonalFact.ParseStored(note.Text)));
                if (autoSave && revision == null && active != null && ChatFactRevision.Newer(ChatFactRevision.Observed(turn), active.ObservedIn(conversationId), live,
                    turn.Id, active.TurnIn(conversationId), active.TurnIn(conversationId) != null, order))
                {
                    var reaffirmed = active.Copy(); reaffirmed.Observe(conversationId, ChatFactRevision.Observed(turn), turn.Id);
                    observedNotes[observedNotes.IndexOf(active)] = reaffirmed;
                }
                var candidate = updated.FirstOrDefault(item => item.ConversationId == conversationId && (revision == null ?
                    (item.Text == text || ChatPersonalFact.Equivalent(fact, CandidateFact(item))) : item.TurnId == turn.Id && ChatPersonalFact.SameEvidence(item.Evidence, sentence)));
                if (candidate == null && (revision != null || !Notes.Any(note => note.IsEnabled(conversationId) && (note.Text == text || ChatPersonalFact.Equivalent(fact, ChatPersonalFact.ParseStored(note.Text))))))
                {
                    candidate = new ChatMemoryCandidate { Id = Guid.NewGuid().ToString("N"), Text = text, ConversationId = conversationId,
                        TurnId = turn.Id, Evidence = sentence, ObservedUtc = ChatFactRevision.Observed(turn) };
                    var stated = revision ?? ChatFactRevision.DirectConflict(sentence);
                    if (stated != null) candidate.RevisionTargets = observedNotes.Where(note => note.IsEnabled(conversationId) && stated.Replaces(ChatPersonalFact.ParseStored(note.Text)) &&
                        ChatFactRevision.Newer(candidate.ObservedUtc, note.ObservedIn(conversationId), live, candidate.TurnId, note.TurnIn(conversationId), note.TurnIn(conversationId) != null, order))
                        .Select(note => new ChatRevisionTarget { Id = note.Id, Text = note.Text, ObservedUtc = note.ObservedIn(conversationId) }).ToList();
                    updated.Add(candidate);
                }
                if (candidate != null && !candidate.Resolved && candidate.TurnId == turn.Id && fact != null)
                {
                    if (string.IsNullOrWhiteSpace(candidate.Evidence))
                    {
                        var replacement = new ChatMemoryCandidate { Id = candidate.Id, Text = candidate.Text, ConversationId = candidate.ConversationId,
                            TurnId = candidate.TurnId, Evidence = sentence, ObservedUtc = ChatFactRevision.Observed(turn), RevisionTargets = candidate.RevisionTargets };
                        updated[updated.IndexOf(candidate)] = replacement; candidate = replacement; evidenceChanged = true;
                    }
                    direct.Add(candidate);
                }
            }
        }
        if (!observedNotes.SequenceEqual(Notes)) Save(observedNotes);
        if (updated.Count != Candidates.Count || evidenceChanged) SaveCandidates(updated);
        if (autoSave) SaveAutomatic(direct, order, live);
    }

    internal bool HasConflict(ChatMemoryCandidate candidate)
    {
        return ChatFactRevision.Parse(candidate.Evidence) != null || Conflicts(candidate, Notes) || ConflictingPending(candidate) || ReplacedByActive(candidate, Notes);
    }

    private static ChatPersonalFact CandidateFact(ChatMemoryCandidate candidate)
    {
        var revision = ChatFactRevision.Parse(candidate.Evidence);
        return revision == null ? ChatPersonalFact.ParseStored(candidate.Evidence ?? candidate.Text) : revision.Current;
    }

    private static bool CandidateReplaces(ChatMemoryCandidate candidate, ChatPersonalFact fact)
    {
        var revision = ChatFactRevision.Parse(candidate.Evidence);
        return revision != null && revision.Replaces(fact);
    }

    private static bool ReplacedByActive(ChatMemoryCandidate candidate, IEnumerable<ChatMemoryNote> notes)
    {
        var fact = CandidateFact(candidate);
        return notes.Any(note => note.IsEnabled(candidate.ConversationId) && ActiveRevisionReplaces(note, fact));
    }

    private static bool ActiveRevisionReplaces(ChatMemoryNote note, ChatPersonalFact fact)
    {
        var change = ChatFactRevision.Parse(note.SourceEvidence);
        return change != null && ChatPersonalFact.Equivalent(change.Current, ChatPersonalFact.ParseStored(note.Text)) && change.Replaces(fact);
    }

    private bool ConflictingPending(ChatMemoryCandidate candidate)
    {
        var fact = CandidateFact(candidate);
        return fact != null && Candidates.Any(item => !item.Resolved && item.Id != candidate.Id && item.ConversationId == candidate.ConversationId &&
            (ChatPersonalFact.Conflicts(fact, CandidateFact(item)) || CandidateReplaces(item, fact)));
    }

    private static bool Conflicts(ChatMemoryCandidate candidate, IEnumerable<ChatMemoryNote> notes)
    {
        var fact = CandidateFact(candidate);
        return fact != null && notes.Any(note => note.IsEnabled(candidate.ConversationId) && ChatPersonalFact.Conflicts(fact,
            ChatPersonalFact.ParseStored(note.Text)));
    }

    private void SaveAutomatic(IEnumerable<ChatMemoryCandidate> direct, IDictionary<string, int> order, bool live)
    {
        var notes = new List<ChatMemoryNote>(Notes);
        var resolved = new HashSet<string>();
        foreach (var candidate in direct)
        {
            var revision = ChatFactRevision.Parse(candidate.Evidence);
            if (revision != null)
            {
                var affected = notes.Where(note => note.IsEnabled(candidate.ConversationId) && revision.Replaces(ChatPersonalFact.ParseStored(note.Text))).ToList();
                var competing = Candidates.Where(item => !item.Resolved && !resolved.Contains(item.Id) && item.Id != candidate.Id && item.ConversationId == candidate.ConversationId &&
                    (revision.Replaces(CandidateFact(item)) || ChatPersonalFact.Conflicts(revision.Current, CandidateFact(item)) || CandidateReplaces(item, revision.Current))).ToList();
                if (resolved.Contains(candidate.Id) || notes.Any(note => note.IsEnabled(candidate.ConversationId) && ActiveRevisionReplaces(note, revision.Current) &&
                    !ChatFactRevision.Newer(candidate.ObservedUtc, note.ObservedIn(candidate.ConversationId), live, candidate.TurnId, note.TurnIn(candidate.ConversationId), note.TurnIn(candidate.ConversationId) != null, order)) ||
                    affected.Any(note => !note.Automatic || !Verified(candidate, note) &&
                    !ChatFactRevision.Newer(candidate.ObservedUtc, note.ObservedIn(candidate.ConversationId), live, candidate.TurnId, note.TurnIn(candidate.ConversationId), note.TurnIn(candidate.ConversationId) != null, order)) ||
                    competing.Any(item => !ChatFactRevision.Newer(candidate.ObservedUtc, item.ObservedUtc, live, candidate.TurnId, item.TurnId, true, order))) continue;
                var successor = notes.FirstOrDefault(note => note.IsEnabled(candidate.ConversationId) && ChatPersonalFact.Equivalent(revision.Current, ChatPersonalFact.ParseStored(note.Text)));
                foreach (var note in affected) notes[notes.IndexOf(note)] = Retire(note, candidate.ConversationId, successor == null ? candidate.Id : successor.Id);
                if (successor == null)
                    notes.Add(NewNote(candidate, candidate.Text, true));
                resolved.Add(candidate.Id);
                foreach (var item in competing) resolved.Add(item.Id);
                continue;
            }
            if (resolved.Contains(candidate.Id) || Conflicts(candidate, notes) || ConflictingPending(candidate) || ReplacedByActive(candidate, notes)) continue;
            var fact = ChatPersonalFact.Parse(candidate.Evidence ?? candidate.Text);
            if (!ChatMemoryQuality.WorthAutomaticSave(candidate.Text, candidate.Evidence)) continue;
            var existing = notes.FirstOrDefault(note => note.Id == candidate.Id || note.Text == candidate.Text || ChatPersonalFact.Equivalent(fact, ChatPersonalFact.ParseStored(note.Text)));
            if (existing == null)
                notes.Add(NewNote(candidate, candidate.Text, true));
            else if (!existing.IsEnabled(candidate.ConversationId))
            {
                // A direct statement in this conversation may authorize the existing note here, not by inheritance.
                if (ReplacedBy(existing, candidate.ConversationId) != null || existing.ArchiveIn(candidate.ConversationId) != null) continue;
                var replacement = existing.Copy(); replacement.ConversationIds.Add(candidate.ConversationId);
                replacement.Observe(candidate.ConversationId, candidate.ObservedUtc, candidate.TurnId);
                int index = notes.IndexOf(existing); notes[index] = replacement;
                try { ValidateBudget(notes, candidate.ConversationId); }
                catch (ChatException) { notes[index] = existing; continue; }
            }
            else if (ChatFactRevision.Newer(candidate.ObservedUtc, existing.ObservedIn(candidate.ConversationId), live, candidate.TurnId,
                existing.TurnIn(candidate.ConversationId), existing.TurnIn(candidate.ConversationId) != null, order))
            {
                var reaffirmed = existing.Copy(); reaffirmed.Observe(candidate.ConversationId, candidate.ObservedUtc, candidate.TurnId);
                notes[notes.IndexOf(existing)] = reaffirmed;
            }
            resolved.Add(candidate.Id);
        }
        if (resolved.Count == 0) return;
        if (!notes.SequenceEqual(Notes)) Save(notes);
        SaveCandidates(Candidates.Select(item => resolved.Contains(item.Id) ? Resolved(item) : item).ToList());
    }

    private static bool Verified(ChatMemoryCandidate candidate, ChatMemoryNote note)
    {
        return candidate.RevisionTargets != null && candidate.RevisionTargets.Any(target => target.Matches(note.Id, note.Text, note.ObservedIn(candidate.ConversationId)));
    }

    private static ChatMemoryNote NewNote(ChatMemoryCandidate candidate, string text, bool automatic)
    {
        return new ChatMemoryNote { Id = candidate.Id, Text = text, ConversationIds = new List<string> { candidate.ConversationId },
            RetrieveWhenRelevant = true, Automatic = automatic, SourceConversationId = candidate.ConversationId,
            SourceTurnId = candidate.TurnId, SourceEvidence = candidate.Evidence, SourceObservedUtc = candidate.ObservedUtc };
    }

    private static ChatMemoryNote Retire(ChatMemoryNote note, string conversationId, string successor)
    {
        var retired = note.Copy(); retired.ConversationIds.RemoveAll(id => string.Equals(id, conversationId, StringComparison.OrdinalIgnoreCase));
        retired.ReplacedBy[conversationId] = successor;
        return retired;
    }

    internal void ResolveCandidate(string id, string text, bool confirm)
    {
        var candidate = Candidates.SingleOrDefault(item => item.Id == id);
        if (candidate == null || candidate.Resolved) return;
        if (confirm)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > TextLimit) throw new ChatException("请填写有效的记忆内容。");
            var revision = ChatFactRevision.Parse(candidate.Evidence) ?? (candidate.RevisionTargets != null && candidate.RevisionTargets.Count > 0 ? ChatFactRevision.DirectConflict(candidate.Evidence) : null);
            if (ReplacedByActive(candidate, Notes) && (revision == null || Notes.Any(note => note.IsEnabled(candidate.ConversationId) && ActiveRevisionReplaces(note, CandidateFact(candidate)) &&
                !ChatFactRevision.Newer(candidate.ObservedUtc, note.ObservedIn(candidate.ConversationId), false, candidate.TurnId, note.TurnIn(candidate.ConversationId), false, null))))
                throw new ChatException("这项资料已有生效的较新更正，请检查当前版本，必要时使用恢复旧版。");
            if (revision != null && ChatPersonalFact.Equivalent(revision.Current, ChatPersonalFact.ParseStored(text)))
            {
                var notes = new List<ChatMemoryNote>(Notes);
                var successor = notes.FirstOrDefault(note => note.IsEnabled(candidate.ConversationId) && ChatPersonalFact.Equivalent(revision.Current, ChatPersonalFact.ParseStored(note.Text)));
                foreach (var note in Notes.Where(note => note.IsEnabled(candidate.ConversationId) && revision.Replaces(ChatPersonalFact.ParseStored(note.Text))))
                {
                    if (!Verified(candidate, note) && !ChatFactRevision.Newer(candidate.ObservedUtc, note.ObservedIn(candidate.ConversationId), false, candidate.TurnId, note.TurnIn(candidate.ConversationId), false, null) && !string.IsNullOrEmpty(note.ObservedIn(candidate.ConversationId)))
                        throw new ChatException("这条更正可能早于当前记忆，请核对后修改现有条目或恢复旧版。");
                    notes[notes.IndexOf(note)] = Retire(note, candidate.ConversationId, successor == null ? candidate.Id : successor.Id);
                }
                if (successor == null) notes.Add(NewNote(candidate, text, false));
                Save(notes);
                SaveCandidates(Candidates.Select(item => item.Id == id || !item.Resolved && item.ConversationId == candidate.ConversationId &&
                    revision.Replaces(CandidateFact(item)) && ChatFactRevision.Newer(candidate.ObservedUtc, item.ObservedUtc, false, candidate.TurnId, item.TurnId, false, null) ? Resolved(item) : item).ToList());
                return;
            }
            if (!Notes.Any(note => note.Id == id || note.Text == text && note.IsEnabled(candidate.ConversationId)))
            {
                var fact = ChatPersonalFact.ParseStored(text);
                var conflicting = Notes.Where(note => note.IsEnabled(candidate.ConversationId) && ChatPersonalFact.Conflicts(fact, ChatPersonalFact.ParseStored(note.Text))).ToList();
                if (!string.IsNullOrWhiteSpace(candidate.ObservedUtc) && conflicting.Any(note => !string.IsNullOrEmpty(note.ObservedIn(candidate.ConversationId)) &&
                    !ChatFactRevision.Newer(candidate.ObservedUtc, note.ObservedIn(candidate.ConversationId), false, candidate.TurnId, note.TurnIn(candidate.ConversationId), false, null)))
                    throw new ChatException("这条历史候选不比当前记忆更新，请先核对当前状态。");
                if (conflicting.Any(note => !note.Automatic)) throw new ChatException("与本会话的一条已确认记忆冲突，请先修改或取消勾选旧记忆。");
                var updated = Notes.Select(note => conflicting.Contains(note) ? Retire(note, candidate.ConversationId, id) : note).ToList();
                updated.Add(NewNote(candidate, text, false));
                Save(updated);
            }
        }
        var candidates = Candidates.Select(item => item.Id == id ? Resolved(item) : item).ToList();
        SaveCandidates(candidates);
    }

    internal int ConfirmNonConflicting(string conversationId, IDictionary<string, string> edited)
    {
        var notes = new List<ChatMemoryNote>(Notes);
        var resolved = new HashSet<string>();
        foreach (var candidate in Candidates.Where(item => !item.Resolved && item.ConversationId == conversationId))
        {
            string text;
            if (!edited.TryGetValue(candidate.Id, out text)) continue;
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.Length > TextLimit || ChatFactRevision.Parse(candidate.Evidence) != null || Conflicts(candidate, notes) || ConflictingPending(candidate) || ReplacedByActive(candidate, notes) ||
                notes.Any(note => note.IsEnabled(conversationId) && ChatPersonalFact.Conflicts(ChatPersonalFact.ParseStored(text), ChatPersonalFact.ParseStored(note.Text)))) continue;
            if (!notes.Any(note => note.Id == candidate.Id || note.Text == text && note.IsEnabled(conversationId)))
                notes.Add(NewNote(candidate, text, false));
            resolved.Add(candidate.Id);
        }
        if (notes.Count != Notes.Count) Save(notes);
        if (resolved.Count > 0) SaveCandidates(Candidates.Select(item => resolved.Contains(item.Id) ? Resolved(item) : item).ToList());
        return resolved.Count;
    }

    private static ChatMemoryCandidate Resolved(ChatMemoryCandidate item)
    {
        return new ChatMemoryCandidate { Id = item.Id, Text = item.Text, ConversationId = item.ConversationId, TurnId = item.TurnId, Evidence = item.Evidence,
            ObservedUtc = item.ObservedUtc, RevisionTargets = item.RevisionTargets, Resolved = true };
    }

    private void SaveCandidates(List<ChatMemoryCandidate> candidates)
    {
        storage.SaveMemoryCandidates(candidates);
        Candidates = candidates.AsReadOnly();
    }

    private static List<string> ForConversation(IEnumerable<ChatMemoryNote> notes, string conversationId)
    {
        return notes.Where(note => note.IsEnabled(conversationId)).Select(note => note.Text).ToList();
    }

    private static void ValidateBudget(List<ChatMemoryNote> notes, string conversationId)
    {
        if (ChatStorage.Json().Serialize(ForConversation(notes.Where(note => !note.RetrieveWhenRelevant), conversationId)).Length > ContextBudget)
            throw new ChatException("当前对话的记忆内容超过上限，请减少勾选或添加较短的条目。");
    }

    private void Save(List<ChatMemoryNote> notes)
    {
        storage.SaveMemory(notes);
        Notes = notes.AsReadOnly();
    }
}
