using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed partial class ReminderDialog
{
    private const int HistoryBatchSize = 20;
    private int historyLimit;
    private readonly HashSet<string> expandedHistory = new HashSet<string>();

    private TextBox historySearch;
    private ComboBox historyPeriod, historyResult;
    private readonly Func<ReminderStore.HistoryEntry,string,string> recordResult;
    private TextBlock historyCount, historyFeedback;
    private DateTime historyToday;
    private ScrollViewer historyScroll;
    private List<ReminderStore.HistoryEntry> historySource;
    private HashSet<string> restorableIds;
    private bool resettingFilters;
    internal Action<Window,ReminderStore.HistoryEntry> FollowHistory;

    private UIElement HistoryPanel(Window side)
    {
        var body = new DockPanel();
        var tools = new StackPanel { Margin = new Thickness(12, 10, 12, 0) };
        DockPanel.SetDock(tools, Dock.Top);
        body.Children.Add(tools);
        var search = new DockPanel();
        var reset = new Button { Content = "重置", FontSize = 13, Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(8,0,0,0), ToolTip = "清除关键词和筛选条件" };
        DockPanel.SetDock(reset,Dock.Right);
        search.Children.Add(reset);
        historySearch = new TextBox { Height = 34, MaxLength = 100, FontSize = 14, Padding = new Thickness(9,4,9,4) };
        historySearch.Resources["EmptyInputHint"] = "搜索标题或日期  ·  Ctrl+F";
        System.Windows.Automation.AutomationProperties.SetName(historySearch, "搜索历史日程标题或日期");
        search.Children.Add(historySearch);
        tools.Children.Add(search);
        var filters = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0,8,0,0) };
        historyPeriod = new ComboBox { ItemsSource = new[] { "全部日期", "今天", "近 7 天", "近 30 天", "本月", "今年" },
            SelectedIndex = 0, Margin = new Thickness(0,0,4,0), FontSize = 13 };
        historyResult = new ComboBox { ItemsSource = new[] { "全部结果", "未确认", "已完成", "未完成", "已取消", "可恢复提醒", "已跳过" },
            SelectedIndex = 0, Margin = new Thickness(4,0,0,0), FontSize = 13 };
        System.Windows.Automation.AutomationProperties.SetName(historyPeriod, "历史日期范围");
        System.Windows.Automation.AutomationProperties.SetName(historyResult, "完成情况");
        filters.Children.Add(historyPeriod);
        filters.Children.Add(historyResult);
        tools.Children.Add(filters);
        historyCount = new TextBlock { FontSize = 12, Margin = new Thickness(2,9,0,0),
            Foreground = (Brush)FindResource("Muted") };
        var summary = new DockPanel();
        if (backupStore != null)
        {
            var backup = new Button { Content = "备份与恢复", FontSize = 12, Padding = new Thickness(8,3,8,3),
                Margin = new Thickness(5,5,0,0), ToolTip = "备份日程、从 JSON 合并恢复或导出筛选结果" };
            backup.Click += delegate { BackupWindow().ShowDialog(); };
            DockPanel.SetDock(backup,Dock.Right);
            summary.Children.Add(backup);
        }
        summary.Children.Add(historyCount);
        tools.Children.Add(summary);
        historyFeedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
            Margin = new Thickness(2,5,0,0), FontSize = 12 };
        tools.Children.Add(historyFeedback);
        historyScroll = new ScrollViewer { Content = allRows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.Children.Add(historyScroll);
        historySearch.TextChanged += delegate { FilterHistory(); };
        historyPeriod.SelectionChanged += delegate { FilterHistory(); };
        historyResult.SelectionChanged += delegate { FilterHistory(); };
        reset.Click += delegate {
            resettingFilters = true;
            historySearch.Clear();
            historyPeriod.SelectedIndex = historyResult.SelectedIndex = 0;
            resettingFilters = false;
            FilterHistory();
            historySearch.Focus();
        };
        side.PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e) {
            if (e.Key == System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                historySearch.Focus();
                historySearch.SelectAll();
                e.Handled = true;
            }
        };
        return body;
    }

    private void FilterHistory()
    {
        if (resettingFilters || historySource == null) return;
        historyLimit = HistoryBatchSize;
        historyFeedback.Visibility = Visibility.Collapsed;
        historyScroll.ScrollToTop();
        RenderHistory();
    }

    private void ShowHistoryRows(List<ReminderStore.HistoryEntry> history, List<ReminderEvent> restorable, DateTime today)
    {
        historyToday = today;
        historySource = history.OrderByDescending(item => item.ArchivedUtcTicks)
            .ThenByDescending(item => item.Event.Start, StringComparer.Ordinal).ToList();
        restorableIds = new HashSet<string>(restorable.Select(evt => evt.Id));
        RenderHistory();
    }

    // 日期按日程时段与筛选范围是否相交判断，跨午夜时两天都能查到。
    private void RenderHistory()
    {
        string term = historySearch.Text.Trim();
        int period = historyPeriod.SelectedIndex;
        DateTime from = period == 2 ? historyToday.AddDays(-6) : period == 3 ? historyToday.AddDays(-29) :
            period == 4 ? new DateTime(historyToday.Year,historyToday.Month,1) :
            period == 5 ? new DateTime(historyToday.Year,1,1) : historyToday;
        string first = from.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string after = historyToday.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string result = (string)historyResult.SelectedItem;
        var matches = historySource.Where(entry => {
            var item = entry.Event;
            if (term.Length != 0 && (item.Title ?? "").IndexOf(term,StringComparison.OrdinalIgnoreCase) < 0 &&
                !(item.Start ?? "").Contains(term) && !(item.End ?? "").Contains(term)) return false;
            if (period > 0 && (string.CompareOrdinal(item.End,first) < 0 || string.CompareOrdinal(item.Start,after) >= 0)) return false;
            if (result == "可恢复提醒") return restorableIds.Contains(item.Id);
            return result == "全部结果" || entry.Outcome == (result == "未确认" ? "完成情况未确认" : result);
        }).ToList();
        historyMatches = matches;
        allRows.Children.Clear();
        historyCount.Text = string.Format("匹配 {0} / {1} 项  ·  最近归档优先", matches.Count, historySource.Count);
        historyCount.TextWrapping = TextWrapping.Wrap;
        if (matches.Count == 0)
        {
            allRows.Children.Add(new TextBlock { Text = historyReadError ?? (historySource.Count == 0 ?
                "暂无历史日程" : "没有匹配的日程，试试重置筛选。"), TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource(historyReadError == null ? "Muted" : "Error") });
            return;
        }
        foreach (var entry in matches.Take(historyLimit))
            allRows.Children.Add(BuildHistoryRow(entry, restorableIds.Contains(entry.Event.Id)));
        if (matches.Count <= historyLimit) return;
        var more = new Button { Content = "再显示 " + Math.Min(HistoryBatchSize, matches.Count - historyLimit) + " 项",
            HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(10, 4, 10, 4) };
        more.Click += delegate { historyLimit += HistoryBatchSize; RenderHistory(); };
        allRows.Children.Add(more);
    }

    private void HistoryNotice(string text, bool failure)
    {
        historyFeedback.Text = text;
        historyFeedback.Foreground = (Brush)FindResource(failure ? "Error" : "Accent");
        historyFeedback.Visibility = Visibility.Visible;
    }

    private UIElement OutcomeEditor(ReminderStore.HistoryEntry entry)
    {
        var panel = new DockPanel { Margin = new Thickness(0,8,0,0) };
        var action = new Button { Content = "保存结果", Padding = new Thickness(10,4,10,4),
            Margin = new Thickness(8,0,0,0), IsEnabled = false, FontSize = 13 };
        action.SetResourceReference(StyleProperty, "PrimaryButton");
        DockPanel.SetDock(action,Dock.Right);
        panel.Children.Add(action);
        var values = new[] { "完成情况未确认", "已完成", "未完成" };
        var picker = new ComboBox { ItemsSource = new[] { "未确认", "已完成", "未完成" }, FontSize = 13,
            SelectedIndex = Math.Max(0,Array.IndexOf(values,entry.Outcome)) };
        System.Windows.Automation.AutomationProperties.SetName(picker,"补记完成情况");
        picker.SelectionChanged += delegate {
            action.IsEnabled = picker.SelectedIndex >= 0 && values[picker.SelectedIndex] != entry.Outcome;
        };
        action.Click += delegate {
            if (!action.IsEnabled) return;
            var value = values[picker.SelectedIndex];
            string failure = recordResult(entry, value);
            RefreshList();
            HistoryNotice(failure ?? ("结果已保存为「" + picker.SelectedItem + "」。"), failure != null);
        };
        panel.Children.Add(picker);
        return panel;
    }

    private FrameworkElement BuildHistoryRow(ReminderStore.HistoryEntry entry, bool canRestore)
    {
        var record = entry.Event;
        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = record.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        heading.Children.Add(new TextBlock { Text = record.Start + " · " + entry.Outcome, FontSize = 12,
            Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 2, 0, 0) });
        var row = new Expander { Header = heading, Foreground = (Brush)FindResource("Ink"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        System.Windows.Automation.AutomationProperties.SetName(row, record.Title + "，" + entry.Outcome);
        row.Expanded += delegate
        {
            expandedHistory.Add(record.Id);
            if (row.Content != null) return;
            var evt = record.ToEvent();
            string detail = "开始　" + record.Start + "\n结束　" + record.End;
            if (evt != null) detail += "\n提醒　" + ReminderStore.LevelDetail(evt);
            if (entry.ArchivedUtcTicks > 0 && entry.ArchivedUtcTicks <= DateTime.MaxValue.Ticks)
            {
                var archived = new DateTime(entry.ArchivedUtcTicks, DateTimeKind.Utc).ToLocalTime();
                detail += "\n归档　" + archived.ToString("yyyy-MM-dd HH:mm");
            }
            if (entry.ResultUtcTicks > 0 && entry.ResultUtcTicks <= DateTime.MaxValue.Ticks)
                detail += "\n补记　" + new DateTime(entry.ResultUtcTicks,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            var details = new StackPanel { Margin = new Thickness(24, 6, 4, 2) };
            details.Children.Add(new TextBlock { Text = detail, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                LineHeight = 19, Foreground = (Brush)FindResource("Ink") });
            if (canRestore && restore != null)
            {
                var undo = new Button { Content = "恢复提醒", HorizontalAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 6, 0, 0),
                    ToolTip = "将这条日程恢复到近期列表，继续提醒" };
                undo.Click += delegate
                {
                    string failure = restore(record.Id);
                    if (failure == null) expandedHistory.Remove(record.Id);
                    RefreshList();
                    HistoryNotice(failure ?? "已恢复到近期日程。", failure != null);
                };
                details.Children.Add(undo);
            }
            else if (recordResult != null && evt != null && evt.Status != ReminderStatus.Cancelled &&
                ReminderSchedule.ToUtc(evt.LocalEnd,TimeZoneInfo.Local) <= DateTimeOffset.Now)
                details.Children.Add(OutcomeEditor(entry));
            if (FollowHistory != null && evt != null && evt.Status != ReminderStatus.Cancelled)
            {
                var follow = ChatUi.Button("日程跟进",delegate { FollowHistory(allWindow,entry); });
                follow.HorizontalAlignment = HorizontalAlignment.Left;
                follow.Margin = new Thickness(0,8,0,0);
                follow.ToolTip = "加入聊天草稿、保存角色记忆或补充用户画像";
                details.Children.Add(follow);
            }
            row.Content = details;
        };
        row.Collapsed += delegate { expandedHistory.Remove(record.Id); };
        row.IsExpanded = expandedHistory.Contains(record.Id);
        return new Border { Background = (Brush)FindResource("Surface"), CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 5), Padding = new Thickness(8, 6, 8, 6), Child = row };
    }
}
