using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatMemoryPanel : ScrollViewer
{
    private readonly ChatMemoryLibrary library;
    private readonly TextBox editor;
    private readonly StackPanel entries;
    private readonly TextBlock feedback;
    private string conversationId;

    internal ChatMemoryPanel(ChatMemoryLibrary library)
    {
        this.library = library;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var body = new StackPanel();
        Content = body;
        body.Children.Add(ChatUi.Hint("喜欢的称呼、习惯等可以保存成记忆。发送消息时，当前对话勾选的记忆会随消息交给模型，即使原话已超出近期聊天。"));
        var addRow = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
        var actions = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
        var add = ChatUi.Button("添加记忆", delegate { Add(null); });
        add.ToolTip = "保存到记忆库，之后可以按对话勾选。";
        actions.Children.Add(add);
        actions.Children.Add(ChatUi.Button("添加并用于本对话", delegate { Add(conversationId); }, true));
        DockPanel.SetDock(actions, Dock.Right);
        addRow.Children.Add(actions);
        editor = ChatUi.Input("", true, 54);
        editor.MaxLength = ChatMemoryLibrary.TextLimit;
        System.Windows.Automation.AutomationProperties.SetName(editor, "新记忆内容");
        addRow.Children.Add(editor);
        body.Children.Add(addRow);
        feedback = ChatUi.Hint("");
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        feedback.Visibility = Visibility.Collapsed;
        body.Children.Add(feedback);
        entries = new StackPanel();
        body.Children.Add(entries);
    }

    internal void ShowFor(string id)
    {
        if (conversationId == id) return;
        conversationId = id;
        feedback.Visibility = Visibility.Collapsed;
        RefreshNotes();
    }

    private void RefreshNotes()
    {
        entries.Children.Clear();
        if (library.Notes.Count == 0) entries.Children.Add(ChatUi.Hint("添加一条希望火花记住的信息。"));
        foreach (var note in library.Notes)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var delete = ChatUi.Button("删除", delegate { Remove(note.Id); });
            delete.VerticalAlignment = VerticalAlignment.Center;
            delete.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(delete, Dock.Right);
            row.Children.Add(delete);
            var check = new CheckBox
            {
                Content = new TextBlock { Text = note.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center },
                IsChecked = note.IsEnabled(conversationId), VerticalAlignment = VerticalAlignment.Center
            };
            System.Windows.Automation.AutomationProperties.SetName(check, note.Text);
            check.Click += delegate
            {
                bool enabled = check.IsChecked == true;
                if (!TryUpdate(delegate { library.SetEnabled(note.Id, conversationId, enabled); })) check.IsChecked = !enabled;
            };
            row.Children.Add(check);
            entries.Children.Add(row);
        }
    }

    private void Add(string useInConversation)
    {
        if (!TryUpdate(delegate { library.Add(editor.Text, useInConversation); })) return;
        editor.Clear();
        RefreshNotes();
    }

    private void Remove(string id)
    {
        if (MessageBox.Show(Window.GetWindow(this), "从所有对话的共享记忆中删除这条内容？", "删除记忆",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (TryUpdate(delegate { library.Remove(id); })) RefreshNotes();
    }

    private bool TryUpdate(Action update)
    {
        const string saveError = "记忆暂时无法保存，请检查聊天目录和磁盘空间。";
        try { update(); feedback.Visibility = Visibility.Collapsed; return true; }
        catch (ChatException e) { feedback.Text = e.Message; }
        catch (IOException) { feedback.Text = saveError; }
        catch (UnauthorizedAccessException) { feedback.Text = saveError; }
        feedback.Visibility = Visibility.Visible;
        return false;
    }
}
