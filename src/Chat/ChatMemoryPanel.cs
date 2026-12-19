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
    private readonly ChatPublicMemoryPanel publicMemory;
    private readonly Expander publicMemoryExpander;
    private readonly TextBox editor;
    private readonly ComboBox source;
    private readonly StackPanel entries;
    private readonly StackPanel candidates;
    private readonly TextBlock feedback;
    private readonly CheckBox automaticAnalysis, automaticSave;
    private readonly TextBox summary;
    private readonly TextBlock analysisStatus;
    private readonly ComboBox retrievalLevel;
    private readonly TextBox retrievalQuery;
    private readonly TextBlock retrievalResult;
    private readonly CheckBox automaticOrganization;
    private readonly TextBlock organizationResult;
    private readonly ComboBox categoryFilter, statusFilter;
    private static readonly string[] Categories = { null, "PreferredName", "Interests", "Communication", "Habits", "Background", "MemoryOnly", "Temporary", "Routine", "General" };
    private const int NotesPerPage = 50;
    private int notePage;
    private readonly TextBlock notePageStatus;
    private readonly Button previousNotes, nextNotes;
    private bool refreshingRetrieval;
    private ChatMemoryAnalysisState displayedAnalysis;
    private string conversationId;
    private IList<ChatConversation> catalog;
    private IList<ChatMemoryCandidate> displayedCandidates;
    private IList<ChatMemoryNote> displayedNotes;

    internal ChatMemoryPanel(ChatSession session, IList<ChatCharacter> characters = null)
    {
        this.session = session;
        library = session.Memory;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var body = new StackPanel();
        Content = body;
        publicMemory = new ChatPublicMemoryPanel(session, characters);
        publicMemoryExpander = new Expander { Header = "用户公共记忆（跨角色授权）", Content = publicMemory };
        publicMemoryExpander.Expanded += delegate { publicMemory.Refresh(); };
        body.Children.Add(publicMemoryExpander);
        body.Children.Add(ChatUi.Hint("以下是当前角色的独立记忆。勾选的资料仅用于当前会话，可由用户主动发布到公共记忆库。"));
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
        body.Children.Add(ChatUi.Hint("记忆检索范围（仅本会话）"));
        retrievalLevel = new ComboBox { Margin = new Thickness(0, 2, 0, 4) };
        retrievalLevel.Items.Add("精简（最多4条）");
        retrievalLevel.Items.Add("均衡（最多8条）");
        retrievalLevel.Items.Add("充分（最多12条）");
        System.Windows.Automation.AutomationProperties.SetName(retrievalLevel, "记忆检索范围");
        retrievalLevel.SelectionChanged += delegate
        {
            if (refreshingRetrieval || retrievalLevel.SelectedIndex < 0) return;
            if (!TryUpdate(delegate { session.SetMemoryRetrievalLevel(retrievalLevel.SelectedIndex); })) RefreshRetrieval();
            retrievalResult.Text = "";
        };
        body.Children.Add(retrievalLevel);
        body.Children.Add(ChatUi.Hint("自动检索按相关性和长度限额筛选，手动指定的记忆优先。"));
        var preview = new StackPanel();
        retrievalQuery = ChatUi.Input("", true, 48);
        retrievalQuery.MaxLength = 4000;
        System.Windows.Automation.AutomationProperties.SetName(retrievalQuery, "记忆检索测试话题");
        preview.Children.Add(retrievalQuery);
        preview.Children.Add(ChatUi.Button("预览检索结果", delegate
        {
            var knowledge = session.PreviewKnowledge(retrievalQuery.Text);
            var result = knowledge.Memory;
            retrievalResult.Text = "可用 " + result.EligibleCount + " · 匹配 " + result.MatchedCount + " · 固定 " + result.FixedCount +
                " · 自动 " + result.RetrievedCount + "\n约 " + result.EstimatedTokens + " tokens · " + result.Characters + " 字符 · " + result.Utf8Bytes + " 字节" +
                "\n画像 " + knowledge.SelectedProfile.Count + "/" + knowledge.AuthorizedProfile.Count + " 条 · 去重 " + knowledge.Repeated + " · 冲突暂缓 " + knowledge.Conflicting +
                (knowledge.SelectedProfile.Count == 0 ? "" : "\n" + string.Join("\n", knowledge.SelectedProfile.Select(item => "画像 · " + ChatProfileLearning.Label(item.Field) + " · " + item.Text))) +
                (result.Items.Count == 0 ? "" : "\n" + string.Join("\n", result.SelectedNotes.Select(item => (item.PublicMemoryKey == null ? "角色 · " : "公共 · ") + item.Text))) +
                (knowledge.Decisions.Count == 0 ? "" : "\n" + string.Join("\n", knowledge.Decisions.Take(12)));
        }));
        retrievalResult = ChatUi.Hint("");
        preview.Children.Add(retrievalResult);
        body.Children.Add(new Expander { Header = "检索预览（本机，不调用模型）", Content = preview });
        var organization = new StackPanel();
        automaticOrganization = new CheckBox { Content = "空闲时每周自动整理（本会话）", Margin = new Thickness(0, 4, 0, 2) };
        automaticOrganization.Click += delegate
        {
            if (!TryUpdate(delegate { session.SetAutomaticMemoryOrganization(automaticOrganization.IsChecked == true); }))
                automaticOrganization.IsChecked = session.CurrentOptions.AutomaticMemoryOrganization;
        };
        organization.Children.Add(automaticOrganization);
        organization.Children.Add(ChatUi.Hint("重复或超过30天的明确短期低价值自动记录可归档。手动、固定、重要资料与待更正资料受保护；归档可以恢复。"));
        var organizeActions = new WrapPanel();
        organizeActions.Children.Add(ChatUi.Button("预览整理", delegate { ShowOrganization(library.PreviewOrganization(conversationId, session.Now), false); }));
        organizeActions.Children.Add(ChatUi.Button("立即整理", delegate
        {
            if (TryUpdate(delegate
            {
                var result = session.OrganizeMemory();
                if (result == null) throw new ChatException("当前有请求正在处理，请稍后整理。");
                ShowOrganization(result, true);
            })) RefreshNotes();
        }, true));
        organization.Children.Add(organizeActions);
        organizationResult = ChatUi.Hint(""); organization.Children.Add(organizationResult);
        body.Children.Add(new Expander { Header = "记忆分类与定期整理", Content = organization });
        body.Children.Add(ChatUi.Button("从本会话记录提取候选", delegate
        {
            if (TryUpdate(session.CollectCurrentMemoryCandidates)) RefreshCandidates();
        }));
        automaticSave = new CheckBox { Content = "自动保存明确的长期记忆（本会话）", Margin = new Thickness(0, 4, 0, 2) };
        automaticSave.Click += delegate
        {
            if (!TryUpdate(delegate { session.SetAutomaticMemorySave(automaticSave.IsChecked == true); }))
                automaticSave.IsChecked = session.CurrentOptions.AutomaticMemorySave;
        };
        body.Children.Add(automaticSave);
        body.Children.Add(ChatUi.Hint("开启后也扫描本会话历史，无额外模型调用。直接、稳定的自述可自动保存；冲突、推断与临时内容继续审核。"));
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
        var filters = new WrapPanel { Margin = new Thickness(0, 4, 0, 2) };
        categoryFilter = new ComboBox { Width = 115 };
        foreach (string category in Categories) categoryFilter.Items.Add(category == null ? "全部分类" : ChatMemoryQuality.CategoryLabel(category));
        categoryFilter.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(categoryFilter, "记忆分类筛选");
        filters.Children.Add(categoryFilter);
        statusFilter = new ComboBox { Width = 115, Margin = new Thickness(5, 0, 0, 0) };
        foreach (string status in new[] { "全部状态", "本会话生效", "整理归档", "历史版本", "重要记忆" }) statusFilter.Items.Add(status);
        statusFilter.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(statusFilter, "记忆状态筛选");
        filters.Children.Add(statusFilter);
        body.Children.Add(filters);
        var pages = new WrapPanel();
        previousNotes = ChatUi.Button("上一页", delegate { notePage--; RefreshNotes(); });
        nextNotes = ChatUi.Button("下一页", delegate { notePage++; RefreshNotes(); });
        notePageStatus = ChatUi.Hint("");
        pages.Children.Add(previousNotes); pages.Children.Add(nextNotes); pages.Children.Add(notePageStatus);
        body.Children.Add(pages);
        entries = new StackPanel();
        body.Children.Add(entries);
        source.SelectionChanged += delegate { notePage = 0; RefreshNotes(); };
        categoryFilter.SelectionChanged += delegate { notePage = 0; RefreshNotes(); };
        statusFilter.SelectionChanged += delegate { notePage = 0; RefreshNotes(); };
    }

    internal void ShowFor(string id, IList<ChatConversation> conversations)
    {
        RefreshRetrieval();
        if (publicMemoryExpander.IsExpanded) publicMemory.Refresh();
        automaticOrganization.IsChecked = session.CurrentOptions.AutomaticMemoryOrganization;
        if (conversationId == id && ReferenceEquals(catalog, conversations))
        {
            if (!ReferenceEquals(displayedCandidates, library.Candidates)) RefreshCandidates();
            if (!ReferenceEquals(displayedNotes, library.Notes)) RefreshNotes();
            if (!ReferenceEquals(displayedAnalysis, session.MemoryAnalysis)) RefreshAnalysis();
            return;
        }
        conversationId = id;
        organizationResult.Text = "";
        notePage = 0;
        retrievalQuery.Clear();
        retrievalResult.Text = "";
        catalog = conversations;
        var previous = source.SelectedItem as ChatConversation;
        var sources = new[] { new ChatConversation(null, "全部记忆") }.Concat(conversations.Where(item => item.Id != id)).ToArray();
        source.ItemsSource = sources;
        source.SelectedItem = sources.FirstOrDefault(item => item.Id == (previous == null ? null : previous.Id)) ?? sources[0];
        feedback.Visibility = Visibility.Collapsed;
        RefreshCandidates();
        RefreshAnalysis();
    }

    private void ShowOrganization(ChatMemoryOrganization result, bool applied)
    {
        organizationResult.Text = (applied ? "已归档 " : "建议归档 ") + result.Items.Count + " 条 · 生效 " +
            (result.ActiveCount - (applied ? result.Items.Count : 0)) + " · 整理归档 " + (result.ArchivedCount + (applied ? result.Items.Count : 0)) +
            " · 历史版本 " + result.HistoricalCount + "\n整理前重要 " + result.ImportantCount + " / 普通 " + result.NormalCount + " / 低价值 " + result.LowCount +
            "\n" + string.Join(" · ", result.Categories.OrderBy(item => item.Key).Select(item => ChatMemoryQuality.CategoryLabel(item.Key) + " " + item.Value)) +
            (result.Items.Count == 0 ? "" : "\n" + string.Join("\n", result.Items.Take(12).Select(item => item.Reason + " · " + item.Note.Text))) +
            (result.Items.Count > 12 ? "\n另有 " + (result.Items.Count - 12) + " 条；可按状态筛选查看。" : "");
    }

    private void RefreshRetrieval()
    {
        refreshingRetrieval = true;
        retrievalLevel.SelectedIndex = session.MemoryRetrievalLevel;
        refreshingRetrieval = false;
    }

    private void RefreshAnalysis()
    {
        displayedAnalysis = session.MemoryAnalysis;
        automaticAnalysis.IsChecked = session.CurrentOptions.AutomaticMemoryAnalysis;
        automaticSave.IsChecked = session.CurrentOptions.AutomaticMemorySave;
        summary.Text = displayedAnalysis.Draft ?? displayedAnalysis.Approved ?? "";
        analysisStatus.Text = "已分析 " + (displayedAnalysis.AnalyzedKeys == null ? 0 : displayedAnalysis.AnalyzedKeys.Count) + " 轮 · " +
            (string.IsNullOrEmpty(session.ApprovedMemorySummary) ? (!string.IsNullOrEmpty(displayedAnalysis.RequiredSummaryKey) ? "资料已更正，重新分析后确认摘要" : "摘要尚未授权或需重新分析") : "本会话已使用确认摘要") +
            (session.CurrentOptions.ProfileLearningMode == ChatProfileLearning.Off ? "" : " · 画像已分析 " + (displayedAnalysis.ProfileAnalyzedKeys == null ? 0 : displayedAnalysis.ProfileAnalyzedKeys.Count) + " 轮");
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
        var edited = new Dictionary<string, TextBox>();
        var selected = new Dictionary<string, CheckBox>();
        if (displayedCandidates.Any(item => !item.Resolved && item.ConversationId == conversationId))
            candidates.Children.Add(ChatUi.Button("批量确认已选候选", delegate
            {
                if (TryUpdate(delegate { library.ConfirmNonConflicting(conversationId, edited.Where(item => selected[item.Key].IsChecked == true).ToDictionary(item => item.Key, item => item.Value.Text)); }))
                { RefreshNotes(); RefreshCandidates(); }
            }, true));
        foreach (var candidate in displayedCandidates.Where(item => !item.Resolved && item.ConversationId == conversationId))
        {
            var text = ChatUi.Input(candidate.Text, true, 46);
            text.MaxLength = ChatMemoryLibrary.TextLimit;
            edited.Add(candidate.Id, text);
            bool correction = ChatFactRevision.Parse(candidate.Evidence) != null || candidate.RevisionTargets != null && candidate.RevisionTargets.Count > 0;
            var assessment = ChatMemoryQuality.Assess(candidate.Text, candidate.Evidence);
            candidates.Children.Add(ChatUi.Hint(correction ? "待确认更正 · 请核对旧值及新值" : library.HasConflict(candidate) ? "待确认记忆 · 可能与现有记忆冲突，请核对" : "待确认记忆"));
            candidates.Children.Add(ChatUi.Hint(ChatMemoryQuality.CategoryLabel(assessment.Category) + " / " + ChatMemoryQuality.ImportanceLabel(assessment.Importance) + " · " + assessment.Reason));
            if (correction) candidates.Children.Add(ChatUi.Hint("来源时间：" + ChatFactRevision.DisplayTime(candidate.ObservedUtc)));
            if (correction && candidate.RevisionTargets != null && candidate.RevisionTargets.Count > 0)
                candidates.Children.Add(ChatUi.Hint("暂缓使用旧资料：" + string.Join("；", candidate.RevisionTargets.Select(item => item.Text))));
            candidates.Children.Add(text);
            if (!string.IsNullOrWhiteSpace(candidate.Evidence) && ChatPersonalFact.Clean(candidate.Evidence) != candidate.Text)
                candidates.Children.Add(ChatUi.Hint("原话：" + candidate.Evidence));
            var actions = new WrapPanel();
            var include = new CheckBox { Content = "批量确认", Margin = new Thickness(0, 4, 7, 4),
                IsChecked = assessment.Importance >= ChatMemoryQuality.Normal && !library.HasConflict(candidate) && ChatPersonalFact.Parse(candidate.Evidence) != null && ChatPersonalFact.Clean(candidate.Evidence) == candidate.Text };
            selected.Add(candidate.Id, include); actions.Children.Add(include);
            actions.Children.Add(ChatUi.Button(correction ? "确认更正" : "确认记忆", delegate
            {
                if (TryUpdate(delegate { library.ResolveCandidate(candidate.Id, text.Text, true); })) { RefreshNotes(); RefreshCandidates(); }
            }, true));
            actions.Children.Add(ChatUi.Button("忽略", delegate
            {
                if (TryUpdate(delegate { library.ResolveCandidate(candidate.Id, null, false); })) { RefreshCandidates(); RefreshNotes(); }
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
        var notes = (from == null ? library.Notes : library.Notes.Where(note => note.IsEnabled(from)).ToList())
            .Where(note => categoryFilter.SelectedIndex <= 0 || ChatMemoryQuality.Assess(note).Category == Categories[categoryFilter.SelectedIndex])
            .Where(note => statusFilter.SelectedIndex == 1 ? note.IsEnabled(conversationId) :
                statusFilter.SelectedIndex == 2 ? note.ArchiveIn(conversationId) != null :
                statusFilter.SelectedIndex == 3 ? library.ReplacedBy(note, conversationId) != null :
                statusFilter.SelectedIndex == 4 ? ChatMemoryQuality.Assess(note).Importance == ChatMemoryQuality.Important : true).ToList();
        int pageCount = Math.Max(1, (notes.Count + NotesPerPage - 1) / NotesPerPage);
        notePage = Math.Max(0, Math.Min(notePage, pageCount - 1));
        previousNotes.IsEnabled = notePage > 0;
        nextNotes.IsEnabled = notePage + 1 < pageCount;
        notePageStatus.Text = (notePage + 1) + " / " + pageCount + " 页 · 共 " + notes.Count + " 条";
        if (notes.Count == 0) entries.Children.Add(ChatUi.Hint("当前筛选条件下没有记忆。"));
        foreach (var note in notes.Skip(notePage * NotesPerPage).Take(NotesPerPage))
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            bool archived = library.ReplacedBy(note, conversationId) != null;
            var organized = note.ArchiveIn(conversationId);
            var assessment = ChatMemoryQuality.Assess(note);
            if (organized != null)
            {
                var restore = ChatUi.Button("恢复归档", delegate { if (TryUpdate(delegate { library.RestoreOrganized(note.Id, conversationId, session.Now); })) RefreshNotes(); });
                restore.ToolTip = organized.Reason;
                DockPanel.SetDock(restore, Dock.Right); row.Children.Add(restore);
            }
            else if (note.IsEnabled(conversationId) && !library.IsSuspended(note, conversationId))
            {
                var publish = ChatUi.Button("公开", delegate { publicMemory.Publish(note); });
                DockPanel.SetDock(publish, Dock.Right); row.Children.Add(publish);
                var archive = ChatUi.Button("归档", delegate { if (TryUpdate(delegate { library.ArchiveMemory(note.Id, conversationId, session.Now); })) RefreshNotes(); });
                DockPanel.SetDock(archive, Dock.Right); row.Children.Add(archive);
            }
            if (archived)
            {
                var restore = ChatUi.Button("恢复旧版", delegate { if (TryUpdate(delegate { library.RestoreVersion(note.Id, conversationId); })) RefreshNotes(); });
                restore.ToolTip = "仅在当前会话切回旧版本并暂停当前替代条目。";
                DockPanel.SetDock(restore, Dock.Right); row.Children.Add(restore);
            }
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
                panel.Children.Add(ChatUi.Hint("重要程度"));
                var priority = new ComboBox();
                foreach (string label in new[] { "自动评估", "低价值", "普通", "重要" }) priority.Items.Add(label);
                priority.SelectedIndex = note.ImportanceOverride >= 1 && note.ImportanceOverride <= 3 ? note.ImportanceOverride.Value : 0;
                panel.Children.Add(priority);
                panel.Children.Add(ChatUi.Button("保存修改", delegate
                {
                    if (TryUpdate(delegate { library.Update(note.Id, input.Text, priority.SelectedIndex == 0 ? (int?)null : priority.SelectedIndex); }))
                    { dialog.Close(); RefreshNotes(); }
                }, true));
                dialog.ShowDialog();
            });
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
            var check = new CheckBox
            {
                Content = new TextBlock { Text = (archived ? "历史版本 · " : organized != null ? "整理归档 · " : library.IsSuspended(note, conversationId) ? "待更正，暂缓使用 · " : note.Automatic ? "自动记录 · " : "") +
                    ChatMemoryQuality.CategoryLabel(assessment.Category) + " / " + ChatMemoryQuality.ImportanceLabel(assessment.Importance) + "\n" + note.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center },
                IsChecked = note.IsEnabled(conversationId), VerticalAlignment = VerticalAlignment.Center
            };
            if (archived || organized != null) check.IsEnabled = false;
            if (!string.IsNullOrWhiteSpace(note.SourceEvidence)) check.ToolTip = "来源原话：" + note.SourceEvidence + "\n最近确认：" + ChatFactRevision.DisplayTime(note.ObservedIn(conversationId));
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
        categoryFilter.SelectedIndex = 0;
        statusFilter.SelectedIndex = 0;
        notePage = Math.Max(0, (library.Notes.Count - 1) / NotesPerPage);
        RefreshNotes();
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
