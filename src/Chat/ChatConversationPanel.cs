using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatConversationPanel : ScrollViewer
{
    private readonly ChatSession session;
    private readonly TextBox persona;
    private readonly ComboBox useProfile;
    private readonly ComboBoxItem inheritProfile = new ComboBoxItem();
    private readonly CheckBox allowReminders;
    private bool refreshing;
    private readonly StackPanel profileEditor;
    private readonly TextBox preferredName, interests, communication;
    private readonly TextBlock feedback;
    private string conversationId;

    internal ChatConversationPanel(ChatSession session)
    {
        this.session = session;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var body = new StackPanel();
        Content = body;
        body.Children.Add(ChatUi.Hint("当前会话的性格，留空时沿用角色默认性格。"));
        persona = ChatUi.Input("", true, 90);
        persona.MaxLength = ChatSettings.PersonaLimit;
        System.Windows.Automation.AutomationProperties.SetName(persona, "本会话的性格");
        body.Children.Add(persona);
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(ChatUi.Button("保存性格", delegate { Save(persona.Text); }, true));
        actions.Children.Add(ChatUi.Button("使用默认性格", delegate { Save(null); }));
        body.Children.Add(actions);
        body.Children.Add(ChatUi.Hint("用户画像 · 当前会话"));
        useProfile = new ComboBox { Margin = new Thickness(0, 2, 0, 2),
            ItemsSource = new object[] { inheritProfile, "始终使用", "始终关闭" } };
        System.Windows.Automation.AutomationProperties.SetName(useProfile, "本会话使用用户画像");
        useProfile.SelectionChanged += delegate
        {
            if (refreshing || useProfile.SelectedIndex < 0) return;
            bool? choice = useProfile.SelectedIndex == 0 ? (bool?)null : useProfile.SelectedIndex == 1;
            TrySave(delegate { session.SetUserProfileEnabled(choice); }, "已保存本会话的画像设置。");
            RefreshProfileChoice();
        };
        body.Children.Add(useProfile);
        allowReminders = new CheckBox { Content = "允许日程邀请进入本会话（接受后写入）", Margin = new Thickness(0, 4, 0, 2) };
        allowReminders.Click += delegate {
            bool enabled = allowReminders.IsChecked == true;
            TrySave(delegate { session.SetReminderOpeningsEnabled(enabled); }, "已保存本会话的日程邀请设置。");
            allowReminders.IsChecked = !session.CurrentOptions.BlockReminderOpenings;
        };
        body.Children.Add(allowReminders);
        body.Children.Add(ChatUi.Hint("画像内容全局共用。启用后，画像会随本会话的普通消息发给模型。"));
        var editProfile = ChatUi.Button("编辑用户画像", ToggleProfile);
        editProfile.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(editProfile);
        profileEditor = new StackPanel { Visibility = Visibility.Collapsed };
        preferredName = ProfileField("希望怎样称呼", false);
        interests = ProfileField("兴趣与偏好", true);
        communication = ProfileField("交流与思考习惯", true);
        profileEditor.Children.Add(ChatUi.Button("从已确认记忆补充兴趣候选", delegate
        {
            string draft = interests.Text.Trim();
            foreach (var note in session.Memory.Notes.Where(note => note.RetrieveWhenRelevant && note.IsEnabled(session.CurrentConversation.Id)))
            {
                if (draft.Contains(note.Text)) continue;
                string next = string.IsNullOrEmpty(draft) ? note.Text : draft + "\n" + note.Text;
                if (next.Length <= ChatUserProfile.FieldLimit) draft = next;
            }
            interests.Text = draft;
            feedback.Text = "请核对候选内容，再保存用户画像。";
        }));
        var saveProfile = ChatUi.Button("保存用户画像", SaveProfile, true);
        saveProfile.HorizontalAlignment = HorizontalAlignment.Left;
        saveProfile.Margin = new Thickness(0, 6, 0, 0);
        profileEditor.Children.Add(saveProfile);
        body.Children.Add(profileEditor);
        feedback = ChatUi.Hint("");
        body.Children.Add(feedback);
    }

    internal void ShowCurrent()
    {
        inheritProfile.Content = session.Settings.DefaultUseUserProfile ? "跟随全局（已开启）" : "跟随全局（已关闭）";
        if (!string.Equals(conversationId, session.CurrentConversation.Id, StringComparison.Ordinal))
        {
            conversationId = session.CurrentConversation.Id;
            allowReminders.IsChecked = !session.CurrentOptions.BlockReminderOpenings;
            persona.Text = session.CurrentOptions.Persona ?? "";
            RefreshProfileChoice();
            feedback.Text = "";
        }
    }

    private void RefreshProfileChoice()
    {
        refreshing = true;
        try
        {
            bool? value = session.CurrentOptions.UseUserProfile;
            useProfile.SelectedIndex = !value.HasValue ? 0 : value.Value ? 1 : 2;
        }
        finally { refreshing = false; }
    }

    private void Save(string value)
    {
        if (TrySave(delegate { session.SaveConversationPersona(value); }, string.IsNullOrWhiteSpace(value) ?
            "当前会话已恢复默认性格。" : "已保存当前会话的性格。"))
            persona.Text = session.CurrentOptions.Persona ?? "";
    }

    private TextBox ProfileField(string label, bool multiline)
    {
        profileEditor.Children.Add(ChatUi.Hint(label));
        var field = ChatUi.Input("", multiline, multiline ? 60 : 32);
        field.MaxLength = ChatUserProfile.FieldLimit;
        System.Windows.Automation.AutomationProperties.SetName(field, label);
        profileEditor.Children.Add(field);
        return field;
    }

    private void ToggleProfile()
    {
        bool show = profileEditor.Visibility != Visibility.Visible;
        profileEditor.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        preferredName.Text = session.UserProfile.PreferredName;
        interests.Text = session.UserProfile.Interests;
        communication.Text = session.UserProfile.Communication;
    }

    private void SaveProfile()
    {
        var profile = new ChatUserProfile
        {
            PreferredName = preferredName.Text,
            Interests = interests.Text,
            Communication = communication.Text
        };
        TrySave(delegate { session.SaveUserProfile(profile); }, "已保存用户画像。");
    }

    private bool TrySave(Action action, string success)
    {
        try
        {
            action();
            feedback.Text = success;
            return true;
        }
        catch (ChatException error) { feedback.Text = error.Message; }
        catch (IOException) { feedback.Text = "暂时无法保存，请检查本机数据目录。"; }
        catch (UnauthorizedAccessException) { feedback.Text = "暂时无法保存，请检查本机数据目录。"; }
        return false;
    }
}
