using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed class ChatSyncState
{
    public string Title { get; set; }
    public long TitleRevision { get; set; }
    public List<string> DeletedTurnIds { get; set; }

    public ChatSyncState() { DeletedTurnIds = new List<string>(); }

    internal bool IsValid()
    {
        return TitleRevision >= 0 && TitleRevision < long.MaxValue && DeletedTurnIds != null &&
            DeletedTurnIds.All(ChatBackupArchive.IsId) &&
            (Title == null || (!string.IsNullOrWhiteSpace(Title) && Title.Length <= ChatSession.ConversationTitleLimit));
    }
}

internal static class ChatSyncMerge
{
    internal static string OriginalId(ChatTurn turn) { return turn.ConflictedFromId ?? turn.Id; }

    internal static ChatBackupConversation Merge(ChatBackupConversation local, ChatBackupConversation shared)
    {
        var states = new[] { local, shared }.Where(item => item != null).ToArray();
        var newestTitle = states.OrderByDescending(item => item.Sync.TitleRevision).ThenBy(item => item.Title, StringComparer.Ordinal).First();
        var deleted = new HashSet<string>(states.SelectMany(item => item.Sync.DeletedTurnIds), StringComparer.Ordinal);
        var turns = states.SelectMany(item => item.Turns).Where(turn => !deleted.Contains(OriginalId(turn)) && !deleted.Contains(turn.Id));
        var merged = new List<ChatTurn>();
        foreach (var group in turns.GroupBy(OriginalId, StringComparer.Ordinal))
        {
            var variants = group.GroupBy(VariantHash, StringComparer.Ordinal).OrderBy(item => item.Key, StringComparer.Ordinal);
            bool primary = true;
            foreach (var variant in variants)
            {
                var turn = variant.First().Snapshot();
                turn.Id = primary ? group.Key : ConflictId(group.Key, variant.Key);
                turn.ConflictedFromId = primary ? null : group.Key;
                merged.Add(turn);
                primary = false;
            }
        }
        return new ChatBackupConversation
        {
            Id = newestTitle.Id, Title = newestTitle.Title, Draft = new ChatDraft { Text = "" },
            Turns = merged.OrderBy(TurnTime).ThenBy(turn => OriginalId(turn), StringComparer.Ordinal)
                .ThenBy(turn => turn.ConflictedFromId != null).ThenBy(turn => turn.Id, StringComparer.Ordinal).ToList(),
            Sync = new ChatSyncState { Title = newestTitle.Title, TitleRevision = newestTitle.Sync.TitleRevision,
                DeletedTurnIds = deleted.OrderBy(value => value, StringComparer.Ordinal).ToList() }
        };
    }

    internal static void Validate(ChatBackupConversation item)
    {
        if (item.Sync == null || !item.Sync.IsValid() || item.Sync.Title != item.Title || item.Draft.Text.Length != 0 || item.Draft.StickerId != null)
            throw new ChatException("同步数据中的对话状态有误。");
        foreach (var turn in item.Turns)
        {
            if (turn.ConflictedFromId == null) continue;
            if (!ChatBackupArchive.IsId(turn.ConflictedFromId) || turn.Id != ConflictId(turn.ConflictedFromId, VariantHash(turn)))
                throw new ChatException("同步数据中的冲突消息标识有误。");
        }
    }

    private static string VariantHash(ChatTurn turn)
    {
        var original = turn.Snapshot();
        original.Id = OriginalId(turn);
        original.ConflictedFromId = null;
        return ChatBackupArchive.Fingerprint(original);
    }

    private static string ConflictId(string id, string digest) { return ChatBackupArchive.DerivedId("sync-turn\n" + id + "\n" + digest); }

    internal static DateTimeOffset TurnTime(ChatTurn turn)
    {
        DateTimeOffset time;
        const DateTimeStyles style = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
        if (DateTimeOffset.TryParse(turn.UserTimeUtc, CultureInfo.InvariantCulture, style, out time) ||
            DateTimeOffset.TryParse(turn.TimeUtc, CultureInfo.InvariantCulture, style, out time)) return time;
        return DateTimeOffset.MinValue;
    }
}
