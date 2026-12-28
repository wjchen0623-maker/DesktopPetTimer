using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

internal sealed partial class ReminderDialog
{
    private ReminderStore backupStore;
    private Button repairButton;
    private Action scheduleChanged;
    private List<ReminderStore.HistoryEntry> historyMatches;
    private const string JsonFilter = "日程备份 (*.json)|*.json";

    internal void AttachBackup(ReminderStore store, Action changed)
    {
        backupStore = store;
        scheduleChanged = changed;
        SetHistoryError(store.HistoryError);
    }

    private void RepairEvents()
    {
        if (backupStore == null || !backupStore.CanRepair) return;
        string summary = events.Count == 0 ? "没有可读取的活动日程。确认后将建立空日程文件。" :
            "将保留可读取的 " + events.Count + " 条日程，重建活动日程文件。";
        if (!DialogTheme.Message(this, "修复日程", summary +
            "异常原件另存为 Reminders 文件夹下的 events.json.bad-*，历史不变。缺少的日程可从「历史日程 → 备份与恢复 → 本机副本」补回。", "确认修复")) return;
        if (!backupStore.Repair(events)) { DialogTheme.Message(this,"未能修复",backupStore.SaveError); return; }
        scheduleChanged();
        RefreshList();
        DialogTheme.Message(this,"已解除只读","异常原件已保留。可在「历史日程 → 备份与恢复」中查看本机副本。");
    }

    private void PickBackup(Window window, bool local)
    {
        if (backupStore.ReadOnly) { DialogTheme.Message(window, "日程只读", backupStore.RecoveryNotice); return; }
        var picker = new OpenFileDialog { Title = "选择日程备份", Filter = JsonFilter, CheckFileExists = true };
        if (local) picker.InitialDirectory = backupStore.RecoveryDirectory;
        if (picker.ShowDialog(window) != true) return;
        var plan = backupStore.PreviewBackup(picker.FileName,events,DateTimeOffset.Now,TimeZoneInfo.Local);
        if (plan == null) { DialogTheme.Message(window,"无法读取备份",backupStore.SaveError); return; }
        if (MergeWindow(window,plan).ShowDialog() == true) window.Close();
    }

    private static Window TransferWindow(Window owner, string caption, Panel body)
    {
        var window = new Window { Owner = owner, Title = caption, Width = 416, ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        body.Margin = new Thickness(15,13,15,15);
        DialogTheme.Apply(window,body,true);
        return window;
    }

    private TextBlock BackupNote(string text)
    {
        return new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13,
            LineHeight = 20, Foreground = (Brush)FindResource("Muted") };
    }

    private Button BackupAction(Panel parent, string label, string text, string action, Action run)
    {
        var panel = new StackPanel();
        var line = new DockPanel { Margin = new Thickness(0,0,0,6) };
        var button = new Button { Content = action, FontSize = 13, Padding = new Thickness(12,5,12,5) };
        button.Click += delegate { run(); };
        DockPanel.SetDock(button,Dock.Right);
        line.Children.Add(button);
        line.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(line);
        panel.Children.Add(BackupNote(text));
        parent.Children.Add(new Border { Child = panel, Background = (Brush)FindResource("Surface"),
            Padding = new Thickness(12,10,12,10), CornerRadius = new CornerRadius(9), Margin = new Thickness(0,0,0,9) });
        return button;
    }

    private Window BackupWindow()
    {
        var panel = new StackPanel();
        var window = TransferWindow(allWindow,"备份与恢复",panel);
        var matches = historyMatches;
        var backup = BackupAction(panel,"日程备份 · JSON",
            "包含全部普通日程、历史、提醒进度和免打扰设置。进行中的学习日程由原台账同步。", "导出备份",
            delegate { SaveExport(window,null); });
        backup.SetResourceReference(StyleProperty, "PrimaryButton");
        BackupAction(panel,"从备份恢复","先核对新增和跳过的数量。同一编号保留本机记录，不覆盖已有日程。","选择备份",
            delegate { PickBackup(window,false); });
        BackupAction(panel,"本机副本","最近三份非空普通活动日程及免打扰设置。只补缺项，不含历史和模型授权。按修改时间选择。","选择副本",
            delegate { PickBackup(window,true); }).IsEnabled = Directory.Exists(backupStore.RecoveryDirectory);
        BackupAction(panel,"筛选结果 · CSV","导出当前匹配的全部 " + matches.Count +
            " 条历史，包含未展开的条目。可用表格软件查看。","导出列表",delegate { SaveExport(window,matches); })
            .IsEnabled = matches.Count != 0;
        panel.Children.Add(BackupNote("导出文件含明文标题和时间，请妥善保管。"));
        return window;
    }

