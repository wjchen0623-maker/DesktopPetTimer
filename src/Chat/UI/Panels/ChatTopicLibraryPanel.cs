using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

internal sealed class ChatTopicLibraryPanel : StackPanel
{
    private readonly ChatTopicLibrary library;
    private readonly CheckBox enabled, external, sourceEnabled;
    private readonly ComboBox entries, topic;
    private readonly ComboBox importedSources;
    private readonly TextBox title, excerpt, url;
    private readonly TextBlock feedback;
    private readonly Button remove;
    private readonly TextBox feedName, feedUrl;
    private readonly ComboBox feedTopic;
    private readonly CheckBox feedAuto;
    private bool refreshingFeed;

    internal ChatTopicLibraryPanel(ChatTopicLibrary library, Window owner)
    {
        this.library = library;
        var manual = new StackPanel();
        var feeds = new StackPanel();
        var options = new StackPanel();
        var sourcePicker = new StackPanel();
        var sections = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 6) };
        Children.Add(sections);
        Children.Add(sourcePicker);
        var pages = new[] { manual, feeds, options };
        var labels = new[] { "手动录入", "RSS / Atom 订阅", "来源与授权" };
        Action<StackPanel> select = delegate(StackPanel current)
        {
            sourcePicker.Visibility = current == manual ? Visibility.Collapsed : Visibility.Visible;
            foreach (Button tab in sections.Children)
            {
                var page = (StackPanel)tab.Tag;
                page.Visibility = page == current ? Visibility.Visible : Visibility.Collapsed;
                if (page == current) tab.SetResourceReference(StyleProperty, "PrimaryButton");
                else tab.ClearValue(StyleProperty);
            }
        };
        for (int i = 0; i < pages.Length; i++)
        {
            var page = pages[i];
            var tab = ChatUi.Button(labels[i], delegate { select(page); });
            tab.Tag = page;
            sections.Children.Add(tab);
            Children.Add(page);
        }
        select(manual);
        enabled = new CheckBox { Content = "使用生活话题素材" };
        external = new CheckBox { Content = "允许将摘录发送给配置的非本机模型" };
        sourceEnabled = new CheckBox { Content = "启用手动录入来源" };
        foreach (var option in new[] { enabled, external, sourceEnabled })
        {
            option.FontSize = 13;
            option.Margin = new Thickness(0, 2, 0, 2);
        }
        options.Children.Add(enabled);
        options.Children.Add(external);
        options.Children.Add(sourceEnabled);
        options.Children.Add(ChatUi.Hint("启用后，桌宠可以在你要求开个话题或空闲搭话时使用素材。摘录默认只发往本机模型。"));
        var saveOptions = ChatUi.Button("保存素材使用设置", SaveOptions);
        saveOptions.HorizontalAlignment = HorizontalAlignment.Left;
        options.Children.Add(saveOptions);
        importedSources = new ComboBox { DisplayMemberPath = "DisplayName" };
        AutomationProperties.SetName(importedSources, "外部素材与订阅来源");
        AddRow(sourcePicker, "当前来源", importedSources);
        sourcePicker.Margin = new Thickness(0, 0, 0, 6);
        var sources = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        sources.Children.Add(ChatUi.Button("导入 JSON 素材包", delegate
        {
            var picker = new OpenFileDialog { Filter = "话题素材包 (*.json)|*.json", Title = "导入话题素材包" };
            if (picker.ShowDialog(owner) == true) Run(delegate { RefreshSources(library.ImportFile(picker.FileName, DateTimeOffset.UtcNow)); }, "素材包已导入。新来源需要手动启用。");
        }));
        sources.Children.Add(ChatUi.Button("启用来源", delegate { SetImportedSource(true); }));
        sources.Children.Add(ChatUi.Button("停用来源", delegate { SetImportedSource(false); }));
        options.Children.Add(sources);
        feedName = AddField(feeds, "订阅名称（可选）", 38, 80);
        feedUrl = AddField(feeds, "订阅地址", 38, 1000);
        feedTopic = new ComboBox { ItemsSource = ChatTopic.All, DisplayMemberPath = "DisplayName", SelectedIndex = 0 };
        AddRow(feeds, "类别", feedTopic);
        feedAuto = new CheckBox { Content = new TextBlock { Text = "允许已启用订阅在主动搭话前定期刷新（每 6 小时）", TextWrapping = TextWrapping.Wrap }, FontSize = 13, Margin = new Thickness(0,8,0,4) };
        feeds.Children.Add(feedAuto);
        var feedActions = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        feedActions.Children.Add(ChatUi.Button("保存订阅", delegate
        {
            Run(delegate { RefreshSources(library.SaveFeed(feedUrl.Text, feedName.Text, ((ChatTopic)feedTopic.SelectedItem).Id, feedAuto.IsChecked == true)); }, "订阅已保存。新来源需启用后才用于搭话。");
        }));
        feedActions.Children.Add(ChatUi.Button("刷新所选订阅", RefreshFeed));
        feeds.Children.Add(feedActions);

        entries = new ComboBox { DisplayMemberPath = "Title" };
        AutomationProperties.SetName(entries, "手动录入的素材");
        AddRow(manual, "已存素材", entries);
        title = AddField(manual, "素材标题", 38, ChatTopicMaterial.TitleLimit);
        topic = new ComboBox { ItemsSource = ChatTopic.All, DisplayMemberPath = "DisplayName", SelectedIndex = 0 };
        AutomationProperties.SetName(topic, "素材类别");
        AddRow(manual, "素材类别", topic);
        excerpt = AddField(manual, "摘录", 64, ChatTopicMaterial.ExcerptLimit, true);
        url = AddField(manual, "原文链接（可选）", 38, ChatTopicMaterial.UrlLimit);

        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(ChatUi.Button("新建素材", delegate { entries.SelectedIndex = -1; ShowEntry(); }));
        actions.Children.Add(ChatUi.Button("保存素材", SaveEntry, true));
        remove = ChatUi.Button("删除素材", delegate { DeleteEntry(owner); });
        actions.Children.Add(remove);
        manual.Children.Add(actions);
        feedback = ChatUi.Hint("");
        feedback.Margin = new Thickness(0, 4, 0, 0);
        Children.Add(feedback);
        entries.SelectionChanged += delegate { ShowEntry(); };
        importedSources.SelectionChanged += delegate
        {
            var selected = importedSources.SelectedItem as ChatTopicSourceInfo;
            if (selected == null) return;
            Run(delegate
            {
                var source = library.LoadSource(selected.Id);
                feedName.Text = source == null || string.IsNullOrEmpty(source.FeedUrl) ? "" : source.Name;
                feedUrl.Text = source == null ? "" : source.FeedUrl ?? "";
                feedTopic.SelectedItem = ChatTopic.All.FirstOrDefault(item => source != null && item.Id == source.FeedTopic) ?? ChatTopic.All[0];
                feedAuto.IsChecked = source != null && source.RefreshAutomatically;
            }, "");
        };
    }

    private async void RefreshFeed()
    {
        var selected = importedSources.SelectedItem as ChatTopicSourceInfo;
        if (refreshingFeed || selected == null) return;
        refreshingFeed = true;
        feedback.Text = "正在读取订阅…";
        try
        {
            using (var client = new ChatTopicFeedClient())
            {
                int count = await library.RefreshFeedAsync(selected.Id, client, DateTimeOffset.UtcNow, CancellationToken.None);
                RefreshSources(selected.Id);
                feedback.Text = "已读取 " + count + " 条订阅素材。";
            }
        }
        catch (Exception error) { feedback.Text = error is ChatException ? error.Message : "订阅暂未刷新，请稍后重试。"; }
        finally { refreshingFeed = false; }
    }

    internal void Refresh()
    {
        Run(delegate
        {
            var options = library.LoadSettings();
            var source = library.LoadSource(ChatTopicLibrary.ManualId);
            enabled.IsChecked = options.Enabled;
            external.IsChecked = options.AllowExternalModel;
            sourceEnabled.IsChecked = source == null || source.Enabled;
            RefreshSources(null);
            ReloadEntries(null);
        }, "");
    }

    private void RefreshSources(string id)
    {
        var sources = library.ListImportedSources();
        importedSources.ItemsSource = sources;
        importedSources.SelectedItem = sources.FirstOrDefault(item => item.Id == id) ?? sources.FirstOrDefault();
    }

    private void SetImportedSource(bool enabled)
    {
        var selected = importedSources.SelectedItem as ChatTopicSourceInfo;
        if (selected != null) Run(delegate { library.SetSourceEnabled(selected.Id, enabled); RefreshSources(selected.Id); }, "来源状态已保存。");
    }

    private void ReloadEntries(string id)
    {
        var items = library.LoadItems(ChatTopicLibrary.ManualId).Where(item => item != null).ToList();
        entries.ItemsSource = items;
        entries.SelectedItem = items.FirstOrDefault(item => item.Id == id);
        ShowEntry();
    }

    private void ShowEntry()
    {
        var item = entries.SelectedItem as ChatTopicMaterial;
        title.Text = item == null ? "" : item.Title;
        excerpt.Text = item == null ? "" : item.Excerpt;
        url.Text = item == null ? "" : item.Url;
        var tags = item == null ? null : item.Topics;
        topic.SelectedItem = ChatTopic.All.FirstOrDefault(value => tags != null && tags.Contains(value.Id)) ?? ChatTopic.All[0];
        remove.IsEnabled = item != null;
    }

    private static void AddRow(Panel panel, string label, Control field)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(new TextBlock { Text = label, FontSize = 12, Width = 102, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap });
        row.Children.Add(field);
        panel.Children.Add(row);
    }

    private static TextBox AddField(Panel panel, string label, int height, int maxLength, bool multiline = false)
    {
        var field = ChatUi.Input("", multiline, height);
        field.MaxLength = maxLength;
        AutomationProperties.SetName(field, label);
        AddRow(panel, label, field);
        return field;
    }

    private void SaveOptions()
    {
        Run(delegate
        {
            library.SetSourceEnabled(ChatTopicLibrary.ManualId, sourceEnabled.IsChecked == true);
            library.SaveSettings(new ChatTopicLibrarySettings { Enabled = enabled.IsChecked == true, AllowExternalModel = external.IsChecked == true });
        }, "素材使用设置已保存。");
    }

    private void SaveEntry()
    {
        var current = entries.SelectedItem as ChatTopicMaterial;
        var selectedTopic = (ChatTopic)topic.SelectedItem;
        string id = current == null ? Guid.NewGuid().ToString("N") : current.Id;
        Run(delegate
        {
            library.Import(ChatTopicLibrary.ManualId, ChatTopicLibrary.ManualName, new[]
            {
                new ChatTopicMaterial { Id = id, Title = title.Text, Excerpt = excerpt.Text, Url = url.Text, Topics = new[] { selectedTopic.Id },
                    PublishedUtc = current == null ? null : current.PublishedUtc }
            }, DateTimeOffset.UtcNow);
            ReloadEntries(id);
        }, "素材已保存。");
    }

    private void DeleteEntry(Window owner)
    {
        var current = entries.SelectedItem as ChatTopicMaterial;
        if (current == null || !DialogTheme.Message(owner, "删除素材", "删除「" + current.Title + "」这条素材？", "删除")) return;
        Run(delegate { library.Remove(ChatTopicLibrary.ManualId, current.Id); ReloadEntries(null); }, "素材已删除。");
    }

    private void Run(Action action, string success)
    {
        try { action(); feedback.Text = success; }
        catch (ChatException error) { feedback.Text = error.Message; }
        catch (IOException) { feedback.Text = "素材库数据暂时无法读写，请重试。"; }
        catch (UnauthorizedAccessException) { feedback.Text = "素材库目录无法访问，请检查权限。"; }
    }
}
