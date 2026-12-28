using System;
using System.IO;
using System.Linq;
using System.Windows;

internal sealed partial class PetWindow
{
    internal void OpenReminderFollowUp(Window owner, ReminderChatHint hint, ReminderStore.HistoryEntry row)
    {
        try
        {
            EnsureChatController();
            var controller = chat;
            var session = controller.ReminderSession;
            var store = reminderStore;
            var item = hint == null ? store.FollowHistory(row) :
                store.FollowInvitation(reminderEvents,hint,DateTimeOffset.UtcNow,TimeZoneInfo.Local);
            if (item == null) throw new ChatException("这条日程已变化，请重新查看日程列表。");
            var conversation = new ReminderConversation(session,new ChatStorage(ChatFolder),delegate {
                return controller == chat && store == reminderStore &&
                    (hint == null || (!session.CurrentOptions.BlockReminderOpenings && session.Settings.AllowsReminder(hint))) &&
                    store.FollowUpCurrent(item,reminderEvents,DateTimeOffset.UtcNow,TimeZoneInfo.Local);
            });
            conversation.CheckCurrent();
            var dialog = new ReminderFollowUpWindow(owner,item,conversation,delegate(string result) {
                string failure = RecordReminderResult(item.History,result);
                if (failure != null) throw new ChatException(failure);
                var saved = store.HistoryForDisplay().FirstOrDefault(entry => entry.Event.Id == item.Event.Id);
                if (saved == null || saved.Outcome != result)
                    throw new ChatException("本次结果已变化，请重新打开历史核对。");
                item = new ReminderFollowUp(saved.Event.ToEvent(),saved,null);
                return item;
            });
            var previousProfile = session.UserProfile;
            dialog.ShowDialog();
            if (dialog.ResultChanged && reminderDialog != null) reminderDialog.RefreshList();
            if (controller == chat) controller.AfterReminderFollowUp(dialog.Compose,dialog.ResultChanged,previousProfile);
        }
        catch (ChatException error) { DialogTheme.Message(owner,"日程跟进",error.Message); }
        catch (IOException) { DialogTheme.Message(owner,"日程跟进","暂时无法读取本机日程或聊天资料。"); }
        catch (UnauthorizedAccessException) { DialogTheme.Message(owner,"日程跟进","本机资料目录暂时无法访问。"); }
    }
}
