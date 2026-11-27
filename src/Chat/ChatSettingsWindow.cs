using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed class ChatSettingsWindow : Window
{
    private readonly TextBox address, modelName, persona, rounds, hideSeconds, timeout;
    private readonly PasswordBox key;
    private readonly ComboBox mode, availableModels;
    private readonly TextBlock status;
    private readonly Button fetch, test;
    private readonly IChatModelClient modelClient;
    private readonly Action<ChatSettings> save;
    private CancellationTokenSource operation;
    private bool closed;

    internal ChatSettingsWindow(ChatSettings settings, IChatModelClient modelClient, Action<ChatSettings> save)
    {
        this.modelClient = modelClient;
        this.save = save;
        Title = "聊天设置";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var body = new StackPanel { Margin = new Thickness(22, 14, 22, 20) };
        DialogTheme.Apply(this, body);
        ChatUi.Resources(this, false);
        AddHeading(body, "模型连接");
        body.Children.Add(ChatUi.Hint("兼容 Chat Completions 接口。填写服务地址、API Key 和模型名称。"));
        address = AddField(body, "接口地址", settings.ServiceUrl, 40);
        body.Children.Add(ChatUi.Hint("可填 https://服务商地址/v1，或完整的 …/chat/completions 地址。"));
        body.Children.Add(new TextBlock { Text = "API Key", Margin = new Thickness(0, 4, 0, 5) });
        key = new PasswordBox { Password = settings.ApiKey ?? "", Height = 40, MaxLength = 4096 };
        System.Windows.Automation.AutomationProperties.SetName(key, "API Key");
        body.Children.Add(key);
        modelName = AddField(body, "模型名称", settings.Model, 40);
        var connectionActions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        fetch = ChatUi.Button("获取模型列表", delegate { RunConnection(false); });
        test = ChatUi.Button("测试对话", delegate { RunConnection(true); });
        connectionActions.Children.Add(fetch);
        connectionActions.Children.Add(test);
        body.Children.Add(connectionActions);
        availableModels = new ComboBox { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        availableModels.SelectionChanged += delegate { if (availableModels.SelectedItem != null) modelName.Text = (string)availableModels.SelectedItem; };
        body.Children.Add(availableModels);
        body.Children.Add(ChatUi.Hint("模型列表不可用时可手动填写。测试对话会向接口发送一条简短请求。"));
        AddHeading(body, "人物性格");
        persona = ChatUi.Input(settings.Persona, true, 110);
        System.Windows.Automation.AutomationProperties.SetName(persona, "人物性格");
        body.Children.Add(persona);
        var reset = ChatUi.Button("恢复默认人设", delegate { persona.Text = ChatSettings.DefaultPersona; });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0, 6, 0, 10);
        body.Children.Add(reset);
        AddHeading(body, "对话显示");
        mode = new ComboBox { ItemsSource = new[] { "气泡聊天 · 跟随人物", "完整聊天窗口" }, SelectedIndex = settings.FullWindow ? 1 : 0 };
        body.Children.Add(mode);
        var numbers = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 10, 0, 0) };
        rounds = AddNumber(numbers, "携带历史（轮）", settings.HistoryRounds);
        hideSeconds = AddNumber(numbers, "气泡停留（秒）", settings.AutoHideSeconds);
        timeout = AddNumber(numbers, "请求超时（秒）", settings.TimeoutSeconds);
        body.Children.Add(numbers);
        body.Children.Add(ChatUi.Hint("历史 0–20 轮；气泡 0–600 秒，0 表示常驻；超时 10–180 秒。\n鼠标停留或选中文字时，回复气泡暂停自动收起。"));
        body.Children.Add(ChatUi.Hint("本次输入、人设、近期记录及电脑时间/时区会发送到配置的接口。聊天记录保存在本机，密钥由当前 Windows 用户加密保存。"));
        status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        body.Children.Add(status);
        body.Children.Add(ChatUi.Button("保存设置", Save, true));
        Closed += delegate { closed = true; if (operation != null) operation.Cancel(); };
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

    private ChatSettings Read()
    {
        int history, hide, seconds;
        if (!int.TryParse(string.IsNullOrWhiteSpace(rounds.Text) ? "0" : rounds.Text, out history) ||
            !int.TryParse(string.IsNullOrWhiteSpace(hideSeconds.Text) ? "0" : hideSeconds.Text, out hide) ||
            !int.TryParse(timeout.Text, out seconds)) throw new ChatException("历史轮数、停留时间和超时需要填写整数。");
        var settings = new ChatSettings { ServiceUrl = address.Text.Trim(), ApiKey = key.Password.Trim(), Model = modelName.Text.Trim(),
            Persona = persona.Text.Trim(), HistoryRounds = history, AutoHideSeconds = hide, TimeoutSeconds = seconds, FullWindow = mode.SelectedIndex == 1 };
        settings.Validate(false);
        return settings;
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
            ChatSettings settings = Read();
            cancellation.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
            if (conversation)
            {
                await modelClient.ReplyAsync(settings, new[] { new ChatMessage("user", "请只回复：连接成功。") }, cancellation.Token);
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
        try { save(Read()); Close(); }
        catch (Exception e) { status.Text = e is ChatException ? e.Message : "设置未能保存，请检查数据目录是否可写。"; }
    }
}
