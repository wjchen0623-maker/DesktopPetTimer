using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

internal sealed class TimerDialog : Window
{
    internal const double PreferredWidth = 360;
    private readonly TextBox hours;
    private readonly TextBox minutes;
    private readonly TextBox seconds;
    private readonly TextBox[] durationInputs;
    private readonly TextBlock error;
    private readonly Expander advanced;
    private readonly Action refreshReminderSummary;
    private readonly Slider sizeSlider;
    private readonly ComboBox layer = new ComboBox();
    private readonly TextBlock effectTitle = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly AlertEffectPicker effects;
    private bool reflectingLayer;

    internal void ShowLayer(bool onTop)
    {
        reflectingLayer = true;
        try { layer.SelectedIndex = onTop ? 0 : 1; }
        finally { reflectingLayer = false; }
    }

    internal void ShowAlertEffects(PetCharacterPack character, PetAlertEffect selected)
    {
        effectTitle.Text = "到时特效 · " + character.name;
        effects.ShowSelection(character, selected);
    }

    internal void ShowScalePercent(int percent)
    {
        if (sizeSlider != null && sizeSlider.Value != percent) sizeSlider.Value = percent;
    }

    internal void RefreshReminderSummary()
    {
        if (refreshReminderSummary != null) refreshReminderSummary();
    }

    internal TimeSpan? Duration { get; private set; }
    internal bool Accepted { get; private set; }
    private bool modeless;

    internal void ShowModeless() { modeless = true; Show(); }

    internal TimerDialog(TimeSpan previous, bool running, bool alwaysOnTop, bool playSound,
        Action<bool> changeLayer, Action<bool> changeSound, Action chooseAppearance = null,
        PetAlertEffect effect = null, Action<PetAlertEffect> changeEffect = null, Action previewEffect = null,
        int scalePercent = 100, Action<int> changeScale = null,
        bool wheelScalingEnabled = false, Action<bool> changeWheelScaling = null,
        TimeSpan? defaultDuration = null, Func<TimeSpan, bool> saveDefaultDuration = null, FrameworkElement animationSettings = null,
        bool expandedByDefault = false, Func<bool, bool> saveExpandedDefault = null, Action openReminders = null,
        Func<string> reminderSummary = null, PetCharacterPack character = null, LoginStartup loginStartup = null)
    {
        Title = "设置倒计时";
        Width = PreferredWidth;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var form = new StackPanel { Margin = new Thickness(16, 12, 16, 14) };
        var settings = new StackPanel();
        var scopeHint = new TextBlock { Text = "计时、显示、提示音和动画间隔全局共用。特效与动作按角色保存。",
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 2, 0, 4) };
        scopeHint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        settings.Children.Add(scopeHint);
        if (loginStartup != null) settings.Children.Add(CreateLoginStartupOption(loginStartup));
        DialogTheme.Apply(this, form, true);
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

