using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

internal sealed class ChatWindow : Window
{
    private readonly ChatSession session;
    private readonly ChatTranscriptView messages;
    private readonly ScrollViewer scroll;
    private readonly TextBox input;
    private readonly TextBlock status;
    private readonly Button send, stop, retry;
    private readonly DispatcherTimer draftSave = new DispatcherTimer();
    private bool syncing;

    internal ChatWindow(ChatSession session, Action settings, Action bubbles)
    {
        this.session = session;
        Title = "和" + ChatSettings.CharacterName + "聊天";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowActivated = false;
        var body = new StackPanel { Margin = new Thickness(20, 12, 20, 18) };
        DialogTheme.Apply(this, body);
        ChatUi.Resources(this, false);
        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        toolbar.Children.Add(ChatUi.Button("聊天设置", settings));
        toolbar.Children.Add(ChatUi.Button("切换气泡", bubbles));
        toolbar.Children.Add(ChatUi.Button("清空记录", Clear));
        body.Children.Add(toolbar);
        messages = new ChatTranscriptView();
        scroll = new ScrollViewer { Content = messages, Height = Math.Max(120, Math.Min(320, SystemParameters.WorkArea.Height - 380)),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.Children.Add(scroll);
        status = ChatUi.Hint("");
        body.Children.Add(status);
        input = ChatUi.Input(session.Draft, true, 82);
        System.Windows.Automation.AutomationProperties.SetName(input, "聊天输入");
        input.TextChanged += delegate { if (!syncing) { session.Draft = input.Text; draftSave.Stop(); draftSave.Start(); } };
        input.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; Send(); }
        };
        body.Children.Add(input);
        body.Children.Add(ChatUi.Hint("Enter 发送 · Shift+Enter 换行；生成期间可以继续写草稿。"));
        var actions = new WrapPanel();
        send = ChatUi.Button("发送", Send, true);
        stop = ChatUi.Button("停止生成", session.Stop);
        retry = ChatUi.Button("重试上一条", async delegate { await session.SendAsync(session.LastInput); });
        actions.Children.Add(send); actions.Children.Add(stop); actions.Children.Add(retry);
        body.Children.Add(actions);
        session.Changed += OnChanged;
        draftSave.Interval = TimeSpan.FromMilliseconds(600);
        draftSave.Tick += delegate { draftSave.Stop(); session.SaveDraft(); };
        Closed += delegate { session.Changed -= OnChanged; draftSave.Stop(); session.SaveDraft(); };
        Refresh();
    }

    internal void FocusInput() { Activate(); input.Focus(); input.CaretIndex = input.Text.Length; }
    private async void Send() { await session.SendAsync(input.Text); }
    private void OnChanged(object sender, EventArgs e) { Refresh(); }
    private void Refresh()
    {
        bool contentChanged = messages.Refresh(session);
        status.Text = session.Busy ? ChatSettings.CharacterName + "正在想…" : session.State == ChatState.Error ? session.Error :
            session.State == ChatState.Cancelled ? "已停止。可以修改输入后再发送。" : session.Notice ?? "";
        syncing = true;
        if (input.Text != (session.Draft ?? "")) input.Text = session.Draft ?? "";
        syncing = false;
        send.IsEnabled = !session.Busy;
        stop.Visibility = session.Busy ? Visibility.Visible : Visibility.Collapsed;
        retry.Visibility = session.State == ChatState.Error ? Visibility.Visible : Visibility.Collapsed;
        if (contentChanged) scroll.ScrollToEnd();
    }
    private void Clear()
    {
        if (MessageBox.Show(this, "清空当前全部聊天记录？人物性格和模型设置会保留。", "清空记录", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { session.ClearHistory(); }
        catch { status.Text = "记录未能清空，请检查数据目录权限。"; }
    }
}
