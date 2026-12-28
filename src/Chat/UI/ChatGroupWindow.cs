using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatGroupWindow : Window
{
    private readonly ChatSession session;
    private readonly ComboBox first, second;
    private readonly TextBox prompt;
    private readonly TextBlock status;
    private readonly StackPanel results;
    private readonly Button start, cancel;
    private CancellationTokenSource pending;
    private bool closed;

    internal ChatGroupWindow(ChatSession session, IList<ChatCharacter> characters, Window owner)
    {
        this.session = session;
        Owner = owner; Title = "角色互动"; Width = 490; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var body = new StackPanel { Margin = new Thickness(18) };
        DialogTheme.Apply(this, body); ChatUi.Resources(this, false);
        body.Children.Add(ChatUi.Hint("选择两位角色。每次交流会按顺序请求模型两次，使用共同话题和角色默认性格。"));
        first = new ComboBox { ItemsSource = characters, DisplayMemberPath = "Name", SelectedIndex = 0 };
        second = new ComboBox { ItemsSource = characters, DisplayMemberPath = "Name", SelectedIndex = 1 };
        body.Children.Add(first); body.Children.Add(second);
        body.Children.Add(ChatUi.Hint("互动话题"));
        prompt = ChatUi.Input("", true, 75); prompt.MaxLength = 1000; body.Children.Add(prompt);
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        start = ChatUi.Button("开始互动", Start, true); cancel = ChatUi.Button("停止", delegate { if (pending != null) pending.Cancel(); });
        cancel.IsEnabled = false; actions.Children.Add(start); actions.Children.Add(cancel); body.Children.Add(actions);
        status = ChatUi.Hint(""); body.Children.Add(status);
        results = new StackPanel(); body.Children.Add(new ScrollViewer { Height = 280, Content = results });
        Closed += delegate { closed = true; if (pending != null) pending.Cancel(); };
    }

    private async void Start()
    {
        if (pending != null) return;
        var source = new CancellationTokenSource(); pending = source;
        start.IsEnabled = false; cancel.IsEnabled = true; results.Children.Clear(); status.Text = "正在等待角色交流…";
        try
        {
            var record = await session.RunGroupAsync(first.SelectedItem as ChatCharacter, second.SelectedItem as ChatCharacter, prompt.Text,
                turn => { if (!closed) { results.Children.Add(ChatUi.Hint(turn.Name)); results.Children.Add(ChatUi.ReplyText(turn.Text, 150)); } }, source.Token);
            if (!closed) status.Text = "互动记录已保存于 Chat\\groups\\" + record.Id + "\\history.json";
        }
        catch (OperationCanceledException) { if (!closed) status.Text = "互动已停止。"; }
        catch (Exception error) { if (!closed) status.Text = error is ChatException ? error.Message : "角色互动暂未完成。"; }
        finally { pending = null; source.Dispose(); if (!closed) { start.IsEnabled = true; cancel.IsEnabled = false; } }
    }
}
