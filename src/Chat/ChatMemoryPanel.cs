using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed class ChatMemoryPanel : ScrollViewer
{
    private readonly ChatMemoryLibrary library;
    private readonly ChatSession session;
    private readonly TextBox editor;
    private readonly ComboBox source;
    private readonly StackPanel entries;
    private readonly StackPanel candidates;
    private readonly TextBlock feedback;
    private readonly CheckBox automaticAnalysis;
    private readonly TextBox summary;
    private readonly TextBlock analysisStatus;
    private ChatMemoryAnalysisState displayedAnalysis;
    private string conversationId;
    private IList<ChatConversation> catalog;
    private IList<ChatMemoryCandidate> displayedCandidates;
    private IList<ChatMemoryNote> displayedNotes;

    internal ChatMemoryPanel(ChatSession session)
    {
        this.session = session;
        library = session.Memory;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var body = new StackPanel();
        Content = body;
        body.Children.Add(ChatUi.Hint("此记忆库属于当前角色。勾选的记忆只随当前会话的消息发送给模型。"));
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
        body.Children.Add(ChatUi.Button("从本会话记录提取候选", delegate
        {
            if (TryUpdate(session.CollectCurrentMemoryCandidates)) RefreshCandidates();
        }));
        body.Children.Add(ChatUi.Hint("模型分析与会话摘要 · 每批最多 24 轮，调用已配置的模型，会消耗 API 额度。"));
        automaticAnalysis = new CheckBox { Content = "空闲时自动分析（每满24轮、至少间隔30分钟）" };
        automaticAnalysis.Click += delegate
        {
            if (!TryUpdate(delegate { session.SetAutomaticMemoryAnalysis(automaticAnalysis.IsChecked == true); }))
                automaticAnalysis.IsChecked = session.CurrentOptions.AutomaticMemoryAnalysis;
        };
        body.Children.Add(automaticAnalysis);
        body.Children.Add(ChatUi.Button("模型分析下一批", Analyze));
        analysisStatus = ChatUi.Hint(""); body.Children.Add(analysisStatus);
        summary = ChatUi.Input("", true, 100); summary.MaxLength = ChatMemoryAnalysisBatch.SummaryLimit; body.Children.Add(summary);
        var summaryActions = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        summaryActions.Children.Add(ChatUi.Button("确认并使用摘要", delegate { if (TryUpdate(delegate { session.SaveApprovedSummary(summary.Text); })) RefreshAnalysis(); }, true));
        summaryActions.Children.Add(ChatUi.Button("停用摘要", delegate { if (TryUpdate(delegate { session.SaveApprovedSummary(""); })) RefreshAnalysis(); }));
        body.Children.Add(summaryActions);
        candidates = new StackPanel();
        body.Children.Add(candidates);
        entries = new StackPanel();
        body.Children.Add(entries);
        source.SelectionChanged += delegate { RefreshNotes(); };
    }

    internal void ShowFor(string id, IList<ChatConversation> conversations)
    {
        if (conversationId == id && ReferenceEquals(catalog, conversations))
        {
            if (!ReferenceEquals(displayedCandidates, library.Candidates)) RefreshCandidates();
            if (!ReferenceEquals(displayedNotes, library.Notes)) RefreshNotes();
            if (!ReferenceEquals(displayedAnalysis, session.MemoryAnalysis)) RefreshAnalysis();
            return;
        }
        conversationId = id;
        catalog = conversations;
        var previous = source.SelectedItem as ChatConversation;
        var sources = new[] { new ChatConversation(null, "全部记忆") }.Concat(conversations.Where(item => item.Id != id)).ToArray();
        source.ItemsSource = sources;
        source.SelectedItem = sources.FirstOrDefault(item => item.Id == (previous == null ? null : previous.Id)) ?? sources[0];
        feedback.Visibility = Visibility.Collapsed;
        RefreshCandidates();
        RefreshAnalysis();
    }

    private void RefreshAnalysis()
    {
        displayedAnalysis = session.MemoryAnalysis;
        automaticAnalysis.IsChecked = session.CurrentOptions.AutomaticMemoryAnalysis;
        summary.Text = displayedAnalysis.Draft ?? displayedAnalysis.Approved ?? "";
        analysisStatus.Text = "已分析 " + (displayedAnalysis.AnalyzedKeys == null ? 0 : displayedAnalysis.AnalyzedKeys.Count) + " 轮 · " +
            (string.IsNullOrEmpty(session.ApprovedMemorySummary) ? "摘要尚未授权或需重新分析" : "本会话已使用确认摘要");
    }

    private async void Analyze()
    {
        analysisStatus.Text = "正在分析历史记录…";
        try
        {
            bool result = await session.AnalyzeMemoryAsync();
            RefreshCandidates(); RefreshAnalysis();
            if (!result) analysisStatus.Text = "当前没有待分析的记录，或另有请求正在处理。";
        }
        catch (Exception error) { analysisStatus.Text = error is ChatException ? error.Message : "分析未完成，可以稍后重试。"; }
    }

    private void RefreshCandidates()
    {
        displayedCandidates = library.Candidates;
        candidates.Children.Clear();
        foreach (var candidate in displayedCandidates.Where(item => !item.Resolved && item.ConversationId == conversationId))
        {
            var text = ChatUi.Input(candidate.Text, true, 46);
            text.MaxLength = ChatMemoryLibrary.TextLimit;
            candidates.Children.Add(ChatUi.Hint("待确认记忆"));
            candidates.Children.Add(text);
            var actions = new WrapPanel();
            actions.Children.Add(ChatUi.Button("确认记忆", delegate
            {
                if (TryUpdate(delegate { library.ResolveCandidate(candidate.Id, text.Text, true); })) { RefreshNotes(); RefreshCandidates(); }
            }, true));
            actions.Children.Add(ChatUi.Button("忽略", delegate
            {
                if (TryUpdate(delegate { library.ResolveCandidate(candidate.Id, null, false); })) RefreshCandidates();
            }));
            candidates.Children.Add(actions);
        }
    }

    private void RefreshNotes()
    {
        displayedNotes = library.Notes;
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
            var edit = ChatUi.Button("修改", delegate
            {
                var dialog = new Window { Title = "修改记忆", Owner = Window.GetWindow(this), Width = 350, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                var panel = new StackPanel { Margin = new Thickness(16) };
                DialogTheme.Apply(dialog, panel);
                ChatUi.Resources(dialog, false);
                var input = ChatUi.Input(note.Text, true, 100);
                input.MaxLength = ChatMemoryLibrary.TextLimit;
                panel.Children.Add(input);
                panel.Children.Add(ChatUi.Button("保存修改", delegate
                {
                    if (TryUpdate(delegate { library.Update(note.Id, input.Text); })) { dialog.Close(); RefreshNotes(); }
                }, true));
                dialog.ShowDialog();
            });
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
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
        if (!DialogTheme.Message(Window.GetWindow(this), "删除记忆", "从当前角色的所有对话中删除这条记忆？", "删除")) return;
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
