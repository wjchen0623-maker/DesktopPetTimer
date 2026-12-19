using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

// 同一份跟进界面供邀请、聊天和历史详情使用。选择目的地时不持久化任何内容。
internal sealed class ReminderFollowUpWindow : Window
{
    private readonly ReminderConversation conversation;
    private readonly Func<string,ReminderFollowUp> record;
    private ReminderFollowUp item;
    private readonly ComboBox destination, outcome;
    private readonly CheckBox authorize;
    private readonly TextBox editor;
    private readonly TextBlock help, notice;
    private readonly Button apply, update;
    private readonly string[] edits = new string[5];
    private int previous = -1;
    internal bool Compose { get; private set; }
    internal bool ResultChanged { get; private set; }

    internal ReminderFollowUpWindow(Window owner, ReminderFollowUp item, ReminderConversation conversation,
        Func<string,ReminderFollowUp> record)
    {
        this.item = item;
        this.conversation = conversation;
        this.record = record;
        Owner = owner;
        Title = "日程跟进";
        Width = 442;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height - 32;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var body = new StackPanel { Margin = new Thickness(16,12,16,16) };
        DialogTheme.Apply(this,body,true);
        ChatUi.Resources(this,false);

        var card = new StackPanel();
        card.Children.Add(new TextBlock { Text = item.Event.Title, TextWrapping = TextWrapping.Wrap,
            FontSize = 17, FontWeight = FontWeights.SemiBold });
        card.Children.Add(ChatUi.Hint(item.Period + (item.Event.Recurrence == null ? "" : "  ·  " + item.Event.Recurrence.Label)));
        if (item.CanRecord(DateTimeOffset.UtcNow,TimeZoneInfo.Local))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,3,0,0) };
            row.Children.Add(new TextBlock { Text = "本次结果", VerticalAlignment = VerticalAlignment.Center });
            var states = new[] { "完成情况未确认", "已完成", "未完成" };
            outcome = new ComboBox { ItemsSource = new[] { "未确认", "已完成", "未完成" },
                SelectedIndex = Array.IndexOf(states,item.History.Outcome), Width = 120, Margin = new Thickness(10,0,10,0) };
            System.Windows.Automation.AutomationProperties.SetName(outcome,"本次完成情况");
            update = ChatUi.Button("更新历史",delegate { Run(delegate { UpdateOutcome(states[outcome.SelectedIndex]); }); });
            update.IsEnabled = false;
            outcome.SelectionChanged += delegate { update.IsEnabled = states[outcome.SelectedIndex] != this.item.History.Outcome; };
            row.Children.Add(outcome);
            row.Children.Add(update);
            card.Children.Add(row);
        }
        else card.Children.Add(ChatUi.Hint(item.History == null ? "本次日程尚未结束，提醒设置保持不变。" :
            "已提前完成。原定结束前可在历史详情恢复提醒。"));
        body.Children.Add(new Border { Background = (Brush)FindResource("Surface"), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12,9,12,12), Child = card });

        body.Children.Add(new TextBlock { Text = conversation.Role + "  ·  " + conversation.Conversation,
            TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,14,0,7) });
        destination = new ComboBox { ItemsSource = new[] { "聊天草稿", "角色记忆", "用户画像 · 习惯",
            "用户画像 · 兴趣偏好", "用户画像 · 学习与工作背景" } };
        System.Windows.Automation.AutomationProperties.SetName(destination,"跟进内容保存位置");
        body.Children.Add(destination);
        help = ChatUi.Hint("");
        body.Children.Add(help);
        editor = ChatUi.Input("",true,88);
        System.Windows.Automation.AutomationProperties.SetName(editor,"跟进内容");
        body.Children.Add(editor);
        authorize = new CheckBox { Content = "同时授权当前对话使用这条记忆", Margin = new Thickness(0,8,0,0) };
        body.Children.Add(authorize);
        notice = ChatUi.Hint("");
        body.Children.Add(notice);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var close = ChatUi.Button("关闭",Close);
        close.IsCancel = true;
        apply = ChatUi.Button("加入草稿",delegate { Run(Apply); },true);
        actions.Children.Add(close);
        actions.Children.Add(apply);
        body.Children.Add(actions);
        destination.SelectionChanged += delegate { SelectDestination(); };
        authorize.Checked += delegate { DescribePermission(); };
        authorize.Unchecked += delegate { DescribePermission(); };
        destination.SelectedIndex = 0;
    }

    private void SelectDestination()
    {
        if (previous >= 0) edits[previous] = editor.Text;
        previous = destination.SelectedIndex;
        authorize.IsChecked = false;
        authorize.Visibility = previous == 1 ? Visibility.Visible : Visibility.Collapsed;
        editor.MaxLength = previous == 0 ? 4000 : previous == 1 ? ChatMemoryLibrary.TextLimit : ChatUserProfile.FieldLimit;
        editor.Text = edits[previous] ?? (previous < 2 ? item.Summary : "");
        DescribePermission();
        Feedback(null,false);
    }

    private void DescribePermission()
    {
        if (previous == 0)
        {
            help.Text = "追加到当前对话的原草稿。可以继续修改，点发送后才提交给模型。";
            apply.Content = "加入草稿";
        }
        else if (previous == 1)
        {
            bool enabled = authorize.IsChecked == true;
            help.Text = enabled ? "今后此对话可把这条记忆发给模型。可在「共享记忆」撤回授权或删除。" :
                "保存到当前角色的记忆库，暂不授权任何对话。可在「共享记忆」管理。";
            apply.Content = enabled ? "保存并授权" : "保存角色记忆";
        }
        else
        {
            help.Text = "请手写长期有效的资料。启用画像的各角色和对话可将其发送给模型。当前对话" +
                (conversation.UsesProfile ? "已启用画像。" : "未启用画像。");
            apply.Content = "追加到全局画像";
        }
    }

    private void Apply()
    {
        if (update != null && update.IsEnabled) throw new ChatException("请先更新历史，或将本次结果改回原值。");
        var target = previous == 0 ? ReminderDestination.Draft : previous == 1 ?
            (authorize.IsChecked == true ? ReminderDestination.ConversationMemory : ReminderDestination.RoleMemory) :
            previous == 2 ? ReminderDestination.ProfileHabit : previous == 3 ?
            ReminderDestination.ProfileInterest : ReminderDestination.ProfileBackground;
        conversation.Save(target,editor.Text);
        if (previous == 0) { Compose = true; Close(); return; }
        Feedback(previous == 1 ? (authorize.IsChecked == true ? "已保存并授权此对话。" : "已保存角色记忆，未授权对话。") :
            "已追加到用户画像。可在会话设置中编辑。",false);
    }

    private void UpdateOutcome(string result)
    {
        string old = item.Summary;
        conversation.CheckCurrent();
        item = record(result);
        ResultChanged = true;
        update.IsEnabled = false;
        for (int i = 0; i < 2; i++) if (edits[i] == old) edits[i] = null;
        if (previous < 2 && editor.Text == old) editor.Text = item.Summary;
        Feedback("已更新本次历史。草稿和记忆需另行保存。",false);
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (ChatException e) { Feedback(e.Message,true); }
        catch (IOException) { Feedback("暂时无法读写本机文件，请稍后重试。",true); }
        catch (UnauthorizedAccessException) { Feedback("没有本机文件的读写权限。",true); }
    }

    private void Feedback(string message, bool failure)
    {
        notice.Text = message ?? "";
        notice.SetResourceReference(TextBlock.ForegroundProperty,failure ? "Error" : "Accent");
    }
}
