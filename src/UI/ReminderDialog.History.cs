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

    private void ShowHistoryRows(List<ReminderStore.HistoryEntry> history)
    {
        if (history.Count == 0)
        {
            allRows.Children.Add(new TextBlock { Text = historyReadError ?? "暂无历史日程", TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource(historyReadError == null ? "Muted" : "Error") });
            return;
        }
        foreach (var entry in history.OrderByDescending(item => item.ArchivedUtcTicks)
            .ThenByDescending(item => item.Event.Start, StringComparer.Ordinal).Take(historyLimit))
            allRows.Children.Add(BuildHistoryRow(entry));

        if (history.Count <= historyLimit) return;
        var more = new Button { Content = "再显示 " + Math.Min(HistoryBatchSize, history.Count - historyLimit) + " 项",
            HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(10, 4, 10, 4) };
        more.Click += delegate { historyLimit += HistoryBatchSize; RefreshList(); };
        allRows.Children.Add(more);
    }

    private FrameworkElement BuildHistoryRow(ReminderStore.HistoryEntry entry)
    {
        var record = entry.Event;
        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = record.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        heading.Children.Add(new TextBlock { Text = record.Start + " · " + entry.Outcome, FontSize = 11,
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
            row.Content = new TextBlock { Text = detail, FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 19,
                Margin = new Thickness(24, 6, 4, 2), Foreground = (Brush)FindResource("Ink") };
        };
        row.Collapsed += delegate { expandedHistory.Remove(record.Id); };
        row.IsExpanded = expandedHistory.Contains(record.Id);
        return new Border { Background = (Brush)FindResource("Surface"), CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 5), Padding = new Thickness(8, 6, 8, 6), Child = row };
    }
}
