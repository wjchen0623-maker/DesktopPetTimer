using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

internal sealed partial class ReminderDialog
{
    private readonly Func<string,string> skipCycle;
    private ComboBox cycleUnit, cycleScope;
    private StackPanel cycleRow, cycleDetails, scopeRow;
    private TextBox cycleEvery, cycleCount;
    private TextBlock cycleSuffix, cyclePreview;
    private ReminderEvent cycleOriginal;
    private string cycleError;

    private void AddRecurrence(Panel form)
    {
        scopeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,0,0,6) };
        scopeRow.Children.Add(CycleCaption("修改范围"));
        cycleScope = new ComboBox { Width = 146, ItemsSource = new[] { "仅本次", "本次及以后" } };
        System.Windows.Automation.AutomationProperties.SetName(cycleScope,"周期日程修改范围");
        scopeRow.Children.Add(cycleScope);
        form.Children.Add(scopeRow);

        cycleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,0,0,6) };
        cycleRow.Children.Add(CycleCaption("日程重复"));
        cycleUnit = new ComboBox { Width = 100, ItemsSource = new[] { "不重复", "按天", "按周", "按月" },
            ToolTip = "在不同日期安排同一件事。每次都按下方的档位单独提醒。" };
        System.Windows.Automation.AutomationProperties.SetName(cycleUnit,"日程重复");
        cycleRow.Children.Add(cycleUnit);
        cycleDetails = new StackPanel { Orientation = Orientation.Horizontal };
        cycleDetails.Children.Add(CycleCaption("  每"));
        cycleEvery = NumberBox("1","日程重复间隔");
        cycleEvery.Width = 61;
        cycleEvery.MaxLength = 3;
        NumberInputKeys.Step(cycleEvery,1,ReminderRecurrence.MaxEvery);
        cycleDetails.Children.Add(cycleEvery);
        cycleSuffix = CycleCaption("天");
        cycleDetails.Children.Add(cycleSuffix);
        cycleDetails.Children.Add(CycleCaption("共"));
        cycleCount = NumberBox("0","重复总次数，含本次，0 表示不限");
        cycleCount.Width = 72;
        NumberInputKeys.Step(cycleCount,0,ReminderRecurrence.MaxCount);
        cycleDetails.Children.Add(cycleCount);
        cycleDetails.Children.Add(CycleCaption("次"));
        cycleRow.Children.Add(cycleDetails);
        form.Children.Add(cycleRow);

        cyclePreview = new TextBlock { Foreground = (Brush)FindResource("Muted"), FontSize = 12,
            Margin = new Thickness(0,0,0,8), TextWrapping = TextWrapping.Wrap };
        form.Children.Add(cyclePreview);
        cycleScope.SelectionChanged += delegate { ShowCyclePreview(); };
        cycleUnit.SelectionChanged += delegate { ShowCyclePreview(); };
        cycleEvery.TextChanged += delegate { ShowCyclePreview(); };
        cycleCount.TextChanged += delegate { ShowCyclePreview(); };
        dateText.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler(delegate { ShowCyclePreview(); }));
    }

    private static TextBlock CycleCaption(string label)
    {
        return new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center,
            FontSize = 13, Margin = new Thickness(0,0,8,0) };
    }

    private void LoadRecurrence(ReminderEvent evt)
    {
        cycleOriginal = evt;
        var rule = evt == null ? null : evt.Recurrence;
        cycleScope.SelectedIndex = 0;
        cycleUnit.SelectedIndex = rule == null ? 0 : rule.Unit;
        cycleEvery.Text = (rule == null ? 1 : rule.Every).ToString(CultureInfo.InvariantCulture);
        cycleCount.Text = (rule == null || rule.Total == 0 ? 0 : rule.Total - rule.Number + 1).ToString(CultureInfo.InvariantCulture);
        ShowCyclePreview();
    }

    private bool OnlyThis
    {
        get { return cycleOriginal != null && cycleOriginal.Recurrence != null && cycleScope.SelectedIndex != 1; }
    }

    private string ApplyRecurrence(ReminderEvent evt, ReminderEvent original)
    {
        var old = original == null ? null : original.Recurrence;
        if (OnlyThis && old != null)
        {
            evt.Recurrence = old.Copy();
            evt.Recurrence.Closed = true;
            return null;
        }
        if (cycleUnit.SelectedIndex <= 0) return null;
        int every, count;
        if (!int.TryParse(cycleEvery.Text,out every) || every < 1 || every > ReminderRecurrence.MaxEvery)
            return "日程重复间隔应为 1 至 365。";
        if (!int.TryParse(cycleCount.Text,out count) || count < 0 || count > ReminderRecurrence.MaxCount)
            return "次数应为 0 至 9999，0 表示不限。";
        var rule = ReminderRecurrence.Start(evt.LocalStart,cycleUnit.SelectedIndex,every,count);
        if (old != null)
        {
            // 已经提前生成后续日程时换用新序列，避免沿用已归档的编号。
            if (!old.Closed) rule.Key = old.Key;
            rule.Number = old.Number;
            if (count != 0) rule.Total += old.Number - 1;
            if (old.Unit == 3 && rule.Unit == 3 && original.LocalStart.Date == evt.LocalStart.Date)
                rule.MonthDay = old.MonthDay;
        }
        evt.Recurrence = rule;
        return null;
    }

    private bool greetingSeries;

    private void UpdateGreetingScope()
    {
        if (modelGreeting == null) return;
        int count;
        bool series = !OnlyThis && cycleUnit.SelectedIndex > 0 &&
            (!int.TryParse(cycleCount.Text, out count) || count != 1);
        // Turning an individually authorised event into a series needs a new decision.
        if (series && !greetingSeries && (cycleOriginal == null || cycleOriginal.Recurrence == null))
            modelGreeting.IsChecked = false;
        greetingSeries = series;
        modelGreeting.Content = series ? "允许模型为本次及以后生成问候" : "允许模型为本次生成问候";
        modelGreeting.ToolTip = "还需开启聊天中的模型问候。可发送" +
            (series ? "本次及后续每次" : "本次") + "的标题、时段和询问类型。";
    }

    private void ShowCyclePreview()
    {
        UpdateGreetingScope();
        if (cycleError != null && error != null && error.Text == cycleError) error.Visibility = Visibility.Collapsed;
        cycleError = null;
        bool editing = cycleOriginal != null && cycleOriginal.Recurrence != null;
        bool repeat = cycleUnit.SelectedIndex > 0;
        scopeRow.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        cycleRow.Visibility = OnlyThis || ReminderStore.Study(cycleOriginal) ? Visibility.Collapsed : Visibility.Visible;
        cycleDetails.Visibility = repeat ? Visibility.Visible : Visibility.Collapsed;
        cyclePreview.Visibility = editing || repeat ? Visibility.Visible : Visibility.Collapsed;
        if (OnlyThis) { cyclePreview.Text = cycleOriginal.Recurrence.Label + "　仅修改本次，其他日期保持不变。"; return; }
        if (!repeat) { cyclePreview.Text = "保留本次，取消后续日程。历史记录不变。"; return; }
        cycleSuffix.Text = cycleUnit.SelectedIndex == 1 ? "天" : cycleUnit.SelectedIndex == 2 ? "周" : "个月";
        DateTime date;
        if (!TryParseDate(dateText.Text,out date)) { cyclePreview.Text = "填好日期后可预览后续安排。"; return; }
        var sample = new ReminderEvent { LocalStart = date };
        string errorText = ApplyRecurrence(sample,cycleOriginal);
        if (errorText != null) { cyclePreview.Text = cycleError = errorText; return; }
        var rule = sample.Recurrence;
        var dates = new System.Collections.Generic.List<string>();
        for (int i = 0; i < 2 && rule.HasNext; i++,rule.Number++)
        {
            var next = rule.NextDate(date);
            if (!next.HasValue) break;
            date = next.Value;
            dates.Add(date.ToString("yyyy/MM/dd",CultureInfo.InvariantCulture));
        }
        cyclePreview.Text = "次数含本次，0 表示不限　·　" + (dates.Count > 0 ? "接下来 " + string.Join("、",dates) :
            rule.HasNext ? "下一次超出日历范围" : "仅安排本次");
        if (rule.Total == 0 || rule.Total - rule.Number + 1 > ReminderStore.SeriesWindow)
            cyclePreview.Text += "\n同一周期最多提前排入 " + ReminderStore.SeriesWindow + " 次，后续随空位补入。";
    }
}
