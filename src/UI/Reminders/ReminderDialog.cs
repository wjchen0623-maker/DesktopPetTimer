using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

internal delegate bool ReminderSaveHandler(ReminderEvent evt, out string error);

/// <summary>
/// 日程管理窗口：列出未来几天的安排，新建 / 编辑 / 取消。
/// 窗口只负责收集输入；校验、持久化与调度都交给 PetWindow。
/// </summary>
internal sealed partial class ReminderDialog : Window
{
    private readonly IList<ReminderEvent> events;
    private readonly ReminderSaveHandler save;
    private readonly Func<string, bool> delete;
    private readonly Func<List<ReminderStore.HistoryEntry>> readHistory;
    private readonly Func<string, string> restore;
    private readonly DateTime now;
    private const double NumberFontSize = 18;
    private readonly StackPanel leadRow;
    private readonly StackPanel askRow;
    private readonly StackPanel remindRow;
    private readonly TextBlock editorHeading;
    private readonly TextBox title;
    private readonly ReminderDateTimeInput dateText;
    private Popup datePopup;
    private TextBlock monthLabel;
    private UniformGrid dayGrid;
    private DateTime dateMonth;
    private readonly ReminderDateTimeInput start;
    private readonly ReminderDateTimeInput end;
    private readonly ReminderDateTimeInput remind;
    private bool followStart = true, copyingStart;
    private readonly ComboBox leadUnit;
    private readonly TextBox lead;
    private readonly TextBox repeat;
    private readonly TextBlock repeatUnit;
    private string minuteInterval = "30", dayInterval = "1";
    private readonly ComboBox level;
    private readonly ComboBox ask;
    private readonly TextBox askLead;
    private readonly CheckBox important, modelGreeting;
    private readonly Func<ReminderQuietHours> getQuiet;
    private readonly Func<ReminderQuietHours, string> saveQuiet;
    private readonly TextBlock error;
    private string editingId;

