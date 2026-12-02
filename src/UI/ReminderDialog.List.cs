using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

internal sealed partial class ReminderDialog
{
    internal const int DefaultVisibleCount = 3;
    internal const int MaxVisibleCount = 10;
    private int visibleLimit;
    private StackPanel listPanel, allRows;
    private Button overflowButton, completedButton;
    private enum ListView { Upcoming, Restorable, History }
    private ListView sideView;
    private string historyReadError;
    private ComboBox countPicker;
    private Window allWindow;
    private TextBlock historyError;
    private DateTimeOffset nextEnd = DateTimeOffset.MaxValue;
    private readonly System.Windows.Threading.DispatcherTimer expiryTimer = new System.Windows.Threading.DispatcherTimer();

    internal void SetHistoryError(string message)
    {
        historyError.Text = message == null ? historyReadError : "日程历史暂未保存，将自动重试。" + message;
        historyError.Visibility = string.IsNullOrEmpty(historyError.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void RefreshIfExpired(DateTimeOffset now)
    {
        if (now >= nextEnd || historyReadError != null) RefreshListAt(now);
    }


    private void AddEventList(Panel root, int count, Func<int, bool> saveCount)
    {
        visibleLimit = count;
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var options = new StackPanel { Orientation = Orientation.Horizontal };
        options.Children.Add(new TextBlock { Text = "默认显示", FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 0, 6, 0) });
        countPicker = new ComboBox { Width = 76 };
        for (int i = 0; i <= MaxVisibleCount; i++) countPicker.Items.Add(i + " 项");
        System.Windows.Automation.AutomationProperties.SetName(countPicker, "默认显示日程数量");
        countPicker.SelectedIndex = count;
        countPicker.SelectionChanged += delegate
        {
            int requested = countPicker.SelectedIndex;
            if (requested == visibleLimit || requested < 0) return;
            if (saveCount != null && !saveCount(requested))
            {
                countPicker.SelectedIndex = visibleLimit;
                ShowError("显示数量未能保存，请检查偏好文件。");
                return;
            }
            visibleLimit = requested;
            RefreshList();
        };
        options.Children.Add(countPicker);
        DockPanel.SetDock(options, Dock.Right);
        header.Children.Add(options);
        var navigation = new StackPanel { Orientation = Orientation.Horizontal };
        navigation.Children.Add(new TextBlock { Text = "近期日程", FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center });
        var historyButton = new Button { Content = "历史日程", FontSize = 12, Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        historyButton.Click += delegate { OpenEventList(ListView.History); };
        navigation.Children.Add(historyButton);
        header.Children.Add(navigation);
        root.Children.Add(header);
        historyError = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Foreground = (Brush)FindResource("Error"), Visibility = Visibility.Collapsed };
        root.Children.Add(historyError);
        expiryTimer.Tick += delegate { RefreshList(); };
        Closed += delegate { expiryTimer.Stop(); };
        listPanel = new StackPanel();
        root.Children.Add(listPanel);
        overflowButton = new Button { HorizontalAlignment = HorizontalAlignment.Left, FontSize = 12,
            Padding = new Thickness(10, 4, 10, 4) };
        overflowButton.Click += delegate { OpenEventList(ListView.Upcoming); };
        var listActions = new WrapPanel();
        listActions.Children.Add(overflowButton);
        completedButton = new Button { FontSize = 12, Padding = new Thickness(10, 4, 10, 4),
            ToolTip = "原定结束时间前，可以恢复误点完成的日程。" };
        completedButton.Click += delegate { OpenEventList(ListView.Restorable); };
        listActions.Children.Add(completedButton);
        root.Children.Add(listActions);
        LocationChanged += delegate { PositionAllEvents(); };
        SizeChanged += delegate { PositionAllEvents(); };
    }

    internal void RefreshList() { RefreshListAt(DateTimeOffset.Now); }

    private void RefreshListAt(DateTimeOffset now)
    {
        var upcoming = events.Where(item => item.IsCurrent(now, TimeZoneInfo.Local)).OrderBy(item => item.LocalStart).ToList();
        var history = new List<ReminderStore.HistoryEntry>();
        historyReadError = null;
        try { if (readHistory != null) history = readHistory(); }
        catch (IOException ex) { historyReadError = "无法读取历史日程。" + ex.Message; }
        catch (UnauthorizedAccessException ex) { historyReadError = "无法读取历史日程。" + ex.Message; }
        var completed = ReminderStore.RestorableEvents(history, events, now, TimeZoneInfo.Local);
        SetHistoryError(null);
        expiryTimer.Stop();
        nextEnd = upcoming.Concat(completed).Select(item => ReminderSchedule.ToUtc(item.LocalEnd, TimeZoneInfo.Local))
            .DefaultIfEmpty(DateTimeOffset.MaxValue).Min();
        if (nextEnd != DateTimeOffset.MaxValue)
        {
            expiryTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Math.Min(TimeSpan.FromDays(1).TotalMilliseconds, (nextEnd - now).TotalMilliseconds)));
            expiryTimer.Start();
        }
        if (editingId != null && !upcoming.Any(item => item.Id == editingId))
        {
            editingId = null;
            cancelEdit.Visibility = Visibility.Collapsed;
            editorHeading.Text = "新建事件";
            ShowError("原日程已移出近期列表。调整时间后可以另存为新日程。");
        }
        listPanel.Children.Clear();
        foreach (var evt in upcoming.Take(visibleLimit)) listPanel.Children.Add(BuildRow(evt));
        if (upcoming.Count == 0)
            listPanel.Children.Add(new TextBlock { Text = "暂无日程", FontSize = 12, Foreground = (Brush)FindResource("Muted") });
        int folded = upcoming.Count - visibleLimit;
        overflowButton.Visibility = folded > 0 ? Visibility.Visible : Visibility.Collapsed;
        overflowButton.Content = "另有 " + folded + " 项　查看全部日程 ›";
        completedButton.Content = "可恢复的已完成日程（" + completed.Count + "）";
        completedButton.Margin = new Thickness(folded > 0 ? 6 : 0, 0, 0, 0);
        completedButton.Visibility = completed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (allRows != null)
        {
            allRows.Children.Clear();
            if (sideView == ListView.History) { ShowHistoryRows(history); return; }
            var rows = sideView == ListView.Restorable ? completed : upcoming;
            foreach (var evt in rows) allRows.Children.Add(BuildRow(evt));
            if (rows.Count == 0) allWindow.Close();
        }
    }

    private void OpenEventList(ListView view)
    {
        if (allWindow != null && sideView == view)
        {
            if (view == ListView.History) allWindow.Close();
            else allWindow.Activate();
            return;
        }
        if (allWindow != null) allWindow.Close();
        sideView = view;
        expandedHistory.Clear();
        historyLimit = HistoryBatchSize;
        allRows = new StackPanel { Margin = new Thickness(12, 8, 12, 10) };
        string heading = view == ListView.History ? "历史日程" : view == ListView.Restorable ? "可恢复的已完成日程" : "全部日程";
        var side = new Window { Title = heading, Owner = this, Width = view == ListView.History ? 390 : 360, SizeToContent = SizeToContent.Height,
            ShowInTaskbar = false, Topmost = Topmost, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual };
        allWindow = side;
        DialogTheme.Apply(side, allRows, true);
        side.Closed += delegate { allWindow = null; allRows = null; };
        side.SizeChanged += delegate { PositionAllEvents(); };
        RefreshList();
        if (allWindow == null) return;
        PositionAllEvents();
        side.Show();
    }

    private void PositionAllEvents()
    {
        if (allWindow == null || !IsLoaded) return;
        var source = PresentationSource.FromVisual(this);
        if (source == null) return;
        var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
        var transform = source.CompositionTarget.TransformFromDevice;
        var work = new Rect(transform.Transform(new Point(area.Left, area.Top)), transform.Transform(new Point(area.Right, area.Bottom)));
        allWindow.MaxHeight = Math.Max(120, work.Height - 16);
        double right = Left + ActualWidth - 6;
        double left = Left - allWindow.Width + 6;
        double x = right + allWindow.Width <= work.Right ? right : left;
        allWindow.Left = Math.Max(work.Left, Math.Min(x, work.Right - allWindow.Width));
        allWindow.Top = Math.Max(work.Top, Math.Min(Top, work.Bottom - allWindow.ActualHeight));
    }

    private FrameworkElement BuildRow(ReminderEvent evt)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel();
        text.Children.Add(new TextBlock
        {
            Text = evt.Title,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)FindResource(evt.Status == ReminderStatus.Pending ? "Ink" : "Muted")
        });
        text.Children.Add(new TextBlock
        {
            Text = evt.RangeText() + " · " + evt.LevelText() + " · " + evt.StatusText(DateTime.Now),
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 11
        });
        grid.Children.Add(text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(buttons, 1);
        if (evt.Status == ReminderStatus.Done)
        {
            var undo = new Button { Content = "恢复提醒", Padding = new Thickness(8, 3, 8, 3), FontSize = 11,
                Margin = new Thickness(8, 0, 0, 0), ToolTip = "恢复这项日程的提醒安排" };
            undo.Click += delegate
            {
                string failure = restore(evt.Id);
                RefreshList();
                if (failure != null) ShowError(failure);
            };
            buttons.Children.Add(undo);
        }
        else AddEditButtons(buttons, evt);
        grid.Children.Add(buttons);
        return new Border
        {
            Background = (Brush)FindResource("Surface"),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 10, 7),
            Child = grid
        };
    }

    private void AddEditButtons(Panel buttons, ReminderEvent evt)
    {
        var edit = new Button { Content = "编辑", Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Margin = new Thickness(8, 0, 0, 0) };
        edit.Click += delegate { LoadEditor(evt); if (allWindow != null) allWindow.Close(); title.Focus(); };
        var remove = new Button { Content = "删除", Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Margin = new Thickness(6, 0, 0, 0) };
        remove.Click += delegate
        {
            if (MessageBox.Show(this, "删除“" + evt.Title + "”？之后的提醒都会取消。", "日程提醒",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            if (!delete(evt.Id)) { ShowError("删除未能写入本地文件，请检查配置目录权限。"); return; }
            if (editingId == evt.Id) ResetEditor(DateTime.Now);
            RefreshList();
        };
        buttons.Children.Add(edit);
        buttons.Children.Add(remove);
    }

}
