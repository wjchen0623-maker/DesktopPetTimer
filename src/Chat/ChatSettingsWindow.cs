using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

internal sealed class ChatSettingsWindow : Window
{
    private readonly TextBox address, modelName, persona, rounds, hideSeconds, timeout;
    private readonly PasswordBox key;
    private readonly ComboBox mode, availableModels, openingDepth, modelSource;
    private readonly TextBlock status, connectionHint;
    private readonly DockPanel credentialsRow;
    private readonly ChatSettingsTabs tabs;
    private readonly Button fetch, test;
    private readonly CheckBox proactiveEnabled, defaultUseProfile, personalizedOpenings;
    private readonly CheckBox adaptiveTiming, recentOpenings, gentlePacing;
    private readonly CheckBox reminderTopics, historyTopics, modelGreetings;
    private readonly CheckBox streamReplies;
    private readonly Dictionary<string, CheckBox> proactiveTopics = new Dictionary<string, CheckBox>();
    private readonly TextBox proactiveInterval, proactiveLimit, quietStart, quietEnd, customTopic;
    private IChatModelClient modelClient;
    private ChatSession activeSession;
    private readonly Dictionary<ChatCharacter, string> drafts = new Dictionary<ChatCharacter, string>();
    private readonly Button saveButton;
    internal bool Saved { get; private set; }
    private CancellationTokenSource operation;
    private bool closed;
    private int displayedSource;
    private readonly ConnectionDraft[] connections;

    private sealed class ConnectionDraft
    {
        internal string Address, Model, Timeout, Key;
        internal bool Stream;
    }