        var durationHeading = new StackPanel { Orientation = Orientation.Horizontal };
        durationHeading.Children.Add(new TextBlock { Text = "自定义时长", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        durationHeading.Children.Add(new TextBlock
        {
            Text = "留空为 0 · 方向键可调整",
            ToolTip = "← → 切换格子，↑ ↓ 加减 1；小时 0–99，分钟和秒 0–59。",
            FontSize = 11, Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
        });
        form.Children.Add(durationHeading);
        var inputs = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, 0, 0) };
        hours = AddInput(inputs, (int)previous.TotalHours, "小时");
        minutes = AddInput(inputs, previous.Minutes, "分钟");
        seconds = AddInput(inputs, previous.Seconds, "秒");
        durationInputs = new[] { hours, minutes, seconds };
        foreach (TextBox input in durationInputs) input.PreviewKeyDown += OnDurationKeyDown;
        form.Children.Add(inputs);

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
            settings.Children.Add(defaults);
        }

        if (changeScale != null)
        {
            var sizeHeading = new DockPanel { Margin = new Thickness(0, 12, 0, 2) };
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
            settings.Children.Add(sizeHeading);
            sizeSlider = new Slider
            {
                Minimum = PetScale.Minimum, Maximum = PetScale.Maximum,
                TickFrequency = PetScale.Step, SmallChange = PetScale.Step, LargeChange = PetScale.Step,
                IsSnapToTickEnabled = true, IsMoveToPointEnabled = true,
                TickPlacement = TickPlacement.BottomRight,
                Value = PetScale.Normalize(scalePercent),
                ToolTip = "20%–240%，每档 10%。人物与特效同步缩放。"
            };
            System.Windows.Automation.AutomationProperties.SetName(sizeSlider, "人物大小百分比");
            sizeSlider.ValueChanged += delegate
            {
                int percent = PetScale.Normalize(sizeSlider.Value);
                sizeLabel.Text = percent + "%";
                changeScale(percent);
            };
            settings.Children.Add(sizeSlider);
        }

        var layerRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        layerRow.Children.Add(new TextBlock { Text = "显示位置", FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        layer.Items.Add("始终置顶");
        layer.Items.Add("保持底层");
        layer.ToolTip = "所有角色共用此设置。置顶时显示在其他应用上方。";
        System.Windows.Automation.AutomationProperties.SetName(layer, "桌宠显示位置");
        layer.SelectedIndex = alwaysOnTop ? 0 : 1;
        layer.SelectionChanged += delegate { if (!reflectingLayer) changeLayer(layer.SelectedIndex == 0); };
        layerRow.Children.Add(layer);
        var effectHeading = new DockPanel { Margin = new Thickness(0, 10, 0, 5) };
        var sound = new CheckBox { Content = "到时播放提示音", IsChecked = playSound, VerticalAlignment = VerticalAlignment.Center };
        sound.Click += delegate { changeSound(sound.IsChecked == true); };
        DockPanel.SetDock(sound, Dock.Right);
        effectHeading.Children.Add(sound);
        effectHeading.Children.Add(effectTitle);
        settings.Children.Add(effectHeading);
        effects = new AlertEffectPicker(changeEffect);
        ShowAlertEffects(character ?? PetAppearance.All[0].Character, effect);
        settings.Children.Add(effects.WithPreview(previewEffect));

        if (chooseAppearance != null)
        {
            var appearanceButton = new Button
            {
                Content = "角色小屋",
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 12, 0, 0)
            };
            appearanceButton.Click += delegate { chooseAppearance(); };
            settings.Children.Add(appearanceButton);
        }

        if (animationSettings != null) settings.Children.Add(animationSettings);
        var actions = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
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
        if (openReminders != null)
        {
            var reminderRow = new DockPanel();
            var open = new Button
            {
                Content = "日程提醒", MinWidth = 88, MinHeight = 32, FontSize = 13,
                Padding = new Thickness(10, 5, 10, 5), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "安排未来几天的提醒，桌宠会按档位提醒"
            };
            System.Windows.Automation.AutomationProperties.SetName(open, "打开日程设置");
            open.Click += delegate { openReminders(); };
            DockPanel.SetDock(open, Dock.Right);
            reminderRow.Children.Add(open);
            var summary = new TextBlock
            {
                Text = reminderSummary != null ? reminderSummary() : "",
                FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
            };
            reminderRow.Children.Add(summary);
            refreshReminderSummary = delegate { summary.Text = reminderSummary == null ? "" : reminderSummary(); };
            form.Children.Add(new Border
            {
                Background = (Brush)FindResource("Surface"),
                BorderBrush = (Brush)FindResource("Outline"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 8, 6),
                Margin = new Thickness(0, 8, 0, 0),
                Child = reminderRow
            });
        }
        form.Children.Add(layerRow);
        advanced = new Expander { Content = settings, Margin = new Thickness(0, 10, 0, 0), IsExpanded = expandedByDefault };
        advanced.SetResourceReference(StyleProperty, "PetSettingsExpander");
        var advancedHeading = new DockPanel();
        if (saveExpandedDefault != null)
        {
            var defaultToggle = new ToggleButton { IsChecked = expandedByDefault, Margin = new Thickness(8, 0, 0, 0),
                ToolTip = "勾选后，下次打开计时设置时自动展开更多设置；当前面板仍由左侧按钮控制。" };
            defaultToggle.SetResourceReference(StyleProperty, "SettingsDefaultToggle");
            System.Windows.Automation.AutomationProperties.SetName(defaultToggle, "默认展开更多设置");
            Action updateDefaultLabel = delegate { defaultToggle.Content = (expandedByDefault ? "✓ " : "　") + "下次展开"; };
            updateDefaultLabel();
            defaultToggle.Click += delegate
            {
                bool requested = defaultToggle.IsChecked == true;
                if (saveExpandedDefault(requested)) { expandedByDefault = requested; error.Visibility = Visibility.Collapsed; }
                else
                {
                    defaultToggle.IsChecked = expandedByDefault;
                    error.Text = "默认展开状态未能保存，请检查本地配置目录权限。";
                    error.Visibility = Visibility.Visible;
                }
                updateDefaultLabel();
            };
            DockPanel.SetDock(defaultToggle, Dock.Right); advancedHeading.Children.Add(defaultToggle);
        }
        var expandButton = new Button { ToolTip = "开机自启动、人物大小、形象、提示音、特效和动画设置" };
        expandButton.SetResourceReference(StyleProperty, "SettingsExpandButton");
        System.Windows.Automation.AutomationProperties.SetName(expandButton, "展开或收起更多设置");
        Action updateExpandedLabel = delegate { expandButton.Content = advanced.IsExpanded ? "收起更多设置" : "展开更多设置"; };
        updateExpandedLabel();
        expandButton.Click += delegate { advanced.IsExpanded = !advanced.IsExpanded; };
        advanced.Expanded += delegate { updateExpandedLabel(); };
        advanced.Collapsed += delegate { updateExpandedLabel(); };
        advancedHeading.Children.Add(expandButton);
        advanced.Header = advancedHeading;
        form.Children.Add(advanced);
        Loaded += delegate { hours.Focus(); hours.SelectAll(); };
    }

    private static FrameworkElement CreateLoginStartupOption(LoginStartup startup)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 2) };
        var option = new CheckBox { Content = "开机自启动 · 全局", ToolTip = "登录当前 Windows 账户时启动桌宠。Windows 启动应用中的禁用设置优先。" };
        System.Windows.Automation.AutomationProperties.SetName(option, "开机自启动");
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Visibility = Visibility.Collapsed };
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        panel.Children.Add(option);
        panel.Children.Add(feedback);
        Action<bool?> sync = delegate(bool? requested)
        {
            string error;
            bool? state = startup.Registration(requested, out error);
            if (!state.HasValue && requested.HasValue)
            {
                string readError;
                state = startup.Registration(null, out readError);
            }
            option.IsChecked = state;
            option.IsEnabled = state.HasValue;
            feedback.Text = error;
            feedback.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        };
        option.Click += delegate { sync(option.IsChecked == true); };
        panel.IsVisibleChanged += delegate { if (panel.IsVisible) sync(null); };
        return panel;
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
            Height = 50,
            MaxLength = 2,
            FontSize = 26,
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
