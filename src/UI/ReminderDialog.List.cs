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
    private Button overflowButton;
    private enum ListView { Upcoming, History }
    private ListView sideView;
    private string historyReadError;
    private ComboBox countPicker;
    private Window allWindow;
    private TextBlock historyError;
    private DateTimeOffset nextEnd = DateTimeOffset.MaxValue;
    private DateTimeOffset nextPreview = DateTimeOffset.MaxValue;
    private readonly Dictionary<TextBlock, ReminderEvent> previewRows = new Dictionary<TextBlock, ReminderEvent>();
    private readonly System.Windows.Threading.DispatcherTimer expiryTimer = new System.Windows.Threading.DispatcherTimer();

    internal void SetHistoryError(string message)
    {
        string notice = backupStore == null ? null : backupStore.RecoveryNotice;
        repairButton.Visibility = backupStore != null && backupStore.CanRepair ? Visibility.Visible : Visibility.Collapsed;
        historyError.Text = notice ?? (message == null ? historyReadError : "日程历史暂未保存，将自动重试。" + message);
        historyError.Visibility = string.IsNullOrEmpty(historyError.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void RefreshIfExpired(DateTimeOffset now)
    {
        if (now >= nextEnd || historyReadError != null ||
            (historySource != null && historyToday != now.LocalDateTime.Date)) RefreshListAt(now);
        else if (now >= nextPreview) RefreshPreviews(now);
    }


    private void AddEventList(Panel root, int count, Func<int, bool> saveCount, Action preview)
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
        if (getQuiet != null && saveQuiet != null)
        {
            var quiet = new Button { Content = "免打扰", Margin = historyButton.Margin, FontSize = 12, Padding = historyButton.Padding };
            quiet.Click += delegate { EditQuietHours(); };
            navigation.Children.Add(quiet);
        }
        if (preview != null)
        {
            var button = new Button { Content = "预览", Margin = historyButton.Margin, FontSize = 12, Padding = historyButton.Padding,
                ToolTip = "预览当前角色的台词和特效，再次点击关闭。请先处理或收起正在显示的提醒。" };
            button.Click += delegate { preview(); };
            navigation.Children.Add(button);
        }
        header.Children.Add(navigation);
        root.Children.Add(header);
        historyError = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Foreground = (Brush)FindResource("Error"), Visibility = Visibility.Collapsed };
        root.Children.Add(historyError);
        repairButton = new Button { Content = "修复日程", Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,4,0,8) };
        repairButton.Click += delegate { RepairEvents(); };
        root.Children.Add(repairButton);
        expiryTimer.Tick += delegate { RefreshList(); };
        Closed += delegate { expiryTimer.Stop(); };
        listPanel = new StackPanel();
        root.Children.Add(listPanel);
        overflowButton = new Button { HorizontalAlignment = HorizontalAlignment.Left, FontSize = 12,
            Padding = new Thickness(10, 4, 10, 4) };
        overflowButton.Click += delegate { OpenEventList(ListView.Upcoming); };
        root.Children.Add(overflowButton);
        LocationChanged += delegate { PositionAllEvents(); };
        SizeChanged += delegate { PositionAllEvents(); };
    }

    internal void RefreshList() { RefreshListAt(DateTimeOffset.Now); }

    private void RefreshListAt(DateTimeOffset now)
    {
        var upcoming = events.Where(item => item.IsCurrent(now, TimeZoneInfo.Local)).OrderBy(item => item.LocalStart).ToList();
        var history = new List<ReminderStore.HistoryEntry>();
        historyReadError = null;
        try { if (allWindow != null && sideView == ListView.History && readHistory != null) history = readHistory(); }
        catch (IOException ex) { historyReadError = "无法读取历史日程。" + ex.Message; }
        catch (UnauthorizedAccessException ex) { historyReadError = "无法读取历史日程。" + ex.Message; }
        var completed = ReminderStore.RestorableEvents(history, events, now, TimeZoneInfo.Local);
        SetHistoryError(null);
        expiryTimer.Stop();
        nextEnd = upcoming.Concat(completed).Select(item => ReminderSchedule.ToUtc(item.LocalEnd, TimeZoneInfo.Local))
            .Concat(upcoming.Where(item => item.SnoozeUntilUtcTicks > now.UtcTicks)
                .Select(item => new DateTimeOffset(item.SnoozeUntilUtcTicks,TimeSpan.Zero)))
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
            modelGreeting.IsChecked = false;
            LoadRecurrence(null);
            ShowError("原日程已移出近期列表。已清除模型授权，调整时间后可另存为新日程。");
        }
        previewRows.Clear();
        listPanel.Children.Clear();
        foreach (var evt in upcoming.Take(visibleLimit)) listPanel.Children.Add(BuildRow(evt));
        if (upcoming.Count == 0)
            listPanel.Children.Add(new TextBlock { Text = "暂无日程", FontSize = 12, Foreground = (Brush)FindResource("Muted") });
        int folded = upcoming.Count - visibleLimit;
        overflowButton.Visibility = folded > 0 ? Visibility.Visible : Visibility.Collapsed;
        overflowButton.Content = "另有 " + folded + " 项　查看全部日程 ›";
        if (allRows != null)
        {
            allRows.Children.Clear();
            if (sideView == ListView.History) ShowHistoryRows(history, completed, now.LocalDateTime.Date);
            else
            {
                foreach (var evt in upcoming) allRows.Children.Add(BuildRow(evt));
                if (upcoming.Count == 0) allWindow.Close();
            }
        }
        RefreshPreviews(now);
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
        string heading = view == ListView.History ? "历史日程" : "全部日程";
        var side = new Window { Title = heading, Owner = this, Width = view == ListView.History ? 390 : 360, SizeToContent = SizeToContent.Height,
            ShowInTaskbar = false, Topmost = Topmost, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual };
        allWindow = side;
        if (view == ListView.History) DialogTheme.Apply(side, HistoryPanel(side), true, false);
        else DialogTheme.Apply(side, allRows, true);
        side.Closed += delegate
        {
            if (sideView == ListView.Upcoming)
                foreach (var block in previewRows.Keys.Where(b => allRows.IsAncestorOf(b)).ToList()) previewRows.Remove(block);
            allWindow = null; allRows = null;
            historySource = historyMatches = null; restorableIds = null; historyScroll = null; historySearch = null;
            historyPeriod = historyResult = null; historyCount = historyFeedback = null;
        };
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
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = evt.Title, ToolTip = evt.Title, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)FindResource(evt.Status == ReminderStatus.Pending ? "Ink" : "Muted")
        });
        var summary = new TextBlock { Foreground = (Brush)FindResource("Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        previewRows.Add(summary, evt);
        Grid.SetRow(summary, 1);
        Grid.SetColumnSpan(summary, 2);
        grid.Children.Add(summary);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(buttons, 1);
        AddEditButtons(buttons, evt);
        grid.Children.Add(buttons);
        return new Border
        {
            Background = (Brush)FindResource("Surface"),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 10, 7),
            Child = grid
        };
    }

    // 只更改摘要，不重建历史侧栏、按钮或正在输入的表单。
    internal void RefreshPreviews(DateTimeOffset now, ReminderEvent changed = null)
    {
        var zone = TimeZoneInfo.Local;
        var quiet = getQuiet == null ? null : getQuiet();
        if (changed == null) nextPreview = now.AddMinutes(1);
        foreach (var row in previewRows)
        {
            var evt = row.Value;
            if (changed != null && changed != evt) continue;
            var next = ReminderSchedule.NextNotification(evt, now, zone, quiet);
            if (next.HasValue && next > now && next < nextPreview) nextPreview = next.Value;
            string when = !next.HasValue ? "本次无后续提醒" : next <= now ? "已到提醒时间" :
                "下次提醒 " + next.Value.LocalDateTime.ToString(next.Value.LocalDateTime.Year == now.LocalDateTime.Year ?
                    "M/d HH:mm" : "yyyy/M/d HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            string policy = evt.Important ? "重要，忽略免打扰" : quiet != null && quiet.Enabled ? "遵守免打扰" : "";
            string scope = !evt.AllowModelGreeting ? "模型问候未授权" :
                evt.Recurrence != null && evt.Recurrence.HasNext ? "模型问候授权本次及以后" : "模型问候授权本次";
            string status = evt.StatusText(now.LocalDateTime);
            if (evt.PendingCard.HasValue) status = "待回应";
            else if (!evt.Important && evt.SnoozeUntilUtcTicks > 0 && quiet != null && evt.SnoozeUntilUtcTicks <= now.UtcTicks &&
                quiet.Contains(new DateTimeOffset(evt.SnoozeUntilUtcTicks, TimeSpan.Zero), zone)) status = "稍后提醒已因免打扰跳过";
            else if (!next.HasValue && !evt.Muted) status = "";
            row.Key.Text = evt.RangeText() + " · " + evt.LevelText() + (status == "" ? "" : " · " + status) +
                (evt.Recurrence == null ? "" : "\n" + evt.Recurrence.Label) + "\n" +
                when + (policy == "" ? "" : " · " + policy) +
                (policy != "" && sideView == ListView.Upcoming && allRows != null && allRows.IsAncestorOf(row.Key) ? "\n" : " · ") + scope;
        }
    }

    private void AddEditButtons(Panel buttons, ReminderEvent evt)
    {
        var edit = new Button { Content = "编辑", Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Margin = new Thickness(8, 0, 0, 0) };
        edit.Click += delegate { LoadEditor(evt); if (allWindow != null) allWindow.Close(); title.Focus(); };
        var remove = new Button { Content = "删除", Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Margin = new Thickness(6, 0, 0, 0) };
        remove.Click += delegate
        {
            string prompt = evt.Recurrence == null ? "删除“" + evt.Title + "”？之后的提醒都会取消。" :
                "删除“" + evt.Title + "”本次及以后的日程？已有历史记录将保留。只取消本次可选择「跳过」。";
            if (!DialogTheme.Message(allWindow ?? this, "日程提醒", prompt, "删除")) return;
            if (!delete(evt.Id)) { ShowError("删除未能写入本地文件，请检查配置目录权限。"); return; }
            if (editingId == evt.Id) ResetEditor(DateTime.Now);
            RefreshList();
        };
        buttons.Children.Add(edit);
        if (evt.Recurrence != null && skipCycle != null)
        {
            var skip = new Button { Content = "跳过", ToolTip = "只跳过本次，后续照常提醒",
                Padding = remove.Padding, FontSize = remove.FontSize, Margin = remove.Margin };
            skip.Click += delegate {
                if (!DialogTheme.Message(allWindow ?? this,"日程提醒","跳过“" + evt.Title + "”的本次安排？本次将归入历史，其他日期不受影响。","跳过本次")) return;
                string reason = skipCycle(evt.Id);
                if (reason != null) { ShowError(reason); return; }
                if (editingId == evt.Id) ResetEditor(DateTime.Now);
                RefreshList();
            };
            buttons.Children.Add(skip);
        }
        buttons.Children.Add(remove);
    }

}
