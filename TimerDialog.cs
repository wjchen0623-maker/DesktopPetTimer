using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

internal sealed class TimerDialog : Window
{
    private readonly TextBox hours;
    private readonly TextBox minutes;
    private readonly TextBox seconds;
    private readonly TextBox[] durationInputs;
    private readonly TextBlock error;

    internal TimeSpan? Duration { get; private set; }
    internal bool Accepted { get; private set; }
    private bool modeless;

    internal void ShowModeless() { modeless = true; Show(); }

    internal TimerDialog(TimeSpan previous, bool running, bool alwaysOnTop, bool playSound,
        Action<bool> changeLayer, Action<bool> changeSound, Action chooseAppearance = null,
        AlertEffect effect = AlertEffect.Glow, Action<AlertEffect> changeEffect = null, Action previewEffect = null,
        int scalePercent = 100, Action<int> changeScale = null,
        bool wheelScalingEnabled = false, Action<bool> changeWheelScaling = null,
        TimeSpan? defaultDuration = null, Func<TimeSpan, bool> saveDefaultDuration = null, FrameworkElement animationSettings = null)
    {
        Title = "设置倒计时";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var form = new StackPanel { Margin = new Thickness(22, 18, 22, 22) };
        DialogTheme.Apply(this, form);
        // Presets are temporarily hidden. Define TIMER_PRESETS to restore this optional section.
#if TIMER_PRESETS
        form.Children.Add(new TextBlock { Text = "快捷时长", FontWeight = FontWeights.SemiBold });
        var presets = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, 0, 20) };
        foreach (int value in new[] { 1, 3, 4 })
        {
            int preset = value;
            var button = AddButton(presets, preset + " 小时", delegate { Start(TimeSpan.FromHours(preset)); });
            button.FontSize = 16;
            button.Margin = new Thickness(0, 0, preset == 4 ? 0 : 8, 0);
        }
        form.Children.Add(presets);
