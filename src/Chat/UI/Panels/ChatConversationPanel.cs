using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatConversationPanel : ScrollViewer
{
    private readonly ChatSession session;
    private readonly TextBox persona;
    private readonly ComboBox useProfile, learningMode, profileContextMode;
    private readonly List<CheckBox> profileFields = new List<CheckBox>();
    private readonly ComboBoxItem inheritProfile = new ComboBoxItem();
    private readonly CheckBox allowReminders, usePublicMemory, allowOrdinaryOpenings;
    private bool refreshing;
    private readonly StackPanel profileEditor, learnedEntries;
    private readonly TextBox preferredName, interests, communication, background, habits;
    private readonly TextBlock feedback;
    private readonly TextBlock learningStatus, effectivePreview;
    private IList<ChatLearnedProfileEntry> displayedLearning;
    private ChatMemoryAnalysisState displayedAnalysis;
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
        body.Children.Add(ChatUi.Hint("本会话允许调用的画像字段"));
        var fields = new WrapPanel();
        foreach (string label in ChatProfileMemory.Labels)
        {
            var check = new CheckBox { Content = label, Margin = new Thickness(0, 3, 12, 3) };
            check.Click += delegate { SaveProfileContext(); };
            profileFields.Add(check); fields.Children.Add(check);
        }
        body.Children.Add(fields);
        profileContextMode = new ComboBox { ItemsSource = new[] { "按话题调用（默认）", "完整调用已授权字段" }, Margin = new Thickness(0, 2, 0, 4) };
        System.Windows.Automation.AutomationProperties.SetName(profileContextMode, "画像调用方式");
        profileContextMode.SelectionChanged += delegate { if (!refreshing && profileContextMode.SelectedIndex >= 0) SaveProfileContext(); };
        body.Children.Add(profileContextMode);
        body.Children.Add(ChatUi.Hint("称呼和交流偏好作为基础；其他资料按话题选取。公共记忆和画像发生重复时，调用预览会显示处理结果。"));
        usePublicMemory = new CheckBox { Content = "本会话使用已授权的公共记忆", Margin = new Thickness(0, 4, 0, 2) };
        usePublicMemory.Click += delegate
        {
            TrySave(delegate { session.SetPublicMemoryEnabled(usePublicMemory.IsChecked == true); }, "已保存本会话的公共记忆设置。");
            usePublicMemory.IsChecked = session.UsesPublicMemory;
        };
        body.Children.Add(usePublicMemory);
        allowOrdinaryOpenings = new CheckBox { Content = "允许普通主动搭话进入本会话", Margin = new Thickness(0, 4, 0, 2) };
        allowOrdinaryOpenings.Click += delegate
        {
            TrySave(delegate { session.SetOrdinaryOpeningsEnabled(allowOrdinaryOpenings.IsChecked == true); }, "已保存本会话的普通主动搭话设置。");
            allowOrdinaryOpenings.IsChecked = !session.CurrentOptions.BlockOrdinaryOpenings;
        };
        body.Children.Add(allowOrdinaryOpenings);
        allowReminders = new CheckBox { Content = "允许日程邀请进入本会话（接受后写入）", Margin = new Thickness(0, 4, 0, 2) };
        allowReminders.Click += delegate {
            bool enabled = allowReminders.IsChecked == true;
            TrySave(delegate { session.SetReminderOpeningsEnabled(enabled); }, "已保存本会话的日程邀请设置。");
            allowReminders.IsChecked = !session.CurrentOptions.BlockReminderOpenings;
            allowOrdinaryOpenings.IsChecked = !session.CurrentOptions.BlockOrdinaryOpenings;
        };
        body.Children.Add(allowReminders);
        body.Children.Add(ChatUi.Hint("画像内容全局共用。启用后，画像会随本会话的普通消息发给模型。"));
        body.Children.Add(ChatUi.Hint("本会话画像提炼方式（共用画像独立授权）"));
        learningMode = new ComboBox { ItemsSource = new[] { "关闭", "仅提炼候选", "自动补充明确资料" }, Margin = new Thickness(0, 2, 0, 2) };
        learningMode.SelectionChanged += delegate
        {
            if (refreshing || learningMode.SelectedIndex < 0) return;
            TrySave(delegate { session.SetProfileLearningMode(learningMode.SelectedIndex); }, "已保存画像提炼方式。");
            RefreshProfileChoice(); RefreshLearning();
        };
        body.Children.Add(learningMode);
        body.Children.Add(ChatUi.Hint("选择提炼方式后，本地扫描本会话历史。自动补充采用明确自述；推断和冲突保留候选。模型提炼沿用记忆分析授权。"));
        var editProfile = ChatUi.Button("编辑用户画像", ToggleProfile);
        editProfile.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(editProfile);
        profileEditor = new StackPanel { Visibility = Visibility.Collapsed };
        preferredName = ProfileField("希望怎样称呼", false);
        interests = ProfileField("兴趣与偏好", true);
        communication = ProfileField("交流与思考习惯", true);
        background = ProfileField("学习、工作与长期目标", true);
        habits = ProfileField("生活与使用习惯", true);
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
        profileEditor.Children.Add(ChatUi.Hint("历史画像提炼"));
        var learningActions = new WrapPanel();
        learningActions.Children.Add(ChatUi.Button("本地提取历史候选", delegate
        {
            if (session.CurrentOptions.ProfileLearningMode == ChatProfileLearning.Off) { feedback.Text = "请先选择画像提炼方式。"; return; }
            if (TrySave(session.CollectCurrentMemoryCandidates, "已提取本机历史中的明确资料。")) RefreshLearning();
        }));
        learningActions.Children.Add(ChatUi.Button("模型提炼下一批画像", AnalyzeProfile));
        learningActions.Children.Add(ChatUi.Button("重置画像分析进度", delegate
        {
            TrySave(session.ResetProfileAnalysis, "画像分析进度已重置。已有资料和记忆摘要保留，之后可从第一批重新提炼。");
        }));
        profileEditor.Children.Add(learningActions);
        learningStatus = ChatUi.Hint(""); profileEditor.Children.Add(learningStatus);
        effectivePreview = ChatUi.Hint(""); profileEditor.Children.Add(effectivePreview);
        learnedEntries = new StackPanel(); profileEditor.Children.Add(learnedEntries);
        body.Children.Add(profileEditor);
        feedback = ChatUi.Hint("");
        body.Children.Add(feedback);
    }

    internal void ShowCurrent()
    {
        usePublicMemory.IsChecked = session.UsesPublicMemory;
        inheritProfile.Content = session.Settings.DefaultUseUserProfile ? "跟随全局（已开启）" : "跟随全局（已关闭）";
        if (!string.Equals(conversationId, session.CurrentConversation.Id, StringComparison.Ordinal))
        {
            conversationId = session.CurrentConversation.Id;
            allowReminders.IsChecked = !session.CurrentOptions.BlockReminderOpenings;
            persona.Text = session.CurrentOptions.Persona ?? "";
            RefreshProfileChoice();
            feedback.Text = "";
        }
        if (profileEditor.Visibility == Visibility.Visible && (!ReferenceEquals(displayedLearning, session.ProfileLearning.Entries) || !ReferenceEquals(displayedAnalysis, session.MemoryAnalysis))) RefreshLearning();
    }

    private void RefreshProfileChoice()
    {
        refreshing = true;
        try
        {
            bool? value = session.CurrentOptions.UseUserProfile;
            useProfile.SelectedIndex = !value.HasValue ? 0 : value.Value ? 1 : 2;
            learningMode.SelectedIndex = session.CurrentOptions.ProfileLearningMode;
            for (int i = 0; i < profileFields.Count; i++) profileFields[i].IsChecked = (session.ProfileFieldMask & (1 << i)) != 0;
            profileContextMode.SelectedIndex = session.ProfileContextMode;
        }
        finally { refreshing = false; }
    }

    private void SaveProfileContext()
    {
        int mask = 0;
        for (int i = 0; i < profileFields.Count; i++) if (profileFields[i].IsChecked == true) mask |= 1 << i;
        if (profileContextMode.SelectedIndex < 0) return;
        TrySave(delegate { session.SetProfileContext(mask, profileContextMode.SelectedIndex); }, "已保存本会话的画像字段和调用方式。");
        RefreshProfileChoice();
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
        background.Text = session.UserProfile.Background;
        habits.Text = session.UserProfile.Habits;
        RefreshLearning();
    }

    // 跟进窗口只追加资料。合并新增段落，保留这里尚未保存的输入。
    internal void MergeReminderProfile(ChatUserProfile before)
    {
        if (profileEditor.Visibility != Visibility.Visible || ReferenceEquals(before,session.UserProfile)) return;
        AppendNewLines(interests,before.Interests,session.UserProfile.Interests);
        AppendNewLines(background,before.Background,session.UserProfile.Background);
        AppendNewLines(habits,before.Habits,session.UserProfile.Habits);
        feedback.Text = "已同步日程新增的画像资料，当前编辑内容仍保留。";
        RefreshLearning();
    }

    private static void AppendNewLines(TextBox field, string previous, string current)
    {
        if (current == previous || !current.StartsWith(previous,StringComparison.Ordinal)) return;
        string addition = current.Substring(previous.Length).Trim();
        if (addition.Length == 0 || field.Text.Trim() == current) return;
        string draft = field.Text.TrimEnd();
        field.Text = draft.Length == 0 ? addition : draft + Environment.NewLine + addition;
    }

    private void SaveProfile()
    {
        var profile = new ChatUserProfile
        {
            PreferredName = preferredName.Text,
            Interests = interests.Text,
            Communication = communication.Text, Background = background.Text, Habits = habits.Text
        };
        if (TrySave(delegate { session.SaveUserProfile(profile); }, "已保存用户画像。")) RefreshLearning();
    }

    private async void AnalyzeProfile()
    {
        if (session.CurrentOptions.ProfileLearningMode == ChatProfileLearning.Off) { feedback.Text = "请先选择画像提炼方式。"; return; }
        feedback.Text = "正在分析历史记录…";
        try
        {
            bool result = await session.AnalyzeMemoryAsync();
            RefreshLearning();
            feedback.Text = result ? "已处理一批历史，请核对画像候选。" : "当前没有待分析记录，或有其他请求正在处理。";
        }
        catch (Exception error) { feedback.Text = error is ChatException ? error.Message : "画像提炼未完成，可稍后重试。"; }
    }

    private void RefreshLearning()
    {
        displayedLearning = session.ProfileLearning.Entries;
        displayedAnalysis = session.MemoryAnalysis;
        learningStatus.Text = "本会话已分析画像 " + (displayedAnalysis.ProfileAnalyzedKeys == null ? 0 : displayedAnalysis.ProfileAnalyzedKeys.Count) + " 轮；全局待确认 " + displayedLearning.Count(item => !item.Resolved) + " 条。";
        var effective = session.EffectiveUserProfile;
        effectivePreview.Text = "当前生效画像（手填资料优先）\n" + string.Join("\n", new[] {
            "称呼：" + effective.PreferredName, "兴趣：" + effective.Interests, "交流：" + effective.Communication, "背景：" + effective.Background, "习惯：" + effective.Habits });
        learnedEntries.Children.Clear();
        var pending = new Dictionary<string, TextBox>();
        var selected = new Dictionary<string, CheckBox>();
        if (displayedLearning.Any(item => !item.Resolved)) learnedEntries.Children.Add(ChatUi.Button("批量确认已选画像候选", delegate
        {
            TrySave(delegate { session.ConfirmProfileEntries(pending.Where(item => selected[item.Key].IsChecked == true).ToDictionary(item => item.Key, item => item.Value.Text)); }, "已合并可确认的候选，剩余内容请单独审核。");
        }, true));
        foreach (var entry in displayedLearning.Where(item => item.Active || !item.Resolved || item.SupersededBy != null))
        {
            bool archived = !entry.Active && entry.SupersededBy != null;
            bool correction = ChatProfileLearning.EntryRevision(entry) != null;
            bool suspended = session.ProfileLearning.IsSuspended(entry, session.Character.Id, session.CurrentConversation.Id);
            learnedEntries.Children.Add(ChatUi.Hint(ChatProfileLearning.Label(entry.Field) + (archived ? " · 历史版本" : suspended ? " · 待更正，暂缓使用" : entry.Active ? (entry.Automatic ? " · 自动补充" : " · 已确认") : correction ? " · 待确认更正" : " · 待确认")));
            var text = ChatUi.Input(entry.Text, true, 46); text.MaxLength = ChatUserProfile.FieldLimit;
            text.IsReadOnly = archived;
            learnedEntries.Children.Add(text);
            learnedEntries.Children.Add(ChatUi.Hint("来源角色：" + entry.CharacterId + " · 最近确认：" + ChatFactRevision.DisplayTime(entry.ObservedUtc) + "\n原话：" + entry.Evidence));
            if (!entry.Resolved && correction && entry.RevisionTargets != null && entry.RevisionTargets.Count > 0)
                learnedEntries.Children.Add(ChatUi.Hint("当前来源会话暂缓使用：" + string.Join("；", entry.RevisionTargets.Select(item => item.Text))));
            if (entry.ManualBefore != null) learnedEntries.Children.Add(ChatUi.Hint("对应的旧手填资料：" + entry.ManualBefore));
            var actions = new WrapPanel();
            if (archived)
            {
                actions.Children.Add(ChatUi.Button("恢复旧版", delegate { TrySave(delegate { session.RestoreProfileVersion(entry.Id); }, "已恢复此画像版本。"); }));
                learnedEntries.Children.Add(actions);
                continue;
            }
            if (!entry.Resolved)
            {
                pending.Add(entry.Id, text);
                var fact = ChatPersonalFact.Parse(entry.Evidence);
                var include = new CheckBox { Content = "批量确认", Margin = new Thickness(0, 4, 7, 4),
                    IsChecked = fact != null && fact.Field == entry.Field && fact.Value == entry.Text };
                selected.Add(entry.Id, include); actions.Children.Add(include);
            }
            actions.Children.Add(ChatUi.Button(entry.Active ? "保存修改" : correction ? "确认画像更正" : "确认画像", delegate
                { TrySave(delegate { session.ResolveProfileEntry(entry.Id, text.Text, true); }, "画像资料已保存。"); }, true));
            actions.Children.Add(ChatUi.Button(entry.Active ? "撤回画像" : "忽略画像", delegate
                { TrySave(delegate { session.ResolveProfileEntry(entry.Id, null, false); }, "已撤回或忽略该条资料。"); }));
            learnedEntries.Children.Add(actions);
        }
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