    internal ChatSettingsWindow(ChatSession session, IChatModelClient modelClient)
    {
        var settings = session.Settings;
        activeSession = session;
        this.modelClient = modelClient;
        Title = "聊天设置 · " + session.Character.Name;
        Width = 500;
        Height = 570;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var layout = new DockPanel { Margin = new Thickness(18, 10, 18, 12) };
        DialogTheme.Apply(this, layout, compact: true, scrollBody: false);
        ChatUi.Resources(this, false);
        var connection = new StackPanel();
        var credentials = new StackPanel();
        var model = new StackPanel();
        var request = new StackPanel();
        var privacy = new StackPanel();
        var body = new StackPanel();
        var proactivePage = new StackPanel();
        var proactiveOptions = new StackPanel();
        var library = new StackPanel { Visibility = Visibility.Collapsed };
        proactivePage.Children.Add(proactiveOptions);
        proactivePage.Children.Add(library);
        var pages = new Grid();
        AddPage(pages, ChatSettingsPage.Connection, SpaceGroups(connection, credentials, model, request, privacy));
        AddPage(pages, ChatSettingsPage.Dialogue, body);
        AddPage(pages, ChatSettingsPage.Proactive, proactivePage);
        status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        tabs = new ChatSettingsTabs(session.LoadSettingsTabOrder(), delegate(ChatSettingsPage selected)
        {
            if (operation == null) status.Text = "";
            library.Visibility = Visibility.Collapsed;
            proactiveOptions.Visibility = Visibility.Visible;
            foreach (ScrollViewer page in pages.Children)
                page.Visibility = (ChatSettingsPage)page.Tag == selected ? Visibility.Visible : Visibility.Collapsed;
        }, delegate(string[] order)
        {
            try { activeSession.SaveSettingsTabOrder(order); }
            catch (IOException) { status.Text = "标签顺序未能保存，请检查聊天数据目录是否可写。"; }
            catch (UnauthorizedAccessException) { status.Text = "标签顺序未能保存，请检查聊天数据目录的访问权限。"; }
        });
        tabs.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(tabs, Dock.Top);
        layout.Children.Add(tabs);
        var footer = new DockPanel { Margin = new Thickness(3, 8, 3, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        saveButton = ChatUi.Button("保存设置", Save, true);
        saveButton.Width = 146;
        saveButton.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(saveButton, Dock.Right);
        footer.Children.Add(saveButton);
        status.FontSize = 12;
        status.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(status);
        layout.Children.Add(footer);
        layout.Children.Add(pages);
        SizeChanged += delegate
        {
            bool shortScreen = ActualHeight < 562;
            layout.Margin = new Thickness(18, shortScreen ? 4 : 10, 18, shortScreen ? 5 : 12);
            tabs.Margin = new Thickness(0, 0, 0, shortScreen ? 4 : 8);
            footer.Margin = new Thickness(3, shortScreen ? 4 : 8, 3, 0);
        };

        var local = settings.LocalModel ?? new ChatLocalModelSettings();
        connections = new[] {
            new ConnectionDraft { Address = settings.ServiceUrl, Model = settings.Model, Key = settings.ThirdPartyApiKey,
                Timeout = settings.TimeoutSeconds.ToString(), Stream = settings.StreamReplies },
            new ConnectionDraft { Address = local.ServiceUrl, Model = local.Model, Timeout = local.TimeoutSeconds.ToString(), Stream = local.StreamReplies }
        };
        modelSource = new ComboBox { ItemsSource = new[] { "第三方 API", "本机模型" }, SelectedIndex = settings.UseLocalModel ? 1 : 0,
            ToolTip = "所有角色共用选中的模型来源，保存后生效。" };
        System.Windows.Automation.AutomationProperties.SetName(modelSource, "模型来源");
        Row(connection, "模型来源", modelSource);
        address = Field("接口地址", "");
        Row(connection, "接口地址", address);
        connectionHint = ChatUi.Hint("");
        connection.Children.Add(connectionHint);
        key = new PasswordBox { Height = 36, MaxLength = 4096 };
        System.Windows.Automation.AutomationProperties.SetName(key, "API Key");
        credentialsRow = Row(credentials, "API Key", key);
        modelName = Field("模型名称", "");
        fetch = ChatUi.Button("获取模型列表", delegate { RunConnection(false); });
        test = ChatUi.Button("测试对话", delegate { RunConnection(true); });
        Row(model, "模型名称", modelName);
        test.ToolTip = "向接口发送一条简短的测试请求。";
        Row(model, null, ChatUi.Hint("也可手动填写模型名称。"), fetch, test);
        availableModels = new ComboBox { Visibility = Visibility.Collapsed, Margin = new Thickness(90, 6, 0, 0) };
        availableModels.SelectionChanged += delegate { if (availableModels.SelectedItem != null) modelName.Text = (string)availableModels.SelectedItem; };
        model.Children.Add(availableModels);
        timeout = Field("请求超时（秒）", "");
        timeout.MaxLength = 3;
        NumberInputKeys.Step(timeout, 10, 180);
        timeout.Width = 88;
        timeout.HorizontalAlignment = HorizontalAlignment.Left;
        timeout.ToolTip = "等待模型回复的最长时间，可填 10–180 秒。";
        streamReplies = new CheckBox { Content = "流式回复（接口需支持 SSE）" };
        Row(request, "超时（秒）", timeout, streamReplies);
        Divider(privacy, compact: true);
        privacy.Children.Add(ChatUi.Hint("接口会收到输入与授权上下文，切换后仍可携带近期内容。需隔开历史请新建独立对话。第三方密钥加密保存。"));
        ShowConnection(modelSource.SelectedIndex);
        modelSource.SelectionChanged += delegate
        {
            if (modelSource.SelectedIndex < 0 || modelSource.SelectedIndex == displayedSource) return;
            CaptureConnection();
            CancelConnectionCheck();
            ShowConnection(modelSource.SelectedIndex);
        };

        var reset = ChatUi.Button("恢复默认人设", delegate { persona.Text = activeSession.Character.BundledPersona; });
        AddHeading(body, "默认性格 · 当前角色", reset);
        persona = ChatUi.Input(session.DefaultPersona, true, 124);
        persona.MaxLength = ChatSettings.PersonaLimit;
        System.Windows.Automation.AutomationProperties.SetName(persona, "默认性格");
        body.Children.Add(persona);
        Divider(body);
        defaultUseProfile = new CheckBox { Content = "默认在聊天中使用用户画像", IsChecked = settings.DefaultUseUserProfile,
            ToolTip = "跟随全局的会话会立即采用保存后的设置。" };
        AddHeading(body, "对话偏好 · 全局", defaultUseProfile);
        mode = new ComboBox { ItemsSource = new[] { "气泡聊天 · 跟随人物", "完整聊天窗口" }, SelectedIndex = settings.FullWindow ? 1 : 0 };
        Row(body, "显示模式", mode);
        var numbers = Columns(2, 156);
        numbers.Margin = new Thickness(0, 14, 0, 0);
        rounds = AddNumber(numbers, "携带历史（轮）", settings.HistoryRounds);
        hideSeconds = AddNumber(numbers, "回复停留（秒）", settings.AutoHideSeconds);
        NumberInputKeys.Connect(rounds, hideSeconds);
        NumberInputKeys.Step(rounds, 0, 20);
        NumberInputKeys.Step(hideSeconds, 0, 600);
        rounds.ToolTip = "每次发给模型的近期对话，可填 0–20 轮。";
        body.Children.Add(numbers);
        var keepReply = ChatUi.Button("一直显示", delegate { hideSeconds.Text = "0"; });
        keepReply.ToolTip = "把回复停留时间设为 0，保存后生效";
        Row(body, null, ChatUi.Hint("填 0 一直显示，填 1–600 秒自动收起。鼠标停留或选中文字时暂停计时。"), keepReply);

        var proactive = settings.Proactive;
        proactiveEnabled = new CheckBox { Content = "开启桌宠主动搭话 · 全局", IsChecked = proactive.Enabled, Margin = new Thickness(0, 4, 0, 2) };
        var libraryPanel = new ChatTopicLibraryPanel(session.TopicLibrary, this);
        bool libraryOpened = false;
        var libraryButton = ChatUi.Button("话题素材库", delegate
        {
            if (!libraryOpened) { libraryPanel.Refresh(); libraryOpened = true; }
            proactiveOptions.Visibility = Visibility.Collapsed;
            library.Visibility = Visibility.Visible;
            library.BringIntoView(new Rect(0,0,1,1));
        });
        AddHeading(library, "话题素材库", ChatUi.Button("返回主动搭话", delegate { tabs.Select(ChatSettingsPage.Proactive); }));
        library.Children.Add(libraryPanel);
        Row(proactiveOptions, null, proactiveEnabled, libraryButton);
        proactiveOptions.Children.Add(ChatUi.Hint("会消耗 API 额度，失败或取消也计次。免打扰起止相同则关闭。"));
        var frequency = Columns(4, 102);
        proactiveInterval = AddNumber(frequency, "空闲间隔（分）", proactive.IntervalMinutes);
        proactiveLimit = AddNumber(frequency, "每日上限（次）", proactive.DailyLimit);
        quietStart = AddNumber(frequency, "免打扰开始（时）", proactive.QuietStartHour);
        quietEnd = AddNumber(frequency, "免打扰结束（时）", proactive.QuietEndHour);
        NumberInputKeys.Connect(proactiveInterval, proactiveLimit, quietStart, quietEnd);
        NumberInputKeys.Step(proactiveInterval, 5, 720);
        NumberInputKeys.Step(proactiveLimit, 1, 12);
        NumberInputKeys.Step(quietStart, 0, 23);
        NumberInputKeys.Step(quietEnd, 0, 23);
        quietStart.ToolTip = quietEnd.ToolTip = "按本地时间设置，填 0–23 时，起止相同时关闭免打扰。";
        proactiveOptions.Children.Add(frequency);
        Divider(proactiveOptions, true);
        var preferences = Columns(2, 208);
        var context = new StackPanel();
        var reminders = new StackPanel();
        preferences.Children.Add(context);
        preferences.Children.Add(reminders);
        proactiveOptions.Children.Add(preferences);
        context.Children.Add(new TextBlock { Text = "个性化搭话", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 3) });
        personalizedOpenings = Option(context, "参考已授权画像、记忆与反馈", proactive.PersonalizedOpenings);
        adaptiveTiming = Option(context, "按近 28 天聊天时段搭话", proactive.AdaptiveTiming);
        recentOpenings = Option(context, "参考本会话最近两轮聊天", proactive.UseRecentConversationForOpenings);
        gentlePacing = Option(context, "根据回应自动降低打扰频率", proactive.GentlePacing);
        gentlePacing.ToolTip = "接受或主动聊天后重新计时；连续稍后、忽略或拒绝时加长等待，跨角色和重启生效。";
        reminders.Children.Add(new TextBlock { Text = "日程话题", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 3) });
        reminderTopics = Option(reminders, "允许聊天提到临近的日程", settings.ReminderTopics);
        reminderTopics.ToolTip = "在事件临近且未确认时邀请你聊聊这件事。";
        System.Windows.Automation.AutomationProperties.SetName(reminderTopics, "允许聊天提到日程");
        historyTopics = Option(reminders, "回访昨天未确认完成的日程", settings.ReminderHistoryTopics);
        modelGreetings = Option(reminders, "为已授权日程生成 AI 问候", settings.ReminderModelGreetings);
        modelGreetings.ToolTip = "只为单独授权的日程发送标题、时段和询问类型。日程问候仅在本地回看，不随普通聊天发送。";
        Divider(proactiveOptions, true);
        openingDepth = new ComboBox { ItemsSource = new[] { "轻松易答", "均衡（默认）", "进一步探讨" },
            SelectedIndex = proactive.OpeningDepth, Width = 114 };
        System.Windows.Automation.AutomationProperties.SetName(openingDepth, "主动搭话内容深度");
        openingDepth.ToolTip = "选择话题深入程度；进一步探讨会优先机制、证据和观点比较。";
        var depthChoice = new StackPanel { Orientation = Orientation.Horizontal };
        depthChoice.Children.Add(new TextBlock { Text = "深度", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        depthChoice.Children.Add(openingDepth);
        var previewButton = ChatUi.Button("预览搭话", delegate
        {
            try
            {
                var draft = ReadProactive();
                draft.Validate(reminderTopics.IsChecked == true || historyTopics.IsChecked == true);
                var plan = activeSession.PlanOpening(draft, null);
                string preview = plan == null ? "当前会话暂停，或暂时没有适合的已选话题。" :
                    plan.Topic.Label + " · " + (plan.Subject ?? "自然开场") + "\n依据：" + plan.Source + "\n角度：" + plan.AngleGuide;
                DialogTheme.Message(this, "下一次普通搭话预览", preview);
            }
            catch (ChatException error) { status.Text = error.Message; }
        });
        previewButton.ToolTip = "本机预览下一次普通搭话主题，不调用模型。";
        AddHeading(proactiveOptions, "话题偏好", depthChoice, previewButton);
        var topics = Columns(3, 140);
        foreach (var topic in ChatTopic.All)
        {
            var choice = Option(topics, topic.Label, proactive.Topics.Contains(topic.Id));
            proactiveTopics.Add(topic.Id, choice);
        }
        proactiveOptions.Children.Add(topics);
        customTopic = Field("自定义话题内容", proactive.CustomTopic);
        customTopic.MaxLength = ChatTopic.CustomLimit;
        var customRow = Row(proactiveOptions, "话题内容", customTopic);
        var customChoice = proactiveTopics[ChatTopic.CustomId];
        customRow.Visibility = customChoice.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        customChoice.Checked += delegate { customRow.Visibility = Visibility.Visible; };
        customChoice.Unchecked += delegate { customRow.Visibility = Visibility.Collapsed; };
        Closed += delegate { closed = true; if (operation != null) operation.Cancel(); };
    }

    // Give spare height to the gaps. They shrink first when the model picker appears.
    private static Grid SpaceGroups(params FrameworkElement[] groups)
    {
        var grid = new Grid();
        foreach (var group in groups)
        {
            if (grid.Children.Count > 0) grid.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(group, grid.RowDefinitions.Count);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.Children.Add(group);
        }
        return grid;
    }

    private static void AddPage(Grid pages, ChatSettingsPage id, FrameworkElement content)
    {
        content.Margin = new Thickness(3, 0, 6, 2);
        pages.Children.Add(new ScrollViewer { Tag = id, Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
    }

    private static void Divider(Panel panel, bool compact = false)
    {
        var line = new Border { Height = 1, Margin = new Thickness(0, compact ? 6 : 11, 0, compact ? 4 : 6) };
        line.SetResourceReference(Border.BackgroundProperty, "Outline");
        panel.Children.Add(line);
    }

    private static UniformGrid Columns(int count, double minimum)
    {
        var grid = new UniformGrid { Columns = count };
        grid.SizeChanged += delegate { grid.Columns = Math.Max(1, Math.Min(count, (int)(grid.ActualWidth / minimum))); };
        return grid;
    }

    private static CheckBox Option(Panel parent, string label, bool value)
    {
        var option = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
            IsChecked = value, FontSize = 13, Margin = new Thickness(0, 2, 4, 2) };
        System.Windows.Automation.AutomationProperties.SetName(option, label);
        parent.Children.Add(option);
        return option;
    }

    private static void AddHeading(Panel panel, string text, params FrameworkElement[] actions)
    {
        Row(panel, null, new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 3) }, actions);
    }

    private static DockPanel Row(Panel panel, string label, FrameworkElement field, params FrameworkElement[] actions)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        if (label != null) row.Children.Add(new TextBlock { Text = label, Width = 90, VerticalAlignment = VerticalAlignment.Center });
        foreach (var action in actions.Reverse())
        {
            action.Margin = new Thickness(8, 0, 0, 0);
            action.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
        }
        row.Children.Add(field);
        panel.Children.Add(row);
        return row;
    }