    internal ReminderDialog(IList<ReminderEvent> events, ReminderSaveHandler save, Func<string, bool> delete, DateTime now,
        int visibleCount = DefaultVisibleCount, Func<int, bool> saveVisibleCount = null,
        Func<List<ReminderStore.HistoryEntry>> readHistory = null, Func<string, string> restore = null,
        Func<ReminderQuietHours> getQuiet = null, Func<ReminderQuietHours, string> saveQuiet = null,
        Action preview = null, Func<ReminderStore.HistoryEntry,string,string> recordResult = null,
        Func<string,string> skipCycle = null)
    {
        this.events = events ?? new List<ReminderEvent>();
        this.save = save;
        this.delete = delete;
        this.readHistory = readHistory;
        this.restore = restore;
        this.recordResult = recordResult;
        this.skipCycle = skipCycle;
        this.getQuiet = getQuiet;
        this.saveQuiet = saveQuiet;
        this.now = now;

        Title = "日程提醒 · 全局";
        ShowInTaskbar = false;
        Width = 540;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new StackPanel { Margin = new Thickness(16, 12, 16, 16) };
        DialogTheme.Apply(this, root);
        Resources["EmptyInputHint"] = "";

        AddEventList(root, visibleCount, saveVisibleCount, preview);

        root.Children.Add(new Border
        {
            BorderBrush = (Brush)FindResource("Outline"),
            BorderThickness = new Thickness(0, 1, 0, 1),
            Margin = new Thickness(0, 8, 0, 10),
            Height = 1
        });

        editorHeading = new TextBlock
        {
            Text = "新建事件",
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Accent"),
            FontSize = 13,
            Margin = new Thickness(0, 0, 0, 6)
        };
        root.Children.Add(editorHeading);

        var form = new StackPanel();
        root.Children.Add(new Border
        {
            Background = (Brush)FindResource("Surface"),
            BorderBrush = (Brush)FindResource("Outline"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 12),
            Margin = new Thickness(0, 0, 0, 2),
            Child = form
        });

        form.Children.Add(Caption("标题", "最多 60 字"));
        title = new TextBox { Margin = new Thickness(0, 4, 0, 8), MaxLength = ReminderEvent.TitleLimit };
        System.Windows.Automation.AutomationProperties.SetName(title, "事件标题");
        form.Children.Add(title);

        var dateRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        dateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        dateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var dateColumn = new StackPanel();
        dateColumn.Children.Add(Caption("日期", "年－月－日"));
        var dateInputs = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        dateText = new ReminderDateTimeInput(true, "事件日期", NumberFontSize);
        DockPanel.SetDock(dateText, Dock.Left);
        dateInputs.Children.Add(dateText);
        var pick = new Button { Width = 34, Height = 34, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(0), ToolTip = "打开日历选择日期" };
        pick.SetResourceReference(ContentControl.ContentTemplateProperty, "DisclosureIndicator");
        System.Windows.Automation.AutomationProperties.SetName(pick, "打开日历");
        pick.Click += delegate { OpenCalendar(); };
        dateInputs.Children.Add(pick);
        dateColumn.Children.Add(dateInputs);
        dateRow.Children.Add(dateColumn);
        var timeColumn = new StackPanel();
        Grid.SetColumn(timeColumn, 2);
        timeColumn.Children.Add(Caption("时间", "结束早于开始按次日计算"));
        var timeInputs = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        start = new ReminderDateTimeInput(false, "开始时间", NumberFontSize); DockPanel.SetDock(start, Dock.Left); timeInputs.Children.Add(start);
        timeInputs.Children.Add(new TextBlock { Text = " – ", VerticalAlignment = VerticalAlignment.Center });
        end = new ReminderDateTimeInput(false, "结束时间", NumberFontSize); timeInputs.Children.Add(end);
        timeColumn.Children.Add(timeInputs);
        dateRow.Children.Add(timeColumn);
        form.Children.Add(dateRow);
        AddRecurrence(form);

        form.Children.Add(Caption("提醒档位", ""));
        level = new ComboBox { Margin = new Thickness(0, 4, 0, 8) };
        level.Items.Add("第一档 · 定点提醒");
        level.Items.Add("第二档 · 提前重复提醒");
        level.Items.Add("第三档 · 提前重复 + 完成询问");
        level.SelectedIndex = 1;
        level.SelectionChanged += delegate { SyncLevelRows(); };
        System.Windows.Automation.AutomationProperties.SetName(level, "提醒档位");
        form.Children.Add(level);

        remindRow = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        remindRow.Children.Add(Caption("提醒时刻", "默认跟随开始，跨日时 00:00 至结束时刻按次日计算"));
        remind = new ReminderDateTimeInput(false, "提醒时刻", NumberFontSize);
        remindRow.Children.Add(remind);
        form.Children.Add(remindRow);
        start.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(delegate
        {
            if (followStart) CopyStartToReminder();
        }));
        remind.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(delegate
        {
            if (!copyingStart) followStart = remind.Text.Length == 0;
        }));
        remind.IsKeyboardFocusWithinChanged += delegate
        {
            if (!remind.IsKeyboardFocusWithin && remind.Text.Length == 0) CopyStartToReminder();
        };
        timeInputs.ToolTip = "← → 切换输入位置，↑ ↓ 或滚轮调整小时或分钟。";


        leadRow = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        leadRow.Children.Add(Caption("提前与间隔", "最多提前 " + ReminderEvent.MaxLeadDays + " 天"));
        var leadInputs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        leadInputs.Children.Add(new TextBlock { Text = "提前 ", VerticalAlignment = VerticalAlignment.Center });
        lead = NumberBox("2", "提前量");
        lead.MaxLength = 6;
        lead.Width = 88;
        leadInputs.Children.Add(lead);
        leadUnit = new ComboBox { Width = 72, VerticalAlignment = VerticalAlignment.Center };
        foreach (string unit in new[] { "分钟", "小时", "天" }) leadUnit.Items.Add(unit);
        System.Windows.Automation.AutomationProperties.SetName(leadUnit, "提前量单位");
        leadUnit.SelectedIndex = 1;
        leadInputs.Children.Add(leadUnit);
        leadInputs.Children.Add(new TextBlock { Text = "，每 ", VerticalAlignment = VerticalAlignment.Center });
        repeat = NumberBox("30", "重复间隔（分钟）");
        leadInputs.Children.Add(repeat);
        repeatUnit = new TextBlock { Text = " 分钟提醒", VerticalAlignment = VerticalAlignment.Center };
        leadInputs.Children.Add(repeatUnit);
        leadUnit.SelectionChanged += delegate(object sender, SelectionChangedEventArgs args)
        {
            bool wasDays = args.RemovedItems.Contains("天");
            if (wasDays == DailyInterval) return;
            if (wasDays) dayInterval = repeat.Text; else minuteInterval = repeat.Text;
            repeat.Text = DailyInterval ? dayInterval : minuteInterval;
            string unit = DailyInterval ? "天" : "分钟";
            repeatUnit.Text = " " + unit + "提醒";
            System.Windows.Automation.AutomationProperties.SetName(repeat, "重复间隔（" + unit + "）");
        };
        leadRow.Children.Add(leadInputs);
        form.Children.Add(leadRow);

        askRow = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        askRow.Children.Add(Caption("询问时机", "与重复提醒分开设置"));
        ask = new ComboBox { Margin = new Thickness(0, 4, 0, 0) };
        ask.Items.Add("事件结束时");
        ask.Items.Add("事件开始时");
        ask.Items.Add("事件开始前");
        ask.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(ask, "完成询问时机");
        var askInputs = new StackPanel { Orientation = Orientation.Horizontal };
        askInputs.Children.Add(ask);
        askLead = NumberBox("30", "询问提前分钟数");
        askLead.MaxLength = 6;
        askLead.Width = lead.Width;
        ReminderDateTimeInput.Connect(dateText, start, end, cycleEvery, cycleCount, remind, lead, repeat, askLead);
        NumberInputKeys.Step(lead, () => 0, () => ReminderEvent.MaxLeadMinutes / LeadFactor);
        NumberInputKeys.Step(repeat, () => DailyInterval ? 1 : ReminderEvent.MinRepeatMinutes,
            () => DailyInterval ? ReminderEvent.MaxRepeatDays : ReminderEvent.MaxRepeatMinutes);
        NumberInputKeys.Step(askLead, 1, ReminderEvent.MaxLeadMinutes);
        var offset = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        offset.Children.Add(askLead);
        offset.Children.Add(new TextBlock { Text = " 分钟", VerticalAlignment = VerticalAlignment.Center });
        ask.SelectionChanged += delegate { offset.Visibility = ask.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed; };
        askInputs.Children.Add(offset);
        askRow.Children.Add(askInputs);
        form.Children.Add(askRow);
        important = new CheckBox { Content = "重要日程，免打扰期间仍提醒", Margin = new Thickness(0, 4, 0, 0) };
        var eventOptions = new WrapPanel();
        eventOptions.Children.Add(important);
        modelGreeting = new CheckBox { Content = "允许模型为此日程生成问候", Margin = new Thickness(12, 4, 0, 0),
            ToolTip = "在聊天设置开启日程问候后，允许发送这条日程的标题、时段和询问类型。" };
        eventOptions.Children.Add(modelGreeting);
        form.Children.Add(eventOptions);

        BuildDatePopup();
        pick.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding("IsOpen") { Source = datePopup });

        error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Error"),
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 2, 0, 0)
        };
        root.Children.Add(error);

        var actions = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var close = new Button { Content = "关闭", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        close.Click += delegate { Close(); };
        DockPanel.SetDock(close, Dock.Right);
        actions.Children.Add(close);
        var saveButton = new Button { Content = "保存事件", IsDefault = true, ToolTip = "按 Enter 保存事件",
            Padding = new Thickness(12, 6, 12, 6) };
        datePopup.Opened += delegate { saveButton.IsDefault = false; };
        datePopup.Closed += delegate { saveButton.IsDefault = true; };
        saveButton.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        saveButton.Click += delegate { Commit(); };
        DockPanel.SetDock(saveButton, Dock.Right);
        actions.Children.Add(saveButton);
        var cancel = new Button { Content = "取消编辑", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
        cancel.Click += delegate { ResetEditor(DateTime.Now); };
        DockPanel.SetDock(cancel, Dock.Right);
        actions.Children.Add(cancel);
        cancelEdit = cancel;
        root.Children.Add(actions);

        ResetEditor(now);
        RefreshList();
        System.Windows.Input.FocusManager.SetFocusedElement(this, title);
    }

    private Button cancelEdit;

    private void UseTimerFont(System.Windows.Controls.Control box)
    {
        box.FontFamily = PetWindow.TimerFontFamily;
        box.FontWeight = FontWeights.Bold;
        box.FontSize = NumberFontSize;
        box.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "Ink");
    }

    private TextBlock Caption(string text, string hint)
    {
        var line = new TextBlock
        {
            Text = hint.Length == 0 ? text : text + "  ·  " + hint,
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 11
        };
        return line;
    }

    private TextBox NumberBox(string initial, string name)
    {
        var box = new TextBox
        {
            Text = initial, Width = 74, MaxLength = 4, Height = 34,
            Padding = new Thickness(8, 4, 8, 4),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        UseTimerFont(box);
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    private void BuildDatePopup()
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        Button previousYear = NavButton("«", "上一年", delegate { ShiftMonth(-12); });
        Button previousMonth = NavButton("‹", "上个月", delegate { ShiftMonth(-1); });
        Button nextMonth = NavButton("›", "下个月", delegate { ShiftMonth(1); });
        Button nextYear = NavButton("»", "下一年", delegate { ShiftMonth(12); });
        DockPanel.SetDock(previousYear, Dock.Left); header.Children.Add(previousYear);
        var yearHead = new DockPanel();
        DockPanel.SetDock(previousMonth, Dock.Left); yearHead.Children.Add(previousMonth);
        DockPanel.SetDock(nextMonth, Dock.Right); yearHead.Children.Add(nextMonth);
        monthLabel = new TextBlock
        {
            Text = now.ToString("yyyy年M月"), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, FontSize = 13
        };
        yearHead.Children.Add(monthLabel);
        header.Children.Add(yearHead);
        DockPanel.SetDock(nextYear, Dock.Right); header.Children.Add(nextYear);

        var week = new UniformGrid { Columns = 7, Margin = new Thickness(0, 2, 0, 4) };
        foreach (string name in new[] { "日", "一", "二", "三", "四", "五", "六" })
        {
            week.Children.Add(new TextBlock
            {
                Text = name, HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = (Brush)FindResource("Muted"), FontSize = 11
            });
        }
        dayGrid = new UniformGrid { Columns = 7, Rows = 6 };

        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(week);
        content.Children.Add(dayGrid);

        datePopup = new Popup
        {
            PlacementTarget = dateText,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = new Border
            {
                Background = (Brush)FindResource("Surface"),
                BorderBrush = (Brush)FindResource("Accent"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 6, 0, 0),
                Child = content
            }
        };
        dateMonth = new DateTime(now.Year, now.Month, 1);
        BuildCalendar();
    }

    private Button NavButton(string label, string tip, Action action)
    {
        var button = new Button
        {
            Content = label, Width = 26, Height = 26, Padding = new Thickness(0),
            FontSize = 14, ToolTip = tip
        };
        button.SetResourceReference(FrameworkElement.StyleProperty, "ReminderNavButton");
        System.Windows.Automation.AutomationProperties.SetName(button, tip);
        button.Click += delegate { action(); };
        return button;
    }

    private void OpenCalendar()
    {
        DateTime value;
        DateTime baseDay = TryParseDate(dateText.Text, out value) ? value : DateTime.Today;
        dateMonth = new DateTime(baseDay.Year, baseDay.Month, 1);
        BuildCalendar();
        datePopup.IsOpen = true;
    }

    private void ShiftMonth(int months)
    {
        int targetMonth = (dateMonth.Year - 1) * 12 + dateMonth.Month - 1 + months;
        if (targetMonth < 0 || targetMonth >= 9999 * 12) return;
        dateMonth = dateMonth.AddMonths(months);
        BuildCalendar();
    }

    private void BuildCalendar()
    {
        monthLabel.Text = dateMonth.ToString("yyyy年M月", CultureInfo.CurrentCulture);
        dayGrid.Children.Clear();
        DateTime selected;
        TryParseDate(dateText.Text, out selected);
        DateTime first = dateMonth;
        for (int index = 0; index < 42; index++)
        {
            long ticks = first.Ticks + (index - (int)first.DayOfWeek) * TimeSpan.TicksPerDay;
            if (ticks < 0 || ticks > DateTime.MaxValue.Ticks) { dayGrid.Children.Add(new Border()); continue; }
            DateTime day = new DateTime(ticks);
            var button = new Button
            {
                Content = day.Day.ToString(CultureInfo.CurrentCulture),
                Width = 32, Height = 27, Margin = new Thickness(1),
                Padding = new Thickness(0), FontSize = 12,
                Tag = day
            };
            button.SetResourceReference(FrameworkElement.StyleProperty, "ReminderDayButton");
            if (day.Month != dateMonth.Month) button.Foreground = (Brush)FindResource("Muted");
            if (day.Date == DateTime.Today)
            {
                button.BorderBrush = (Brush)FindResource("Accent");
                button.BorderThickness = new Thickness(1);
            }
            if (day.Date == selected.Date)
            {
                button.Background = (Brush)FindResource("Primary");
                button.BorderBrush = (Brush)FindResource("Accent");
                button.BorderThickness = new Thickness(1);
            }
            DateTime picked = day;
            button.Click += delegate
            {
                dateText.Text = picked.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                datePopup.IsOpen = false;
            };
            dayGrid.Children.Add(button);
        }
    }

    internal static bool TryParseDate(string text, out DateTime value)
    {
        value = DateTime.MinValue;
        string trimmed = (text ?? "").Normalize(System.Text.NormalizationForm.FormKC).Trim();
        if (trimmed.Length == 0) return false;
        string[] formats = { "yyyy-MM-dd", "yyyy-M-d", "yyyy/MM/dd", "yyyy/M/d", "yyyy.MM.dd", "yyyy.M.d" };
        if (DateTime.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value)) return true;
        return DateTime.TryParse(trimmed, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }

    private void SyncLevelRows()
    {
        bool atTime = level.SelectedIndex == 0;
        bool withAsk = level.SelectedIndex == 2;
        remindRow.Visibility = atTime ? Visibility.Visible : Visibility.Collapsed;
        leadRow.Visibility = atTime ? Visibility.Collapsed : Visibility.Visible;
        askRow.Visibility = withAsk ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyStartToReminder()
    {
        copyingStart = true;
        remind.Text = start.Text;
        copyingStart = false;
    }

    private void LoadEditor(ReminderEvent evt)
    {
        editingId = evt.Id;
        editorHeading.Text = "编辑事件";
        cancelEdit.Visibility = Visibility.Visible;
        title.Text = evt.Title;
        important.IsChecked = evt.Important;
        modelGreeting.IsChecked = false;
        dateText.Text = evt.LocalStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        start.Text = evt.LocalStart.ToString("H:mm", CultureInfo.InvariantCulture);
        end.Text = evt.LocalEnd.ToString("H:mm", CultureInfo.InvariantCulture);
        followStart = evt.Level != ReminderLevel.AtTime || evt.LocalRemindAt == evt.LocalStart;
        if (followStart) CopyStartToReminder();
        else remind.Text = evt.LocalRemindAt.ToString("H:mm", CultureInfo.InvariantCulture);
        level.SelectedIndex = (int)evt.Level - 1;
        SetIntervals(evt.LeadMinutes, evt.RepeatMinutes);
        LoadRecurrence(evt);
        modelGreeting.IsChecked = evt.AllowModelGreeting;
        askLead.Text = evt.AskLeadMinutes.ToString(CultureInfo.InvariantCulture);
        ask.SelectedIndex = evt.AskTiming == ReminderAskTiming.BeforeStart ? 2 : evt.AskTiming == ReminderAskTiming.AtStart ? 1 : 0;
        error.Visibility = Visibility.Collapsed;
        SyncLevelRows();
    }

    private void ResetEditor(DateTime current)
    {
        editingId = null;
        editorHeading.Text = "新建事件";
        cancelEdit.Visibility = Visibility.Collapsed;
        title.Text = "";
        important.IsChecked = false;
        modelGreeting.IsChecked = false;
        dateText.Text = current.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        start.Text = current.ToString("HH:mm", CultureInfo.InvariantCulture);
        int endHour = (current.Hour + (current.Minute == 0 ? 1 : 2)) % 24;
        end.Text = endHour.ToString("00", CultureInfo.InvariantCulture) + ":00";
        followStart = true;
        CopyStartToReminder();
        level.SelectedIndex = 1;
        SetIntervals(120, 30);
        LoadRecurrence(null);
        askLead.Text = "30";
        ask.SelectedIndex = 0;
        error.Visibility = Visibility.Collapsed;
        SyncLevelRows();
    }

    private bool DailyInterval { get { return leadUnit.SelectedIndex == 2; } }
    private int LeadFactor { get { return DailyInterval ? ReminderEvent.MinutesPerDay : leadUnit.SelectedIndex == 1 ? 60 : 1; } }

    private void SetIntervals(int minutes, int interval)
    {
        leadUnit.SelectedIndex = ReminderEvent.IsDayInterval(interval) ? 2 :
            minutes > 0 && minutes % 60 == 0 ? 1 : 0;
        lead.Text = (minutes / LeadFactor).ToString(CultureInfo.InvariantCulture);
        minuteInterval = DailyInterval ? "30" : interval.ToString(CultureInfo.InvariantCulture);
        dayInterval = DailyInterval ? (interval / ReminderEvent.MinutesPerDay).ToString(CultureInfo.InvariantCulture) : "1";
        repeat.Text = DailyInterval ? dayInterval : minuteInterval;
    }

    private void Commit()
    {
        DateTime day;
        if (!TryParseDate(dateText.Text, out day)) { ShowError("日期格式应为 2026-12-02。"); return; }
        TimeSpan startTime, endTime, remindTime;
        if (string.IsNullOrWhiteSpace(title.Text)) { ShowError("请填写事件标题。"); return; }
        if (!TryParseTime(start.Text, out startTime)) { ShowError("开始时间格式应为 15:00。"); return; }
        if (!TryParseTime(end.Text, out endTime)) { ShowError("结束时间格式应为 16:00。"); return; }
        remindTime = startTime;
        if (level.SelectedIndex == 0 && !string.IsNullOrWhiteSpace(remind.Text) && !TryParseTime(remind.Text, out remindTime))
        { ShowError("请填写有效的提醒时刻，例如 15:00。"); return; }
        int leadValue = 120, repeatValue = 30;
        if (level.SelectedIndex != 0 && (!int.TryParse(lead.Text.Trim(), out leadValue) || !int.TryParse(repeat.Text.Trim(), out repeatValue)))
        { ShowError("提前量和重复间隔都需要填写整数。"); return; }
        if (level.SelectedIndex != 0)
        {
            if (leadValue < 0 || leadValue > ReminderEvent.MaxLeadMinutes / LeadFactor)
            { ShowError("最多可提前 " + ReminderEvent.MaxLeadDays + " 天，请检查数值和单位。"); return; }
            leadValue *= LeadFactor;
            if (DailyInterval)
            {
                if (repeatValue < 1 || repeatValue > ReminderEvent.MaxRepeatDays)
                { ShowError("重复间隔应在 1–" + ReminderEvent.MaxRepeatDays + " 天之间。"); return; }
                repeatValue *= ReminderEvent.MinutesPerDay;
            }
            else if (repeatValue < ReminderEvent.MinRepeatMinutes || repeatValue > ReminderEvent.MaxRepeatMinutes)
            { ShowError("重复间隔应在 " + ReminderEvent.MinRepeatMinutes + "–" + ReminderEvent.MaxRepeatMinutes + " 分钟之间。"); return; }
        }
        int askMinutes = 30;
        if (level.SelectedIndex == 2 && ask.SelectedIndex == 2 && (!int.TryParse(askLead.Text, out askMinutes) ||
            askMinutes < 1 || askMinutes > ReminderEvent.MaxLeadMinutes))
        { ShowError("询问提前量应为 1 至 " + ReminderEvent.MaxLeadMinutes + " 分钟。"); return; }
        DateTime endDate = day.Date;
        if (endTime < startTime)
        {
            if (endDate == DateTime.MaxValue.Date) { ShowError("结束日期超出日历范围。"); return; }
            endDate = endDate.AddDays(1);
        }

        var evt = new ReminderEvent
        {
            Id = editingId ?? Guid.NewGuid().ToString("N"),
            Title = title.Text,
            LocalStart = day.Date.Add(startTime),
            LocalEnd = endDate.Add(endTime),
            Level = (ReminderLevel)(level.SelectedIndex + 1),
            LocalRemindAt = ReminderEvent.ResolveReminderTime(day.Date.Add(startTime), endDate.Add(endTime), remindTime),
            LeadMinutes = leadValue,
            RepeatMinutes = repeatValue,
            AskLeadMinutes = askMinutes,
            Important = important.IsChecked == true,
            AllowModelGreeting = modelGreeting.IsChecked == true,
            AskTiming = ask.SelectedIndex == 2 ? ReminderAskTiming.BeforeStart : ask.SelectedIndex == 1 ? ReminderAskTiming.AtStart : ReminderAskTiming.AtEnd
        };
        ReminderEvent existing = editingId == null ? null : events.FirstOrDefault(item => item.Id == editingId);
        if (editingId != null && existing == null) { ShowError("原日程已移除，请重新新建。"); return; }
        // 只改标题等属性时，保留旧版本已经保存的完整提醒日期，避免重复触发。
        if (existing != null && existing.Level == ReminderLevel.AtTime && evt.Level == ReminderLevel.AtTime &&
            existing.LocalStart == evt.LocalStart && existing.LocalEnd == evt.LocalEnd &&
            existing.LocalRemindAt.TimeOfDay == remindTime)
            evt.LocalRemindAt = existing.LocalRemindAt;
        string failure;
        failure = ApplyRecurrence(evt,existing);
        if (failure != null || !save(evt, out failure)) { ShowError(failure); return; }
        RefreshList();
        ResetEditor(DateTime.Now);
    }

    private void ShowError(string message)
    {
        error.Text = message ?? "保存失败。";
        error.Visibility = Visibility.Visible;
    }

    internal static bool TryParseTime(string text, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        string[] parts = (text ?? "").Normalize(System.Text.NormalizationForm.FormKC).Trim().Split(':');
        int hour, minute = 0;
        if (parts.Length == 0 || parts.Length > 2 || !int.TryParse(parts[0], out hour)) return false;
        if (parts.Length == 2 && !int.TryParse(parts[1], out minute)) return false;
        if (hour < 0 || hour > 23 || minute < 0 || minute > 59) return false;
        value = new TimeSpan(hour, minute, 0);
        return true;
    }
}
