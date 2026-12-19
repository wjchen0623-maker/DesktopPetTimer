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
    private readonly Action refreshReminderSummary;
    private readonly ComboBox layer = new ComboBox();
    private readonly TextBlock effectTitle = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Text = "到时特效", Margin = new Thickness(0, 0, 12, 0) };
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
        effectTitle.ToolTip = "到时特效 · " + character.name + "（按角色保存）";
        effects.ShowSelection(character, selected);
    }

    internal void RefreshReminderSummary()
    {
        if (refreshReminderSummary != null) refreshReminderSummary();
    }

    internal TimeSpan? Duration { get; private set; }
    internal bool Accepted { get; private set; }
    private bool modeless;
    private readonly Button start, stop;

    internal void CountdownEnded()
    {
        // Keep any duration the user is already editing.
        if (stop != null) stop.Visibility = Visibility.Collapsed;
        start.Content = "开始计时";
    }

    internal void ShowModeless() { modeless = true; Show(); }

    internal TimerDialog(TimeSpan previous, bool running, bool alwaysOnTop, bool playSound,
        Action<bool> changeLayer, Action<bool> changeSound, Action chooseAppearance = null,
        PetAlertEffect effect = null, Action<PetAlertEffect> changeEffect = null, Action previewEffect = null,
        TimeSpan? defaultDuration = null, Func<TimeSpan, bool> saveDefaultDuration = null,
        Action openReminders = null,
        Func<string> reminderSummary = null, PetCharacterPack character = null, LoginStartup loginStartup = null,
        int holdSeconds = 0, Func<int, bool> saveHoldSeconds = null)
    {
        Title = "设置倒计时";
        Width = PreferredWidth;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var form = new StackPanel { Margin = new Thickness(16, 10, 16, 10) };
        var settings = new StackPanel();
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
            var defaults = new DockPanel { Margin = new Thickness(0, 6, 0, 2), ToolTip = "所有角色共用默认时长" };
            var clear = new Button { Content = "清除默认", Padding = new Thickness(6, 5, 6, 5), FontSize = 12 };
            var save = new Button { Content = "设为默认", Padding = new Thickness(6, 5, 6, 5), FontSize = 12, Margin = new Thickness(6, 0, 6, 0) };
            clear.ToolTip = "清除后，下次空闲时打开从 0 开始填写。";
            save.ToolTip = "保存上方填写的时长；不会启动或改动当前倒计时。";
            DockPanel.SetDock(clear, Dock.Right); defaults.Children.Add(clear);
            DockPanel.SetDock(save, Dock.Right); defaults.Children.Add(save);
            defaults.Children.Add(new TextBlock { Text = "默认时长", FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
            var label = new TextBlock { Foreground = (Brush)FindResource("Muted"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            defaults.Children.Add(label);
            Action<TimeSpan> showDefault = delegate(TimeSpan value)
            {
                label.Text = value > TimeSpan.Zero ? PetWindow.FormatRemaining(value) : "未设置";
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

        var layerRow = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
        layerRow.Children.Add(new TextBlock { Text = "显示位置", FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        layer.Items.Add("始终置顶");
        layer.Items.Add("保持底层");
        layer.ToolTip = "所有角色共用此设置。置顶时显示在其他应用上方。";
        System.Windows.Automation.AutomationProperties.SetName(layer, "桌宠显示位置");
        layer.SelectedIndex = alwaysOnTop ? 0 : 1;
        layer.SelectionChanged += delegate { if (!reflectingLayer) changeLayer(layer.SelectedIndex == 0); };
        if (chooseAppearance != null)
        {
            var room = new Button { Content = "角色小屋", MinWidth = 88, FontSize = 13, Padding = new Thickness(10, 5, 10, 5),
                ToolTip = "切换角色、调整大小、管理随机动作和特效", Margin = new Thickness(8, 0, 0, 0) };
            room.Click += delegate { chooseAppearance(); };
            DockPanel.SetDock(room, Dock.Right);
            layerRow.Children.Add(room);
        }
        layerRow.Children.Add(layer);
        effects = new AlertEffectPicker(changeEffect);
        ShowAlertEffects(character ?? PetAppearance.All[0].Character, effect);
        var effectRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        effectRow.Children.Add(effectTitle);
        effectRow.Children.Add(effects.WithPreview(previewEffect));
        settings.Children.Add(effectRow);
        if (saveHoldSeconds != null) settings.Children.Add(CreateAlertHoldOptions(holdSeconds, saveHoldSeconds));

        var switches = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0), ToolTip = "所有角色共用这两项设置" };
        var sound = new CheckBox { Content = "到时播放提示音", IsChecked = playSound, VerticalAlignment = VerticalAlignment.Top };
        sound.Click += delegate { changeSound(sound.IsChecked == true); };
        switches.Children.Add(sound);
        if (loginStartup != null) switches.Children.Add(CreateLoginStartupOption(loginStartup));
        settings.Children.Add(switches);

        var actions = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
        if (running)
        {
            stop = AddButton(actions, "停止计时", Accept);
            stop.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(stop, Dock.Right);
        }
        start = AddButton(actions, running ? "重新开始" : "开始计时", ReadDuration);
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
        var extras = new Border { Child = settings, BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 9, 0, 0), Padding = new Thickness(0, 4, 0, 0) };
        extras.SetResourceReference(Border.BorderBrushProperty, "Outline");
        form.Children.Add(extras);
        Loaded += delegate { hours.Focus(); hours.SelectAll(); };
    }

    private FrameworkElement CreateAlertHoldOptions(int seconds, Func<int, bool> save)
    {
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0),
            ToolTip = "所有角色共用。确认倒计时后，底层桌宠会短暂置顶。此时点开计时框，可继续设置下一轮。" };
        row.Children.Add(new TextBlock { Text = "确认后停留", FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        var choices = new UniformGrid { Rows = 1 };
        row.Children.Add(choices);
        foreach (var label in new[] { "立即恢复", "1 秒", "2 秒" })
        {
            int value = choices.Children.Count;
            var button = new RadioButton { Content = label, IsChecked = seconds == value,
                MinWidth = 0, MinHeight = 30, Margin = new Thickness(5, 0, 0, 0) };
            button.SetResourceReference(StyleProperty, "SettingsDefaultToggle");
            System.Windows.Automation.AutomationProperties.SetName(button, "确认后停留 " + label);
            button.Checked += delegate
            {
                if (seconds == value) return;
                if (save(value)) { seconds = value; error.Visibility = Visibility.Collapsed; }
                else
                {
                    ((RadioButton)choices.Children[seconds]).IsChecked = true;
                    error.Text = "停留时间未能保存，请检查本地配置目录权限。";
                    error.Visibility = Visibility.Visible;
                }
            };
            choices.Children.Add(button);
        }
        return row;
    }

    private static FrameworkElement CreateLoginStartupOption(LoginStartup startup)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var option = new CheckBox { Content = "开机自启动", ToolTip = "登录当前 Windows 账户时启动桌宠。Windows 启动应用中的禁用设置优先。" };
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
