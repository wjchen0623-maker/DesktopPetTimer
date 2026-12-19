using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class ReminderFollowUpCheck
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2027,3,1,10,0,0,TimeSpan.Zero);
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;

    [STAThread]
    private static void Main()
    {
        string folder = Path.Combine(Path.GetTempPath(),"follow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            CheckHistory(folder);
            CheckPermissions(Path.Combine(folder,"Chat"));
            Console.WriteLine("ReminderFollowUpCheck passed");
        }
        finally { Directory.Delete(folder,true); }
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    private sealed class CaptureModel : IChatModelClient
    {
        internal int Calls;
        internal string Request = "";
        public Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
        {
            Calls++;
            Request = string.Join("\n",messages.Select(item => item.content));
            return Task.FromResult("好的。");
        }
        public Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation)
        { return Task.FromResult<IList<string>>(new[] { "fixture" }); }
        public void Dispose() { }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (ChatException) { return; }
        throw new Exception("应当拒绝这次操作");
    }

    private static void CheckPermissions(string root)
    {
        var shared = new ChatStorage(root);
        shared.SaveSettings(new ChatSettings { ServiceUrl = "http://127.0.0.1:9/v1", Model = "fixture" });
        var role = new ChatCharacter("new-astronomer","新角色");
        var local = role.OpenStorage(root);
        var model = new CaptureModel();
        string id, note = "周日观测代号霜桥", habit = "偏好在傍晚复盘清单";
        using (var session = new ChatSession(local,model,character:role,sharedStorage:shared))
        {
            id = session.CurrentConversation.Id;
            bool valid = true;
            var action = new ReminderConversation(session,shared,() => valid);
            session.Draft = "未发送内容";
            action.Save(ReminderDestination.Draft,"跟进今天的安排");
            Require(session.Draft.StartsWith("未发送内容") && session.Draft.EndsWith("跟进今天的安排") &&
                session.History.Count == 0 && model.Calls == 0, "只追加草稿");
            Reject(() => action.Save(ReminderDestination.Draft,"跟进今天的安排"));
            string draft = session.Draft;
            session.Draft = new string('x',4000);
            Reject(() => action.Save(ReminderDestination.Draft,"y"));
            session.Draft = draft;
            action.Save(ReminderDestination.RoleMemory,note);
            Require(!session.Memory.Notes.Single().IsEnabled(id) && !session.UserProfile.HasContent,"默认不授权");
            Reject(() => action.Save(ReminderDestination.RoleMemory,note));
            session.SendAsync("今天聊什么？").GetAwaiter().GetResult();
            Require(model.Calls == 1 && !model.Request.Contains(note),"无授权不进入请求");
            action.Save(ReminderDestination.ConversationMemory,note);
            session.SetUserProfileEnabled(false);
            action.Save(ReminderDestination.ProfileHabit,habit);
            action.Save(ReminderDestination.ProfileInterest,"天文摄影");
            Reject(() => action.Save(ReminderDestination.ProfileHabit,habit));
            Reject(() => action.Save(ReminderDestination.ProfileHabit,new string('甲',300)));
            Require(!action.UsesProfile && model.Calls == 1 && session.UserProfile.Habits == habit &&
                session.UserProfile.Interests == "天文摄影" && !session.UserProfile.Background.Contains(note),"画像独立且不改变授权");
            session.SendAsync("我的观测代号是什么？").GetAwaiter().GetResult();
            Require(model.Calls == 2 && model.Request.Contains(note) && !model.Request.Contains(habit),"仅对话授权生效");
            valid = false;
            Reject(() => action.Save(ReminderDestination.ConversationMemory,"已失效"));
            valid = true;
            session.CreateConversation();
            Reject(() => action.Save(ReminderDestination.ConversationMemory,"已换会话"));
            Require(session.Memory.ForConversation(session.CurrentConversation.Id).Count == 0,"新对话隔离");
            session.SwitchConversation(id);
        }
        using (var session = new ChatSession(local,model,character:role,sharedStorage:shared))
        {
            Require(session.Memory.ForConversation(id).Single() == note && !session.UsesUserProfile,"重启授权保留");
            session.Memory.SetEnabled(session.Memory.Notes.Single().Id,id,false);
            session.SetUserProfileEnabled(true);
            session.SendAsync("我喜欢在几点复盘？").GetAwaiter().GetResult();
            Require(model.Request.Contains(habit) && !model.Request.Contains(note),"撤回记忆授权，开启画像");
            var stale = new ReminderConversation(session,shared,() => true);
            var updated = shared.LoadUserProfile();
            updated.Background = "来自其他窗口";
            shared.SaveUserProfile(updated);
            Reject(() => stale.Save(ReminderDestination.ProfileBackground,"覆盖"));
            Require(shared.LoadUserProfile().Background == "来自其他窗口","旧画像保护");
        }
        var other = new ChatCharacter("next-role","另一角色");
        using (var next = new ChatSession(other.OpenStorage(root),model,character:other,sharedStorage:shared))
            Require(next.UserProfile.Habits == habit && !next.Memory.Notes.Any(),"跨角色仅共享明确保存的画像");
        Console.WriteLine("PASS 草稿、模拟请求、显式授权与撤回、画像开关、重复与旧数据保护、角色与会话隔离");
    }

    private static ReminderEvent Sample(DateTime start)
    {
        return new ReminderEvent { Title = "整理观测记录", LocalStart = start, LocalEnd = start.AddHours(1),
            LocalRemindAt = start, Muted = false, UpdatedUtcTicks = Now.AddDays(-3).UtcTicks };
    }

    private static void CheckHistory(string folder)
    {
        var store = new ReminderStore(folder);
        var first = Sample(Now.Date.AddDays(-2).AddHours(23).AddMinutes(30));
        first.Recurrence = ReminderRecurrence.Start(first.LocalStart,2,1,3);
        var other = Sample(first.LocalStart);
        var skipped = Sample(first.LocalStart);
        ReminderSchedule.Cancel(skipped,Now);
        var active = new List<ReminderEvent> { first,other,skipped };
        Require(store.ArchiveEnded(active,null,Now,Zone) && active.Single().Recurrence.Number == 2,"续排单次");
        var rows = store.ReadHistory();
        var row = rows.Single(item => item.Event.Id == first.Id);
        var manual = store.FollowHistory(row);
        Require(store.FollowHistory(rows.Single(item => item.Event.Id == skipped.Id)) == null &&
            manual.Summary.Contains("2027-02-28 00:30") && manual.Summary.Contains("第 1/3 次") &&
            manual.CanRecord(Now,Zone) && !row.FollowedUp,"手动跟进、跨日与跳过");
        var hint = store.FindChatHint(active,Now,Zone,false,true,first.Id);
        Require(hint != null && store.FollowInvitation(active,hint,Now,Zone) == null &&
            store.TryClaimHint(active,hint,Now,Zone),"仅接受已领取邀请");
        var invited = store.FollowInvitation(active,hint,Now,Zone);
        Require(store.FollowUpCurrent(invited,active,Now,Zone) &&
            !store.FollowUpCurrent(invited,active,Now.AddDays(1),Zone),"昨日回访到期");
        Require(store.RecordResult(active,invited.History,"已完成",Now,Zone) &&
            !store.FollowUpCurrent(invited,active,Now,Zone) && !store.FollowUpCurrent(manual,active,Now,Zone) &&
            !store.RecordResult(active,manual.History,"未完成",Now,Zone),"拒绝旧窗口覆盖");
        store = new ReminderStore(folder);
        active = store.Load();
        rows = store.ReadHistory();
        Require(active.Single().Recurrence.Number == 2 && rows.Single(item => item.Event.Id == first.Id).Outcome == "已完成" &&
            rows.Single(item => item.Event.Id == other.Id).Outcome == "完成情况未确认","结果重启保留且不影响同名和后续");
        var upcoming = Sample(Now.DateTime.AddMinutes(10));
        active.Add(upcoming);
        var soon = store.FindChatHint(active,Now,Zone,true,false);
        Require(store.TryClaimHint(active,soon,Now,Zone),"领取临近邀请");
        var before = store.FollowInvitation(active,soon,Now,Zone);
        Require(!before.CanRecord(Now,Zone) && !before.Summary.Contains("已完成"),"不推断结果");
        upcoming.Title = "已改期";
        Require(!store.FollowUpCurrent(before,active,Now,Zone),"改动后邀请失效");
        Console.WriteLine("PASS 单次回访、跨午夜、过期、同名隔离、重启和旧窗口保护");
    }
}
