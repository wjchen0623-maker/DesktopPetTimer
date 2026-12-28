using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

/// <summary>已收纳提醒的安静入口。跟随桌宠层级，不启动提醒特效。</summary>
internal sealed class ReminderBadgeWindow : Window
{
    private readonly TextBlock count;
    private readonly Button open;
    internal ReminderBadgeWindow(Action restore)
    {
        Title = "待处理提醒";
        Width = 144;
        Height = 48;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        Resources.MergedDictionaries.Add(AppResources.Theme("DialogTheme.xaml"));
        SetResourceReference(IconProperty, "CharacterPortrait");
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        label.Children.Add(DialogTheme.Portrait(22));
        count = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        label.Children.Add(count);
        open = new Button { Content = label, Padding = new Thickness(5,4,5,4), Margin = new Thickness(4),
            ToolTip = "查看已收纳的日程提醒" };
        open.SetResourceReference(Control.BorderBrushProperty, "Accent");
        open.SetResourceReference(Control.ForegroundProperty, "Ink");
        open.Click += delegate { restore(); };
        Content = open;
    }

    internal void SetCount(int number)
    {
        count.Text = "待处理  " + number + " 条";
        AutomationProperties.SetName(open, "打开" + number + "条待处理提醒");
    }
}
