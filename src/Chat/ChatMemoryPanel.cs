using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatMemoryPanel : ScrollViewer
{
    private readonly ChatMemoryLibrary library;
    private readonly TextBox editor;
    private readonly ComboBox source;
    private readonly StackPanel entries;
    private readonly TextBlock feedback;
    private string conversationId;
    private IList<ChatConversation> catalog;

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
        body.Children.Add(ChatUi.Hint("选择已有会话，可查看那里用过的记忆。只勾选本会话需要的条目。"));
        source = new ComboBox { DisplayMemberPath = "Title" };
        System.Windows.Automation.AutomationProperties.SetName(source, "记忆来源");
        body.Children.Add(source);
        feedback = ChatUi.Hint("");
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        feedback.Visibility = Visibility.Collapsed;
        body.Children.Add(feedback);
        entries = new StackPanel();
        body.Children.Add(entries);
        source.SelectionChanged += delegate { RefreshNotes(); };
    }

    internal void ShowFor(string id, IList<ChatConversation> conversations)
    {
        if (conversationId == id && ReferenceEquals(catalog, conversations)) return;
        conversationId = id;
        catalog = conversations;
        var previous = source.SelectedItem as ChatConversation;
        var sources = new[] { new ChatConversation(null, "全部记忆") }.Concat(conversations.Where(item => item.Id != id)).ToArray();
        source.ItemsSource = sources;
        source.SelectedItem = sources.FirstOrDefault(item => item.Id == (previous == null ? null : previous.Id)) ?? sources[0];
        feedback.Visibility = Visibility.Collapsed;
    }

    private void RefreshNotes()
    {
        entries.Children.Clear();
        var selected = source.SelectedItem as ChatConversation;
        string from = selected == null ? null : selected.Id;
        var notes = from == null ? library.Notes : library.Notes.Where(note => note.IsEnabled(from)).ToList();
        if (notes.Count == 0) entries.Children.Add(ChatUi.Hint(from == null ? "添加一条希望桌宠记住的信息。" : "这个会话还没有启用记忆。"));
        foreach (var note in notes)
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
        if (source.SelectedIndex > 0) source.SelectedIndex = 0;
        else RefreshNotes();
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
