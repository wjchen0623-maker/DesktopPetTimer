using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed partial class ReminderDialog
{
    private void EditQuietHours()
    {
        var hours = getQuiet();
        var dialog = new Window { Owner = this, Title = "日程免打扰", Width = 345,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var panel = new StackPanel { Margin = new Thickness(16) };
        DialogTheme.Apply(dialog, panel);
        var enabled = new CheckBox { Content = "启用日程免打扰", IsChecked = hours.Enabled };
        panel.Children.Add(enabled);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 8) };
        var from = new ReminderDateTimeInput(false, "免打扰开始", NumberFontSize);
        var to = new ReminderDateTimeInput(false, "免打扰结束", NumberFontSize);
        from.Text = TimeSpan.FromMinutes(hours.StartMinute).ToString(@"hh\:mm");
        to.Text = TimeSpan.FromMinutes(hours.EndMinute).ToString(@"hh\:mm");
        ReminderDateTimeInput.Connect(from, to);
        row.Children.Add(from);
        row.Children.Add(new TextBlock { Text = " 至 ", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(to);
        panel.Children.Add(row);
        panel.Children.Add(new TextBlock { Text = "所有角色共用此时段。普通提醒会跳过，重要日程仍按时提醒。", TextWrapping = TextWrapping.Wrap });
        var errorText = new TextBlock { Foreground = (Brush)dialog.FindResource("Error"), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(errorText);
        var apply = new Button { Content = "保存设置", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0) };
        apply.Click += delegate {
            TimeSpan startTime, endTime;
            if (!TryParseTime(from.Text, out startTime) || !TryParseTime(to.Text, out endTime) || startTime == endTime)
            { errorText.Text = "请填写两个不同的有效时刻。"; return; }
            string failure = saveQuiet(new ReminderQuietHours { Enabled = enabled.IsChecked == true,
                StartMinute = (int)startTime.TotalMinutes, EndMinute = (int)endTime.TotalMinutes });
            if (failure == null) { RefreshPreviews(DateTimeOffset.Now); dialog.Close(); }
            else errorText.Text = failure;
        };
        panel.Children.Add(apply);
        dialog.ShowDialog();
    }
}
