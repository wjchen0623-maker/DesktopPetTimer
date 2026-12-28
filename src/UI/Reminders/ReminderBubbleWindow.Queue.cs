using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

/// <summary>日程气泡的队列导航。列表只传递选中的事件，不直接修改调度或回应状态。</summary>
internal sealed partial class ReminderBubbleWindow
{
    private Action<ReminderEvent> choose;
    private Action fold;
    private readonly StackPanel navigation = new StackPanel { Visibility = Visibility.Collapsed };
    private const int RowHeight = 46;
    private readonly ScrollViewer choices = new ScrollViewer { MaxHeight = 4 * RowHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Visibility = Visibility.Collapsed };
    private readonly TextBlock counter = new TextBlock { FontWeight = FontWeights.SemiBold };
    private readonly ContentControl indicator = new ContentControl { Content = false, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border priority = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 1),
        Margin = new Thickness(7,0,0,0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Button toggle = SmallButton(null);
    private readonly Button foldButton = SmallButton("收起");
    private List<ReminderOccurrence> items = new List<ReminderOccurrence>();
    private int selected;

    private static Button SmallButton(string label)
    {
        return new Button { Content = label, FontSize = 12, Padding = new Thickness(9, 4, 9, 4),
            VerticalContentAlignment = VerticalAlignment.Center };
    }

    private void BuildNavigation(DockPanel header)
    {
        foldButton.Visibility = Visibility.Collapsed;
        foldButton.ToolTip = "收起已浏览的提醒，不标记为收到。未展示的新提醒会继续弹出。";
        foldButton.Click += delegate { if (fold != null) fold(); };
        DockPanel.SetDock(foldButton, Dock.Right);
        header.Children.Add(foldButton);
        var labels = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(headingText);
        var marker = new TextBlock { Text = "重要", FontSize = 11, FontWeight = FontWeights.SemiBold };
        marker.SetResourceReference(TextBlock.ForegroundProperty, "ActionInk");
        priority.SetResourceReference(Border.BackgroundProperty, "ActionFill");
        priority.Child = marker;
        labels.Children.Add(priority);
        header.Children.Add(labels);

        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var previous = SmallButton("上一条");
        var next = SmallButton("下一条");
        previous.Click += delegate { MoveBy(-1); };
        next.Click += delegate { MoveBy(1); };
        DockPanel.SetDock(previous, Dock.Left);
        DockPanel.SetDock(next, Dock.Right);
        row.Children.Add(previous);
        row.Children.Add(next);
        toggle.Margin = new Thickness(6,0,6,0);
        toggle.ToolTip = "展开或收起待处理列表";
        AutomationProperties.SetName(toggle, "待处理列表");
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        label.Children.Add(counter);
        indicator.SetResourceReference(ContentControl.ContentTemplateProperty, "DisclosureIndicator");
        label.Children.Add(indicator);
        toggle.Content = label;
        toggle.Click += delegate { ShowChoices(!choices.IsVisible); };
        row.Children.Add(toggle);
        navigation.Children.Add(row);
        navigation.Children.Add(choices);
    }

    internal void BindQueue(Action<ReminderEvent> select, Action collect)
    {
        choose = select;
        fold = collect;
        foldButton.Visibility = Visibility.Visible;
    }

    internal void SetQueue(List<ReminderOccurrence> pending, ReminderEvent active)
    {
        int index = pending.FindIndex(item => item.Event == active);
        priority.Visibility = active.Important ? Visibility.Visible : Visibility.Collapsed;
        bool changed = selected != index || items.Count != pending.Count ||
            items.Where((item, i) => item.Event != pending[i].Event || item.Kind != pending[i].Kind || item.Due != pending[i].Due).Any();
        items = pending;
        selected = index;
        if (index < 0 || items.Count < 2)
        {
            ShowChoices(false);
            navigation.Visibility = Visibility.Collapsed;
            return;
        }
        navigation.Visibility = Visibility.Visible;
        counter.Text = "待处理  " + (selected + 1) + " / " + items.Count;
        if (changed && choices.Visibility == Visibility.Visible) ShowChoices(true);
    }

    internal void RestoreNavigationFocus()
    {
        if (toggle.IsVisible && Activate()) toggle.Focus();
    }

    private void MoveBy(int step)
    {
        if (choose == null || selected < 0 || items.Count < 2) return;
        choose(items[(selected + step + items.Count) % items.Count].Event);
    }

    private void ShowChoices(bool show)
    {
        choices.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        indicator.Content = show;
        if (!show) { choices.Content = null; return; }
        var rows = new StackPanel();
        Button active = null;
        foreach (var item in items)
        {
            var evt = item.Event;
            var button = SmallButton(null);
            button.Tag = evt;
            button.ToolTip = evt.Title + "\n" + evt.RangeText();
            AutomationProperties.SetName(button, "查看提醒 " + evt.Title);
            button.Height = RowHeight - 4;
            button.Margin = new Thickness(0,4,2,0);
            var text = new StackPanel { Width = 226 };
            text.Children.Add(new TextBlock { Text = evt.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = (evt.Important ? "重要 · " : "") + evt.LocalStart.ToString("M/d HH:mm") + " · " + item.Heading,
                Opacity = 0.85, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            button.Content = text;
            if (evt == items[selected].Event)
            {
                active = button;
                button.SetResourceReference(StyleProperty, "PrimaryButton");
            }
            button.Click += delegate { ShowChoices(false); choose(evt); };
            rows.Children.Add(button);
        }
        choices.Content = rows;
        if (active != null) active.Loaded += delegate { active.BringIntoView(); };
    }

    private void QueueKeys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (choices.IsVisible) ShowChoices(false);
            else if (fold != null) fold();
            else return;
            e.Handled = true;
        }
        else if ((e.Key == Key.Left || e.Key == Key.Right) && items.Count > 1)
        {
            MoveBy(e.Key == Key.Left ? -1 : 1);
            e.Handled = true;
        }
    }
}