    private void SaveExport(Window window, List<ReminderStore.HistoryEntry> rows)
    {
        bool csv = rows != null;
        var picker = new SaveFileDialog { Filter = csv ? "历史日程 (*.csv)|*.csv" : JsonFilter,
            Title = csv ? "导出历史日程" : "导出日程备份", DefaultExt = csv ? ".csv" : ".json",
            FileName = (csv ? "历史日程-" : "日程备份-") + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
            AddExtension = true, OverwritePrompt = true };
        if (picker.ShowDialog(window) != true) return;
        try
        {
            if (csv) ReminderStore.ExportHistory(picker.FileName,rows);
            else if (!backupStore.ExportBackup(picker.FileName,events,DateTimeOffset.Now))
            { DialogTheme.Message(window,"导出失败",backupStore.SaveError); return; }
            HistoryNotice("已导出到 " + picker.FileName,false);
            window.Close();
        }
        catch (IOException ex) { DialogTheme.Message(window,"导出失败",ex.Message); }
        catch (UnauthorizedAccessException ex) { DialogTheme.Message(window,"导出失败",ex.Message); }
    }

    private Window MergeWindow(Window owner, ReminderStore.BackupPlan plan)
    {
        var panel = new StackPanel();
        var window = TransferWindow(owner,"恢复预览",panel);
        var time = new DateTime(plan.Source.ExportedUtcTicks,DateTimeKind.Utc).ToLocalTime();
        panel.Children.Add(BackupNote("备份时间　" + time.ToString("yyyy-MM-dd HH:mm")));
        var counts = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0,10,0,10) };
        foreach (var item in new[] { new { Label = "新增日程", Count = plan.Active.Count },
            new { Label = "新增历史", Count = plan.History.Count }, new { Label = "跳过重复", Count = plan.Skipped } })
        {
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = item.Count.ToString(), FontSize = 23, FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Accent"), HorizontalAlignment = HorizontalAlignment.Center });
            var caption = BackupNote(item.Label);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            box.Children.Add(caption);
            counts.Children.Add(new Border { Child = box, Padding = new Thickness(6), CornerRadius = new CornerRadius(9),
                Background = (Brush)FindResource("Surface"), Margin = new Thickness(2,0,2,0) });
        }
        panel.Children.Add(counts);
        if (plan.Expired > 0) panel.Children.Add(BackupNote("其中 " + plan.Expired + " 条已过期，直接归档，不补发提醒。"));
        if (plan.SkippedSnoozes > 0) panel.Children.Add(BackupNote("有 " + plan.SkippedSnoozes +
            " 条已归档或过期日程仍有稍后提醒。只恢复历史记录，不会再弹出。"));
        int total = plan.Active.Count + plan.History.Count;
        var examples = plan.Active.Select(e=>e.Title).Concat(plan.History.Select(e=>e.Event.Title)).Take(3);
        if (total > 0)
            panel.Children.Add(new TextBlock { Text = "将添加　" + string.Join("、",examples) + (total > 3 ? "等" : ""),
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0,4,0,8) });
        panel.Children.Add(BackupNote(total == 0 ? "没有需要添加的日程，可单独恢复免打扰设置。" :
            "保留本机已有记录。新导入的日程默认关闭模型问候授权。"));
        var q = plan.Source.QuietHours;
        string hours = q.Enabled ? TimeSpan.FromMinutes(q.StartMinute).ToString(@"hh\:mm") + " – " +
            TimeSpan.FromMinutes(q.EndMinute).ToString(@"hh\:mm") : "关闭";
        var quiet = new CheckBox { Content = "同时恢复免打扰设置（" + hours + "）", Margin = new Thickness(0,12,0,14) };
        panel.Children.Add(quiet);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", IsDefault = true, Margin = new Thickness(0,0,8,0) };
        cancel.Click += delegate { window.DialogResult = false; };
        window.ContentRendered += delegate { cancel.Focus(); };
        var apply = new Button { Content = "确认恢复", IsEnabled = total > 0 };
        apply.SetResourceReference(StyleProperty,"PrimaryButton");
        quiet.Click += delegate { apply.IsEnabled = total > 0 || quiet.IsChecked == true; };
        apply.Click += delegate {
            if (!backupStore.MergeBackup(plan,events,quiet.IsChecked == true,DateTimeOffset.Now,TimeZoneInfo.Local))
            {
                DialogTheme.Message(window,"恢复未完成",backupStore.SaveError);
                window.DialogResult = false;
                return;
            }
            scheduleChanged();
            RefreshList();
            HistoryNotice("已恢复 " + plan.Active.Count + " 条日程、" + plan.History.Count + " 条历史，跳过 " +
                plan.Skipped + " 条。" + (quiet.IsChecked == true ? "免打扰已更新。" : ""),false);
            window.DialogResult = true;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(apply);
        panel.Children.Add(buttons);
        return window;
    }
}
