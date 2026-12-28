using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

/// <summary>
/// 桌宠旁边的日程提醒卡片：不抢焦点、不进入任务栏，跟随角色层级。
/// 只负责展示和收集回应，状态变化由 PetWindow 应用并持久化。
/// </summary>
internal sealed partial class ReminderBubbleWindow : Window
{
    private readonly TextBlock saveError;
    private Button studyPause, nextLine;
    private readonly TextBlock headingText, messageText, detailText;
    internal ReminderBubbleWindow(string heading, string message, string detail,
        Action acknowledge, Action complete, Action snooze, Action<string> study = null, Action<int> previewStep = null)
    {
        Title = "日程提醒";
        Width = 328;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        FontSize = 14;
        Resources.MergedDictionaries.Add(AppResources.Theme("DialogTheme.xaml"));
        SetResourceReference(IconProperty, "CharacterPortrait");

        var content = new StackPanel();
        headingText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Accent"),
        };
        var header = new DockPanel();
        header.Children.Add(DialogTheme.Portrait(24));
        BuildNavigation(header);
        content.Children.Add(header);
        messageText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = (Brush)FindResource("Ink"),
            FontSize = 15
        };
        content.Children.Add(messageText);
        detailText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
            Foreground = (Brush)FindResource("Muted"), FontSize = 12
        };
        content.Children.Add(detailText);

        saveError = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("Error"), FontSize = 12 };
        content.Children.Add(saveError);
        content.Children.Add(navigation);
        SetText(heading, message, detail);
        var buttons = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        foreach (double weight in new[] { 0.9, 1.0, 1.28 })
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
        var accept = new Button { Content = "收到", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
        accept.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        accept.Click += delegate { acknowledge(); };
        var done = new Button { Content = "已完成", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
        done.ToolTip = "完成并归档。原定结束前，展开「历史日程」中的这条记录即可恢复提醒。";
        done.Click += delegate { complete(); };
        var later = new Button { Content = "稍后 10 分钟", Padding = new Thickness(10, 6, 10, 6), FontSize = 12 };
        later.Click += delegate { snooze(); };
        System.Windows.Automation.AutomationProperties.SetName(accept, "收到提醒");
        System.Windows.Automation.AutomationProperties.SetName(done, "标记已完成");
        System.Windows.Automation.AutomationProperties.SetName(later, "稍后提醒");
        Grid.SetColumn(done, 1);
        Grid.SetColumn(later, 2);
        buttons.Children.Add(accept);
        buttons.Children.Add(done);
        buttons.Children.Add(later);
        if (previewStep != null)
        {
            fold = acknowledge;
            foldButton.Content = "关闭";
            foldButton.ToolTip = "关闭预览";
            foldButton.Visibility = Visibility.Visible;
            var controls = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = buttons.Margin };
            foreach (int step in new[] { -1, 0, 1 })
            {
                var button = SmallButton(step == 0 ? "换一句" : step < 0 ? "上一场景" : "下一场景");
                if (step == 0)
                {
                    nextLine = button;
                    button.SetResourceReference(StyleProperty, "PrimaryButton");
                }
                button.Margin = new Thickness(2,0,2,0);
                int direction = step;
                button.Click += delegate { previewStep(direction); };
                controls.Children.Add(button);
            }
            content.Children.Add(controls);
        }
        else if (study == null) content.Children.Add(buttons);
        else
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns=3, Margin=new Thickness(0,8,0,0) };
            buttons.Children.Clear();
            accept.Padding = new Thickness(2,5,2,5);
            accept.Margin = new Thickness(2);
            grid.Children.Add(accept);
            string[] labels = {"本节完成","先停待续","休息 10 分","再学 15 分","再学 30 分"};
            string[] actions = {"finish","stop","pause10","extend15","extend30"};
            for (int i=0;i<labels.Length;i++)
            {
                string op=actions[i];
                var btn=new Button { Content=labels[i], FontSize=12, Padding=new Thickness(2,5,2,5), Margin=new Thickness(2) };
                if (op=="pause10") studyPause=btn;
                btn.Click += delegate { study(op=="pause10" && headingText.Text=="休息结束" ? "resume" : op); };
                grid.Children.Add(btn);
            }
            content.Children.Add(grid);
            SetText(heading,message,detail);
        }

        var card = new Border
        {
            Background = CharacterTheme.Current.Brush("BubbleFill"),
            BorderBrush = (Brush)FindResource("Accent"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(8),
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.45 },
            Child = content
        };
        Content = card;
        PreviewKeyDown += QueueKeys;
        PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (!e.Handled && e.Key == System.Windows.Input.Key.Escape) { acknowledge(); e.Handled = true; }
        };
    }

    internal void SetPreviewOptions(bool important, bool canRotate)
    {
        priority.Visibility = important ? Visibility.Visible : Visibility.Collapsed;
        nextLine.IsEnabled = canRotate;
        nextLine.Content = canRotate ? "换一句" : "仅一句";
    }

    internal void SyncLayer(bool raised)
    {
        if (Topmost != raised) Topmost = raised;
    }

    internal void ShowSaveError(string reason)
    {
        saveError.Text = "提醒进度未保存。" + reason;
        saveError.Visibility = Visibility.Visible;
    }

    internal void SetText(string heading, string message, string detail, bool clearError = true)
    {
        if (studyPause!=null)
        {
            studyPause.Content=heading=="休息结束" ? "恢复学习" : "休息 10 分";
            studyPause.Visibility=heading=="本节时间到" ? Visibility.Collapsed : Visibility.Visible;
        }
        headingText.Text = heading;
        messageText.Text = message;
        detailText.Text = detail;
        detailText.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        if (clearError) saveError.Visibility = Visibility.Collapsed;
    }
}
