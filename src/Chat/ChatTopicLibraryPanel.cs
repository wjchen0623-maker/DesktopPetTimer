using System;
using System.IO;
using System.Linq;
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

    internal ChatTopicLibraryPanel(ChatTopicLibrary library, Window owner)
    {
        this.library = library;
        Margin = new Thickness(0, 4, 0, 10);
        enabled = new CheckBox { Content = "使用生活话题素材" };
        external = new CheckBox { Content = "允许将摘录发送给配置的非本机模型" };
        sourceEnabled = new CheckBox { Content = "启用手动录入来源" };
        Children.Add(enabled);
        Children.Add(external);
        Children.Add(sourceEnabled);
        Children.Add(ChatUi.Hint("启用后，桌宠可以在你要求开个话题或空闲搭话时使用素材。摘录默认只发往本机模型。"));
        var saveOptions = ChatUi.Button("保存素材使用设置", SaveOptions);
        saveOptions.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(saveOptions);
        Children.Add(ChatUi.Hint("导入的外部素材来源"));
        importedSources = new ComboBox { DisplayMemberPath = "DisplayName" };
        Children.Add(importedSources);
        var sources = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        sources.Children.Add(ChatUi.Button("导入 JSON 素材包", delegate
        {
            var picker = new OpenFileDialog { Filter = "话题素材包 (*.json)|*.json", Title = "导入话题素材包" };
            if (picker.ShowDialog(owner) == true) Run(delegate { RefreshSources(library.ImportFile(picker.FileName, DateTimeOffset.UtcNow)); }, "素材包已导入。新来源需要手动启用。");
        }));
        sources.Children.Add(ChatUi.Button("启用来源", delegate { SetImportedSource(true); }));
        sources.Children.Add(ChatUi.Button("停用来源", delegate { SetImportedSource(false); }));
        Children.Add(sources);

        entries = new ComboBox { DisplayMemberPath = "Title", Margin = new Thickness(0, 12, 0, 4) };
        AutomationProperties.SetName(entries, "手动录入的素材");
        Children.Add(entries);
        title = AddField("素材标题", 34, ChatTopicMaterial.TitleLimit);
        topic = new ComboBox { ItemsSource = ChatTopic.All, DisplayMemberPath = "DisplayName", SelectedIndex = 0 };
        AutomationProperties.SetName(topic, "素材类别");
        Children.Add(topic);
        excerpt = AddField("摘录", 76, ChatTopicMaterial.ExcerptLimit, true);
        url = AddField("原文链接（可选）", 34, ChatTopicMaterial.UrlLimit);

        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(ChatUi.Button("新建素材", delegate { entries.SelectedIndex = -1; ShowEntry(); }));
        actions.Children.Add(ChatUi.Button("保存素材", SaveEntry, true));
        remove = ChatUi.Button("删除素材", delegate { DeleteEntry(owner); });
        actions.Children.Add(remove);
        Children.Add(actions);
        feedback = ChatUi.Hint("");
        Children.Add(feedback);
        entries.SelectionChanged += delegate { ShowEntry(); };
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

    private TextBox AddField(string label, int height, int maxLength, bool multiline = false)
    {
        Children.Add(ChatUi.Hint(label));
        var field = ChatUi.Input("", multiline, height);
        field.MaxLength = maxLength;
        AutomationProperties.SetName(field, label);
        Children.Add(field);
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