    private static TextBox Field(string label, string value)
    {
        var field = ChatUi.Input(value, false, 36);
        System.Windows.Automation.AutomationProperties.SetName(field, label);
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

    internal void BindCharacter(ChatSession next, IChatModelClient client)
    {
        if (activeSession == next) return;
        CancelConnectionCheck();
        if (persona.Text != activeSession.DefaultPersona) drafts[activeSession.Character] = persona.Text;
        activeSession = next;
        modelClient = client;
        Title = "聊天设置 · " + next.Character.Name;
        // Every new session describes its character with a fresh object. Match drafts by stable ID.
        var previous = drafts.Keys.FirstOrDefault(c => c.Id == next.Character.Id);
        persona.Text = previous == null ? next.DefaultPersona : drafts[previous];
        if (previous != null) drafts.Remove(previous);
        persona.ScrollToHome();
        status.Text = "";
        saveButton.Content = drafts.Count == 0 ? "保存设置" : "保存全部设置";
        saveButton.ToolTip = drafts.Count == 0 ? null : "同时保存其他角色的人设修改：" +
            string.Join("、", drafts.Keys.Select(c => c.Name));
    }

    private void CaptureConnection()
    {
        connections[displayedSource] = new ConnectionDraft { Address = address.Text.Trim(), Model = modelName.Text.Trim(),
            Key = displayedSource == 0 ? key.Password.Trim() : null, Timeout = timeout.Text, Stream = streamReplies.IsChecked == true };
    }

    private void ShowConnection(int source)
    {
        displayedSource = source;
        var fields = connections[source];
        availableModels.ItemsSource = null;
        availableModels.Visibility = Visibility.Collapsed;
        address.Text = fields.Address ?? "";
        key.Password = fields.Key ?? "";
        modelName.Text = fields.Model ?? "";
        timeout.Text = fields.Timeout;
        streamReplies.IsChecked = fields.Stream;
        credentialsRow.Visibility = source == 0 ? Visibility.Visible : Visibility.Collapsed;
        connectionHint.Text = source == 0 ? "可填服务商的 /v1 地址或完整的 …/chat/completions 地址。" :
            "请填写已启动服务的回环地址，例如 http://127.0.0.1:1234/v1。";
        status.Text = "";
    }

    private void CancelConnectionCheck()
    {
        var previous = operation;
        operation = null;
        if (previous != null) previous.Cancel();
        fetch.IsEnabled = test.IsEnabled = true;
    }

    private ChatSettings ReadConnection(bool both = false)
    {
        CaptureConnection();
        var settings = new ChatSettings { LocalModel = new ChatLocalModelSettings() };
        if (both) ApplyConnectionDraft(settings, 1 - displayedSource, true);
        ApplyConnectionDraft(settings, displayedSource, false);
        return settings;
    }

    private void ApplyConnectionDraft(ChatSettings settings, int source, bool other)
    {
        var fields = connections[source];
        int seconds;
        try
        {
            if (!int.TryParse(fields.Timeout, out seconds)) throw new ChatException("请求超时需要填写整数。");
            settings.UseLocalModel = source == 1;
            if (settings.UseLocalModel)
                settings.LocalModel = new ChatLocalModelSettings { ServiceUrl = fields.Address, Model = fields.Model,
                    TimeoutSeconds = seconds, StreamReplies = fields.Stream };
            else
            {
                settings.ServiceUrl = fields.Address;
                settings.ThirdPartyApiKey = fields.Key;
                settings.Model = fields.Model;
                settings.TimeoutSeconds = seconds;
                settings.StreamReplies = fields.Stream;
            }
            settings.ValidateConnection(false);
        }
        catch (ChatException)
        {
            if (other) modelSource.SelectedIndex = source;
            throw;
        }
    }

    private ChatSettings Read()
    {
        var page = ChatSettingsPage.Connection;
        try
        {
            var settings = ReadConnection(true);
            page = ChatSettingsPage.Dialogue;
            int history, hide;
            if (!int.TryParse(string.IsNullOrWhiteSpace(rounds.Text) ? "0" : rounds.Text, out history) ||
                !int.TryParse(string.IsNullOrWhiteSpace(hideSeconds.Text) ? "0" : hideSeconds.Text, out hide))
                throw new ChatException("历史轮数和停留时间需要填写整数。");
            settings.HistoryRounds = history;
            settings.AutoHideSeconds = hide;
            settings.Persona = activeSession.Settings.Persona;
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
            GentlePacing = gentlePacing.IsChecked == true,
            OpeningDepth = openingDepth.SelectedIndex,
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
            cancellation.CancelAfter(TimeSpan.FromSeconds(settings.ActiveTimeout));
            if (conversation)
            {
                var messages = new[] { new ChatMessage("user", "请只回复：连接成功。") };
                var streaming = modelClient as IStreamingChatModelClient;
                if (settings.ActiveStreaming && streaming != null) await streaming.ReplyStreamingAsync(settings, messages, null, cancellation.Token);
                else await modelClient.ReplyAsync(settings, messages, cancellation.Token);
                if (!closed && operation == cancellation) status.Text = "连接成功，点击保存后生效。";
            }
            else
            {
                IList<string> models = await modelClient.ModelsAsync(settings, cancellation.Token);
                if (closed || operation != cancellation) return;
                availableModels.ItemsSource = models;
                availableModels.Visibility = models.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                status.Text = models.Count > 0 ? "已获取模型，请从列表中选择，或手动填写名称。" : "没有获取到模型，请手动填写名称。";
            }
        }
        catch (OperationCanceledException) { if (!closed && operation == cancellation) status.Text = "请求已取消或超时，请检查接口后重试。"; }
        catch (Exception e) { if (!closed && operation == cancellation) status.Text = e is ChatException ? e.Message : "连接未能完成，请检查接口设置。"; }
        finally
        {
            if (operation == cancellation)
            {
                operation = null;
                if (!closed) fetch.IsEnabled = test.IsEnabled = true;
            }
            cancellation.Dispose();
        }
    }

    private void Save()
    {
        try { activeSession.SaveSettings(Read(), persona.Text, drafts); Saved = true; Close(); }
        catch (Exception e) { status.Text = e is ChatException ? e.Message : "设置未能保存，请检查数据目录是否可写。"; }
    }
}