#endif

        form.Children.Add(new TextBlock { Text = "自定义时长", FontWeight = FontWeights.SemiBold });
        var inputs = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, 0, 0) };
        hours = AddInput(inputs, (int)previous.TotalHours, "小时");
        minutes = AddInput(inputs, previous.Minutes, "分钟");
        seconds = AddInput(inputs, previous.Seconds, "秒");
        durationInputs = new[] { hours, minutes, seconds };
        foreach (TextBox input in durationInputs) input.PreviewKeyDown += OnDurationKeyDown;
        form.Children.Add(inputs);
        form.Children.Add(new TextBlock
        {
            Text = "← → 切换格子 · ↑ ↓ 加减 1\n留空按 0 计算；小时 0–99，分钟和秒 0–59",
            FontSize = 12,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 8, 0, 0)
        });

        error = new TextBlock
        {
            Foreground = (Brush)FindResource("Error"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 6, 0, 0)
        };
        form.Children.Add(error);

        if (saveDefaultDuration != null)
        {
            var defaults = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var clear = new Button { Content = "清除默认", Padding = new Thickness(8, 5, 8, 5), FontSize = 12 };
            var save = new Button { Content = "设为默认", Padding = new Thickness(8, 5, 8, 5), FontSize = 12, Margin = new Thickness(6, 0, 6, 0) };
            clear.ToolTip = "清除后，下次空闲时打开从 0 开始填写。";
            save.ToolTip = "保存上方填写的时长；不会启动或改动当前倒计时。";
            DockPanel.SetDock(clear, Dock.Right); defaults.Children.Add(clear);
            DockPanel.SetDock(save, Dock.Right); defaults.Children.Add(save);
            var label = new TextBlock { Foreground = (Brush)FindResource("Muted"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            defaults.Children.Add(label);
            Action<TimeSpan> showDefault = delegate(TimeSpan value)
            {
                label.Text = value > TimeSpan.Zero ? "默认：" + PetWindow.FormatRemaining(value) : "默认：未设置";
                clear.IsEnabled = value > TimeSpan.Zero;
            };
            Action<TimeSpan> persistDefault = delegate(TimeSpan value)
            {
                if (saveDefaultDuration(value)) { showDefault(value); error.Visibility = Visibility.Collapsed; }
                else { error.Text = "默认时长未能保存，请检查本地配置目录权限。"; error.Visibility = Visibility.Visible; }
            };
            showDefault(defaultDuration ?? TimeSpan.Zero);
            save.Click += delegate { TimeSpan value; if (TryReadDuration(out value)) persistDefault(value); };
            clear.Click += delegate { persistDefault(TimeSpan.Zero); };
            form.Children.Add(defaults);
        }

        if (changeScale != null)
        {
            var sizeHeading = new DockPanel { Margin = new Thickness(0, 16, 0, 2) };
            var sizeLabel = new TextBlock
            {
                Text = PetScale.Normalize(scalePercent) + "%",
                Foreground = (Brush)FindResource("Accent"),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            DockPanel.SetDock(sizeLabel, Dock.Right);
            sizeHeading.Children.Add(sizeLabel);
            if (changeWheelScaling != null)
            {
                var wheelToggle = new ToggleButton
                {
                    Content = "滚轮调节",
                    IsChecked = wheelScalingEnabled,
                    ToolTip = "开启后，将鼠标停在人物上：向上滚动放大，向下滚动缩小。每档 10%。"
                };
                wheelToggle.SetResourceReference(StyleProperty, "WheelScaleToggle");
                System.Windows.Automation.AutomationProperties.SetName(wheelToggle, "滚轮调节人物大小");
                wheelToggle.Click += delegate { changeWheelScaling(wheelToggle.IsChecked == true); };
                DockPanel.SetDock(wheelToggle, Dock.Right);
                sizeHeading.Children.Add(wheelToggle);
            }
            sizeHeading.Children.Add(new TextBlock { Text = "人物大小", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            form.Children.Add(sizeHeading);
            var sizeSlider = new Slider
            {
                Minimum = PetScale.Minimum, Maximum = PetScale.Maximum,
                TickFrequency = PetScale.Step, SmallChange = PetScale.Step, LargeChange = PetScale.Step,
                IsSnapToTickEnabled = true, IsMoveToPointEnabled = true,
                TickPlacement = TickPlacement.BottomRight,
                Value = PetScale.Normalize(scalePercent)
            };
            System.Windows.Automation.AutomationProperties.SetName(sizeSlider, "人物大小百分比");
            sizeSlider.ValueChanged += delegate
            {
                int percent = PetScale.Normalize(sizeSlider.Value);
                sizeLabel.Text = percent + "%";
                changeScale(percent);
            };
            form.Children.Add(sizeSlider);
            var range = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var maximum = new TextBlock { Text = "120%", FontSize = 12, Foreground = (Brush)FindResource("Muted") };
            DockPanel.SetDock(maximum, Dock.Right);
            range.Children.Add(maximum);
            range.Children.Add(new TextBlock { Text = "20% · 每档 10%，人物与特效同步缩放", FontSize = 12, Foreground = (Brush)FindResource("Muted") });
            form.Children.Add(range);
        }

        form.Children.Add(new TextBlock { Text = "显示位置", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) });
        var layer = new ComboBox { SelectedIndex = alwaysOnTop ? 0 : 1 };
        layer.Items.Add("始终置顶 · 显示在其他应用上方");
        layer.Items.Add("保持底层 · 其他应用可以遮住桌宠");
        layer.SelectedIndex = alwaysOnTop ? 0 : 1;
        layer.SelectionChanged += delegate { changeLayer(layer.SelectedIndex == 0); };
        form.Children.Add(layer);
        var sound = new CheckBox { Content = "到时播放提示音", IsChecked = playSound, Margin = new Thickness(0, 12, 0, 0) };
        sound.Click += delegate { changeSound(sound.IsChecked == true); };
        form.Children.Add(sound);
        form.Children.Add(new TextBlock { Text = "到时特效", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6) });
        var effectRow = new DockPanel();
        if (previewEffect != null)
        {
            var preview = new Button { Content = "预览 5 秒", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(8, 0, 0, 0) };
            preview.Click += delegate { previewEffect(); };
            DockPanel.SetDock(preview, Dock.Right);
            effectRow.Children.Add(preview);
        }
        var effects = new ComboBox { ItemsSource = AlertEffectsWindow.Labels, SelectedIndex = (int)effect };
        effects.SelectionChanged += delegate
        {
            if (changeEffect != null) changeEffect((AlertEffect)effects.SelectedIndex);
        };
        effectRow.Children.Add(effects);
        form.Children.Add(effectRow);
        form.Children.Add(new TextBlock
        {
            Text = "到时自动置顶并播放特效。\n点击桌宠确认后，恢复原来的显示层级。",
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            Margin = new Thickness(0, 8, 0, 0)
        });

        if (chooseAppearance != null)
        {
            var appearanceButton = new Button
            {
                Content = "形象与表情…",
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 0)
            };
            appearanceButton.Click += delegate { chooseAppearance(); };
            form.Children.Add(appearanceButton);
        }

        if (animationSettings != null) form.Children.Add(animationSettings);
        var actions = new DockPanel { Margin = new Thickness(0, 20, 0, 0) };
        if (running)
        {
            var stop = AddButton(actions, "停止计时", Accept);
            stop.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(stop, Dock.Right);
        }
        var start = AddButton(actions, running ? "重新开始" : "开始计时", ReadDuration);
        start.IsDefault = true;
        start.Margin = new Thickness(0);
        start.SetResourceReference(StyleProperty, "PrimaryButton");
        form.Children.Add(actions);
        Loaded += delegate { hours.Focus(); hours.SelectAll(); };
    }

    private static Button AddButton(Panel panel, string label, Action action)
    {
        var button = new Button
        {
            Content = label,
            Margin = new Thickness(0, 0, 6, 0)
        };
        button.Click += delegate { action(); };
        panel.Children.Add(button);
        return button;
    }

    private static TextBox AddInput(Panel panel, int initial, string unit)
    {
        var column = new StackPanel { Margin = new Thickness(0, 0, unit == "秒" ? 0 : 8, 0) };
        var input = new TextBox
        {
            Text = initial == 0 ? "" : initial.ToString(CultureInfo.InvariantCulture),
            Height = 56,
            MaxLength = 2,
            FontSize = 28,
            FontFamily = new FontFamily("Consolas"),
            TextAlignment = TextAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(input, unit);
        column.Children.Add(input);
        column.Children.Add(new TextBlock { Text = unit, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        panel.Children.Add(column);
        return input;
    }

    private void OnDurationKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        int index = Array.IndexOf(durationInputs, (TextBox)sender);
        if (e.Key == Key.Left || e.Key == Key.Right)
        {
            int next = Math.Max(0, Math.Min(2, index + (e.Key == Key.Left ? -1 : 1)));
            durationInputs[next].Focus();
            durationInputs[next].SelectAll();
        }
        else if (e.Key == Key.Up || e.Key == Key.Down)
        {
            int value;
            if (!int.TryParse(durationInputs[index].Text, out value)) value = 0;
            int maximum = index == 0 ? 99 : 59;
            value = Math.Max(0, Math.Min(maximum, value));
            value = Math.Max(0, Math.Min(maximum, value + (e.Key == Key.Up ? 1 : -1)));
            durationInputs[index].Text = value.ToString(CultureInfo.InvariantCulture);
            durationInputs[index].SelectAll();
            error.Visibility = Visibility.Collapsed;
        }
        else return;
        e.Handled = true;
    }

    private bool TryReadDuration(out TimeSpan duration)
    {
        if (TryParseDuration(hours.Text, minutes.Text, seconds.Text, out duration)) return true;
        error.Text = "总时长至少 1 秒。小时为 0–99，分钟和秒为 0–59。";
        error.Visibility = Visibility.Visible;
        return false;
    }

    private void ReadDuration()
    {
        TimeSpan duration;
        if (TryReadDuration(out duration)) Start(duration);
    }

    internal static bool TryParseDuration(string hours, string minutes, string seconds, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        hours = string.IsNullOrWhiteSpace(hours) ? "0" : hours;
        minutes = string.IsNullOrWhiteSpace(minutes) ? "0" : minutes;
        seconds = string.IsNullOrWhiteSpace(seconds) ? "0" : seconds;
        int hour, minute, second;
        if (!int.TryParse(hours, out hour) || hour < 0 || hour > 99 ||
            !int.TryParse(minutes, out minute) || minute < 0 || minute > 59 ||
            !int.TryParse(seconds, out second) || second < 0 || second > 59 ||
            hour + minute + second == 0) return false;
        duration = TimeSpan.FromSeconds(hour * 3600 + minute * 60 + second);
        return true;
    }

    private void Start(TimeSpan duration)
    {
        Duration = duration;
        Accept();
    }

    private void Accept()
    {
        Accepted = true;
        if (modeless) Close();
        else DialogResult = true;
    }
}
