using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatSettingsWindow : Window
{
    private readonly TextBox address, modelName, persona, rounds, hideSeconds, timeout;
    private readonly PasswordBox key;
    private readonly ComboBox mode, availableModels;
    private readonly TextBlock status;
    private readonly ChatSettingsTabs tabs;
    private readonly Button fetch, test;
    private readonly CheckBox proactiveEnabled, defaultUseProfile, personalizedOpenings;
    private readonly CheckBox adaptiveTiming, recentOpenings;
    private readonly CheckBox reminderTopics, historyTopics, modelGreetings;
    private readonly CheckBox streamReplies;
    private readonly Dictionary<string, CheckBox> proactiveTopics = new Dictionary<string, CheckBox>();
    private readonly TextBox proactiveInterval, proactiveLimit, quietStart, quietEnd, customTopic;
    private readonly IChatModelClient modelClient;
    private readonly Action<ChatSettings, string> save;
    private readonly string legacyPersona;
    private CancellationTokenSource operation;
    private bool closed;

    internal ChatSettingsWindow(ChatSession session, IChatModelClient modelClient, Action<ChatSettings, string> save)
    {
        var settings = session.Settings;
        var character = session.Character;
        this.modelClient = modelClient;
        this.save = save;
        legacyPersona = settings.Persona;
        Title = "聊天设置 · " + character.Name;
        Width = 500;
        Height = Math.Min(610, SystemParameters.WorkArea.Height - 24);
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var layout = new DockPanel { Margin = new Thickness(18, 12, 18, 14) };
        DialogTheme.Apply(this, layout, scrollBody: false);
        ChatUi.Resources(this, false);
        var connection = new StackPanel();
        var body = new StackPanel();
        var proactiveOptions = new StackPanel();
        var pages = new Grid();
        AddPage(pages, ChatSettingsPage.Connection, connection);
        AddPage(pages, ChatSettingsPage.Dialogue, body);
        AddPage(pages, ChatSettingsPage.Proactive, proactiveOptions);
        status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        tabs = new ChatSettingsTabs(session.LoadSettingsTabOrder(), delegate(ChatSettingsPage selected)
        {
            foreach (ScrollViewer page in pages.Children)
                page.Visibility = (ChatSettingsPage)page.Tag == selected ? Visibility.Visible : Visibility.Collapsed;
        }, delegate(string[] order)
        {
            try { session.SaveSettingsTabOrder(order); }
            catch (IOException) { status.Text = "标签顺序未能保存，请检查聊天数据目录是否可写。"; }
            catch (UnauthorizedAccessException) { status.Text = "标签顺序未能保存，请检查聊天数据目录的访问权限。"; }
        });
        tabs.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(tabs, Dock.Top);
        layout.Children.Add(tabs);
        var footer = new StackPanel { Margin = new Thickness(3, 6, 3, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        footer.Children.Add(status);
        var saveButton = ChatUi.Button("保存设置", Save, true);
        saveButton.Margin = new Thickness(0, 4, 0, 0);
        footer.Children.Add(saveButton);
        layout.Children.Add(footer);
        layout.Children.Add(pages);
        connection.Children.Add(ChatUi.Hint("所有角色共用此连接。支持 Chat Completions 兼容接口。"));
        address = AddField(connection, "接口地址", settings.ServiceUrl, 40);
        connection.Children.Add(ChatUi.Hint("可填 https://服务商地址/v1，或完整的 …/chat/completions 地址。"));
        connection.Children.Add(new TextBlock { Text = "API Key", Margin = new Thickness(0, 4, 0, 5) });
        key = new PasswordBox { Password = settings.ApiKey ?? "", Height = 40, MaxLength = 4096 };
        System.Windows.Automation.AutomationProperties.SetName(key, "API Key");
        connection.Children.Add(key);
        modelName = AddField(connection, "模型名称", settings.Model, 40);
        var connectionActions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        fetch = ChatUi.Button("获取模型列表", delegate { RunConnection(false); });
        test = ChatUi.Button("测试对话", delegate { RunConnection(true); });
        connectionActions.Children.Add(fetch);
        connectionActions.Children.Add(test);
        connection.Children.Add(connectionActions);
        availableModels = new ComboBox { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        availableModels.SelectionChanged += delegate { if (availableModels.SelectedItem != null) modelName.Text = (string)availableModels.SelectedItem; };
        connection.Children.Add(availableModels);
        connection.Children.Add(ChatUi.Hint("模型列表不可用时可手动填写。测试对话会向接口发送一条简短请求。"));
        timeout = AddNumber(connection, "请求超时（秒）", settings.TimeoutSeconds);
        streamReplies = new CheckBox { Content = "流式回复（接口需支持 SSE）", IsChecked = settings.StreamReplies };
        connection.Children.Add(streamReplies);
        timeout.ToolTip = "等待模型回复的最长时间，可填 10–180 秒。";
        connection.Children.Add(ChatUi.Hint("本次输入、人设、近期记录及电脑时间/时区会发送到配置的接口。聊天记录保存在本机，密钥由当前 Windows 用户加密保存。"));
        AddHeading(body, "默认性格 · 当前角色");
        persona = ChatUi.Input(session.DefaultPersona, true, 110);
        persona.MaxLength = ChatSettings.PersonaLimit;
        System.Windows.Automation.AutomationProperties.SetName(persona, "默认性格");
        body.Children.Add(persona);
        var reset = ChatUi.Button("恢复默认人设", delegate { persona.Text = character.BundledPersona; });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 6, 0, 10);
        body.Children.Add(reset);
        AddHeading(body, "用户画像 · 全局");
        defaultUseProfile = new CheckBox { Content = "默认在聊天中使用用户画像", IsChecked = settings.DefaultUseUserProfile };
        body.Children.Add(defaultUseProfile);
        body.Children.Add(ChatUi.Hint("跟随全局的会话会立即采用保存后的设置。"));
        AddHeading(body, "对话显示 · 全局");
        mode = new ComboBox { ItemsSource = new[] { "气泡聊天 · 跟随人物", "完整聊天窗口" }, SelectedIndex = settings.FullWindow ? 1 : 0 };
        body.Children.Add(mode);
        var numbers = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0) };
        rounds = AddNumber(numbers, "携带历史（轮）", settings.HistoryRounds);
        hideSeconds = AddNumber(numbers, "回复停留（秒）", settings.AutoHideSeconds);
        rounds.ToolTip = "每次发给模型的近期对话，可填 0–20 轮。";
        body.Children.Add(numbers);
        var replyDisplay = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var keepReply = ChatUi.Button("一直显示", delegate { hideSeconds.Text = "0"; });
        keepReply.VerticalAlignment = VerticalAlignment.Center;
        keepReply.ToolTip = "把回复停留时间设为 0，保存后生效";
        DockPanel.SetDock(keepReply, Dock.Right);
        replyDisplay.Children.Add(keepReply);
        replyDisplay.Children.Add(ChatUi.Hint("回复填 0 一直显示，填 1–600 秒自动收起。\n鼠标停留或选中文字时暂停计时。"));
        body.Children.Add(replyDisplay);
        var proactive = settings.Proactive;
        proactiveEnabled = new CheckBox { Content = "开启桌宠主动搭话 · 全局", IsChecked = proactive.Enabled, Margin = new Thickness(0, 4, 0, 2) };
        proactiveOptions.Children.Add(proactiveEnabled);
        personalizedOpenings = new CheckBox { Content = "结合已授权画像、记忆及搭话反馈", IsChecked = proactive.PersonalizedOpenings };
        proactiveOptions.Children.Add(personalizedOpenings);
        adaptiveTiming = new CheckBox { Content = "参考本机近28天的聊天时段调节空闲搭话", IsChecked = proactive.AdaptiveTiming };
        proactiveOptions.Children.Add(adaptiveTiming);
        recentOpenings = new CheckBox { Content = "允许搭话参考本会话最近两轮普通聊天", IsChecked = proactive.UseRecentConversationForOpenings };
        proactiveOptions.Children.Add(recentOpenings);
        reminderTopics = new CheckBox
        {
            Content = "允许聊天提到临近的日程",
            IsChecked = settings.ReminderTopics,
            Margin = new Thickness(0, 2, 0, 2)
        };
        reminderTopics.ToolTip = "在事件临近且未确认时邀请你聊聊这件事。";
        System.Windows.Automation.AutomationProperties.SetName(reminderTopics, "允许聊天提到日程");
        proactiveOptions.Children.Add(reminderTopics);
        historyTopics = new CheckBox { Content = "回访昨天结束、完成情况未确认的日程", IsChecked = settings.ReminderHistoryTopics };
        modelGreetings = new CheckBox { Content = "允许模型为单独授权的日程生成问候", IsChecked = settings.ReminderModelGreetings };
        proactiveOptions.Children.Add(historyTopics);
        proactiveOptions.Children.Add(modelGreetings);
        proactiveOptions.Children.Add(ChatUi.Hint("开启后，空闲时会发起模型请求，可能消耗 API 额度。失败及取消的尝试也计入每日请求上限。"));
        var frequency = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 5, 0, 6) };
        proactiveInterval = AddNumber(frequency, "空闲间隔（分）", proactive.IntervalMinutes);
        proactiveLimit = AddNumber(frequency, "每天最多请求（次）", proactive.DailyLimit);
        quietStart = AddNumber(frequency, "免打扰开始（时）", proactive.QuietStartHour);
        quietEnd = AddNumber(frequency, "免打扰结束（时）", proactive.QuietEndHour);
        proactiveOptions.Children.Add(frequency);
        proactiveOptions.Children.Add(ChatUi.Hint("免打扰按电脑本地时间计算。开始和结束设为同一小时可关闭免打扰。"));
        var topics = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var topic in ChatTopic.All)
        {
            var choice = new CheckBox { Content = topic.Label, IsChecked = proactive.Topics.Contains(topic.Id), Margin = new Thickness(0, 4, 6, 4) };
            proactiveTopics.Add(topic.Id, choice);
            topics.Children.Add(choice);
        }
        proactiveOptions.Children.Add(topics);
        customTopic = AddField(proactiveOptions, "自定义话题内容", proactive.CustomTopic, 38);
        customTopic.MaxLength = ChatTopic.CustomLimit;
        var libraryPanel = new ChatTopicLibraryPanel(session.TopicLibrary, this) { Visibility = Visibility.Collapsed };
        bool libraryOpened = false;
        var libraryButton = ChatUi.Button("话题素材库", delegate
        {
            if (libraryPanel.Visibility == Visibility.Visible) libraryPanel.Visibility = Visibility.Collapsed;
            else
            {
                if (!libraryOpened) { libraryPanel.Refresh(); libraryOpened = true; }
                libraryPanel.Visibility = Visibility.Visible;
            }
        });
        libraryButton.HorizontalAlignment = HorizontalAlignment.Left;
        libraryButton.Margin = new Thickness(0, 8, 0, 6);
        proactiveOptions.Children.Add(libraryButton);
        proactiveOptions.Children.Add(libraryPanel);
        Closed += delegate { closed = true; if (operation != null) operation.Cancel(); };
    }

    private static void AddPage(Grid pages, ChatSettingsPage id, StackPanel content)
    {
        content.Margin = new Thickness(3, 0, 6, 2);
        pages.Children.Add(new ScrollViewer { Tag = id, Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
    }

    private static void AddHeading(Panel panel, string text)
    {
        panel.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 7) });
    }

    private static TextBox AddField(Panel panel, string label, string value, double height)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 7, 0, 5) });
        var field = ChatUi.Input(value, false, height);
        System.Windows.Automation.AutomationProperties.SetName(field, label);
        panel.Children.Add(field);
        return field;
    }
    private static TextBox AddNumber(Panel panel, string label, int value)
    {
        var column = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        column.Children.Add(new TextBlock { Text = label, FontSize = 12, Margin = new Thickness(0, 0, 0, 5) });
        var field = ChatUi.Input(value.ToString(), false, 38);
        field.MaxLength = 3;
        System.Windows.Automation.AutomationProperties.SetName(field, label);
        column.Children.Add(field);
        panel.Children.Add(column);
        return field;
    }

    private ChatSettings ReadConnection()
    {
        int seconds;
        if (!int.TryParse(timeout.Text, out seconds)) throw new ChatException("请求超时需要填写整数。");
        var settings = new ChatSettings { ServiceUrl = address.Text.Trim(), ApiKey = key.Password.Trim(), Model = modelName.Text.Trim(),
            TimeoutSeconds = seconds, StreamReplies = streamReplies.IsChecked == true };
        settings.ValidateConnection(false);
        return settings;
    }

    private ChatSettings Read()
    {
        var page = ChatSettingsPage.Connection;
        try
        {
            var settings = ReadConnection();
            page = ChatSettingsPage.Dialogue;
            int history, hide;
            if (!int.TryParse(string.IsNullOrWhiteSpace(rounds.Text) ? "0" : rounds.Text, out history) ||
                !int.TryParse(string.IsNullOrWhiteSpace(hideSeconds.Text) ? "0" : hideSeconds.Text, out hide))
                throw new ChatException("历史轮数和停留时间需要填写整数。");
            settings.HistoryRounds = history;
            settings.AutoHideSeconds = hide;
            settings.Persona = legacyPersona;
            settings.FullWindow = mode.SelectedIndex == 1;
            settings.DefaultUseUserProfile = defaultUseProfile.IsChecked == true;
            settings.ValidateDialogue();
            page = ChatSettingsPage.Proactive;
            settings.ReminderTopics = reminderTopics.IsChecked == true;
            settings.ReminderHistoryTopics = historyTopics.IsChecked == true;
            settings.ReminderModelGreetings = modelGreetings.IsChecked == true;
            settings.Proactive = ReadProactive();
            settings.Proactive.Validate(settings.ReminderTopics || settings.ReminderHistoryTopics);
            return settings;
        }
        catch (ChatException) { tabs.Select(page); throw; }
    }

    private ChatProactiveSettings ReadProactive()
    {
        int interval, limit, start, end;
        if (!int.TryParse(proactiveInterval.Text, out interval) || !int.TryParse(proactiveLimit.Text, out limit) ||
            !int.TryParse(quietStart.Text, out start) || !int.TryParse(quietEnd.Text, out end))
            throw new ChatException("请用整数填写主动搭话间隔、每日上限和免打扰时段。");
        return new ChatProactiveSettings { Enabled = proactiveEnabled.IsChecked == true, PersonalizedOpenings = personalizedOpenings.IsChecked == true, IntervalMinutes = interval, DailyLimit = limit,
            AdaptiveTiming = adaptiveTiming.IsChecked == true, UseRecentConversationForOpenings = recentOpenings.IsChecked == true,
            QuietStartHour = start, QuietEndHour = end, CustomTopic = customTopic.Text.Trim(),
            Topics = proactiveTopics.Where(item => item.Value.IsChecked == true).Select(item => item.Key).ToArray() };
    }

    private async void RunConnection(bool conversation)
    {
        if (operation != null) return;
        var cancellation = new CancellationTokenSource();
        operation = cancellation;
        fetch.IsEnabled = test.IsEnabled = false;
        status.Text = conversation ? "正在测试对话…" : "正在获取模型列表…";
        try
        {
            ChatSettings settings = ReadConnection();
            cancellation.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
            if (conversation)
            {
                var messages = new[] { new ChatMessage("user", "请只回复：连接成功。") };
                var streaming = modelClient as IStreamingChatModelClient;
                if (settings.StreamReplies && streaming != null) await streaming.ReplyStreamingAsync(settings, messages, null, cancellation.Token);
                else await modelClient.ReplyAsync(settings, messages, cancellation.Token);
                if (!closed) status.Text = "连接成功，模型已返回回复。点击保存后即可开始聊天。";
            }
            else
            {
                IList<string> models = await modelClient.ModelsAsync(settings, cancellation.Token);
                if (closed) return;
                availableModels.ItemsSource = models;
                availableModels.Visibility = models.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                status.Text = models.Count > 0 ? "已获取模型，请从列表中选择，或手动填写名称。" : "没有获取到模型，请手动填写名称。";
            }
        }
        catch (OperationCanceledException) { if (!closed) status.Text = "请求已取消或超时，请检查接口后重试。"; }
        catch (Exception e) { if (!closed) status.Text = e is ChatException ? e.Message : "连接未能完成，请检查接口地址和密钥。"; }
        finally { operation = null; cancellation.Dispose(); if (!closed) fetch.IsEnabled = test.IsEnabled = true; }
    }

    private void Save()
    {
        try { save(Read(), persona.Text); Close(); }
        catch (Exception e) { status.Text = e is ChatException ? e.Message : "设置未能保存，请检查数据目录是否可写。"; }
    }
}
