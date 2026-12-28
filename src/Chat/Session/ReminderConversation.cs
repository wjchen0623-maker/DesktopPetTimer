using System;
using System.Linq;

// 只使用当前 ChatSession 和既有存储。按下按钮前，跟进内容不进入草稿、记忆或画像。
internal enum ReminderDestination { Draft, RoleMemory, ConversationMemory, ProfileHabit, ProfileInterest, ProfileBackground }

internal sealed class ReminderConversation
{
    private readonly ChatSession session;
    private readonly string conversationId;
    private readonly Func<bool> current;
    private readonly ChatStorage shared;

    internal ReminderConversation(ChatSession session, ChatStorage shared, Func<bool> current)
    {
        this.session = session;
        this.shared = shared;
        this.current = current;
        conversationId = session.CurrentConversation.Id;
    }

    internal string Role { get { return session.Character.Name; } }
    internal string Conversation { get { return session.CurrentConversation.Title; } }
    internal bool UsesProfile { get { return session.UsesUserProfile; } }

    internal void CheckCurrent()
    {
        if (session.CurrentConversation.Id != conversationId || !current())
            throw new ChatException("日程、角色或对话已变化，请重新打开跟进窗口。");
        if (session.Busy || session.BackupBusy) throw new ChatException("请等当前对话或同步结束后再操作。");
    }

    internal void Save(ReminderDestination destination, string content)
    {
        CheckCurrent();
        string text = (content ?? "").Trim();
        if (text.Length == 0) throw new ChatException("请先填写想保留的内容。");
        switch (destination)
        {
            case ReminderDestination.Draft:
                string draft = session.Draft ?? "";
                if (draft == text || draft.EndsWith("\n" + text,StringComparison.Ordinal))
                    throw new ChatException("当前草稿中已有这段内容。");
                string next = draft.Length == 0 ? text : draft + Environment.NewLine + text;
                if (next.Length > 4000) throw new ChatException("合并后超过 4000 字，请缩短内容。原草稿已保留。");
                session.Draft = next;
                session.SaveDraft();
                return;
            case ReminderDestination.RoleMemory:
            case ReminderDestination.ConversationMemory:
                SaveMemory(text,destination == ReminderDestination.ConversationMemory);
                return;
            case ReminderDestination.ProfileHabit:
            case ReminderDestination.ProfileInterest:
            case ReminderDestination.ProfileBackground:
                SaveProfile(destination,text);
                return;
            default: throw new ChatException("请选择保存位置。");
        }
    }

    private void SaveMemory(string text, bool authorize)
    {
        var memory = session.Memory;
        var existing = memory.Notes.FirstOrDefault(note => string.Equals(note.Text.Trim(),text,StringComparison.Ordinal));
        if (existing == null)
            memory.Add(text,authorize ? conversationId : null);
        else if (authorize && !existing.IsEnabled(conversationId))
            memory.SetEnabled(existing.Id,conversationId,true);
        else throw new ChatException("角色记忆中已有相同内容，可到「共享记忆」查看授权。");
    }

    private void SaveProfile(ReminderDestination destination, string text)
    {
        var profile = session.UserProfile.Normalize();
        if (ChatStorage.Json().Serialize(profile) != ChatStorage.Json().Serialize(shared.LoadUserProfile()))
            throw new ChatException("本机画像已变化，请重新加载聊天后再操作。");
        string original = destination == ReminderDestination.ProfileHabit ? profile.Habits :
            destination == ReminderDestination.ProfileInterest ? profile.Interests : profile.Background;
        string lines = original.Replace("\r\n","\n");
        string addition = text.Replace("\r\n","\n");
        if (("\n" + lines + "\n").Contains("\n" + addition + "\n"))
            throw new ChatException("用户画像中已有这段内容。");
        string result = original.Length == 0 ? text : original + Environment.NewLine + text;
        if (destination == ReminderDestination.ProfileHabit) profile.Habits = result;
        else if (destination == ReminderDestination.ProfileInterest) profile.Interests = result;
        else profile.Background = result;
        session.SaveUserProfile(profile);
    }
}
