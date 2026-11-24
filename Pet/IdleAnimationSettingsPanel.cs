using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

internal sealed class IdleAnimationSettingsPanel : StackPanel
{
    private readonly ToggleButton enabledToggle;
    private readonly TextBox minimum, maximum;
    private readonly TextBlock status;
    private readonly Func<bool, bool> changeEnabled;
    private readonly Func<int, int, bool> saveInterval;
    private bool enabled;

    internal IdleAnimationSettingsPanel(bool enabled, int minimumMinutes, int maximumMinutes,
        Func<bool, bool> changeEnabled, Func<int, int, bool> saveInterval)
    {
        this.changeEnabled = changeEnabled; this.saveInterval = saveInterval;
        Margin = new Thickness(0, 16, 0, 0);
        var heading = new DockPanel();
        enabledToggle = new ToggleButton { ToolTip = "控制空闲动作自动播放；关闭后仍可右键手动预览" };
        enabledToggle.SetResourceReference(StyleProperty, "WheelScaleToggle");
        System.Windows.Automation.AutomationProperties.SetName(enabledToggle, "启用桌宠动画");
        DockPanel.SetDock(enabledToggle, Dock.Right); heading.Children.Add(enabledToggle);
        heading.Children.Add(new TextBlock { Text = "启用动画", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Children.Add(heading);
        SetEnabledState(enabled);
        enabledToggle.Click += delegate
        {
            bool previous = this.enabled, requested = enabledToggle.IsChecked == true;
            if (this.changeEnabled(requested)) { SetEnabledState(requested); status.Visibility = Visibility.Collapsed; }
            else { SetEnabledState(previous); ShowStatus("动画开关未能保存，请检查本地配置目录权限。", true); }
        };
        var label = new TextBlock { Text = "随机间隔（1–1440 分钟）", FontSize = 12, Margin = new Thickness(0, 8, 0, 5) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(label);
        var row = new DockPanel();
        var save = new Button { Content = "保存间隔", FontSize = 12, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(save, Dock.Right); row.Children.Add(save);
        var inputs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        minimum = MakeInput(minimumMinutes, "动画最短间隔（分钟）");
        maximum = MakeInput(maximumMinutes, "动画最长间隔（分钟）");
        inputs.Children.Add(minimum);
        inputs.Children.Add(new TextBlock { Text = "至", Margin = new Thickness(9, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
        inputs.Children.Add(maximum);
        inputs.Children.Add(new TextBlock { Text = "分钟", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(inputs); Children.Add(row);
        minimum.PreviewKeyDown += OnInputKeyDown; maximum.PreviewKeyDown += OnInputKeyDown;
        save.Click += delegate { SaveInterval(); };
        var hint = new TextBlock { Text = "每次在范围内随机等待，再随机播放当前立绘的动作。\n保存新间隔后重新等待；关闭后仍可手动预览。",
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(hint);
        status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
        Children.Add(status);
    }

    internal void SetEnabledState(bool value)
    {
        enabled = value;
        enabledToggle.IsChecked = value;
        enabledToggle.Content = "自动播放";
    }

    private static TextBox MakeInput(int value, string name)
    {
        var input = new TextBox { Text = value.ToString(CultureInfo.InvariantCulture), Width = 64, Height = 34,
            Padding = new Thickness(5, 3, 5, 3), MaxLength = 4, TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(input, name);
        return input;
    }

    private void SaveInterval()
    {
        int min, max;
        if (!int.TryParse(minimum.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out min) ||
            !int.TryParse(maximum.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out max) ||
            !PetIdleAnimator.IsValidInterval(min, max))
        {
            ShowStatus("请填写 1–1440 的整数分钟，最短间隔不能大于最长间隔。", true); return;
        }
        if (!saveInterval(min, max)) { ShowStatus("随机间隔未能保存，请检查本地配置目录权限。", true); return; }
        minimum.Text = min.ToString(CultureInfo.InvariantCulture); maximum.Text = max.ToString(CultureInfo.InvariantCulture);
        ShowStatus(min == max ? "已保存：固定间隔 " + min + " 分钟。" : "已保存：随机等待 " + min + "–" + max + " 分钟。", false);
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Enter) { SaveInterval(); e.Handled = true; }
        else if (e.Key == Key.Up || e.Key == Key.Down)
        {
            var input = (TextBox)sender; int value;
            if (!int.TryParse(input.Text, out value)) value = 0;
            value = Math.Max(0, Math.Min(PetIdleAnimator.MaximumMinutes, value));
            input.Text = Math.Max(1, Math.Min(PetIdleAnimator.MaximumMinutes, value + (e.Key == Key.Up ? 1 : -1))).ToString(CultureInfo.InvariantCulture);
            input.SelectAll(); e.Handled = true;
        }
    }

    private void ShowStatus(string message, bool error)
    {
        status.Text = message;
        status.SetResourceReference(TextBlock.ForegroundProperty, error ? "Error" : "Muted");
        status.Visibility = Visibility.Visible;
    }
}
