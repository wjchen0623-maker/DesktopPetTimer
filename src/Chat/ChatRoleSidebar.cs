using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

// Both parts live in the bubble window so they share its layer, palette and lifetime.
internal sealed class ChatRoleSidebar : Border
{
    internal readonly Button Trigger;
    internal readonly ListBox Roles;
    private readonly ContentPresenter arrow;
    private readonly RotateTransform direction = new RotateTransform();

    internal ChatRoleSidebar(Window owner, IList<ChatCharacter> characters, ChatCharacter current,
        Action toggle, Action<ChatCharacter> choose)
    {
        Trigger = ChatUi.Button(null, toggle);
        Trigger.FontSize = 14;
        Trigger.FontWeight = FontWeights.SemiBold;
        Trigger.Padding = new Thickness(8, 2, 8, 2);
        Trigger.Margin = new Thickness(4, 0, 4, 0);
        Trigger.MinHeight = 26;
        Trigger.ToolTip = "切换聊天角色，分别保留记录和草稿";
        System.Windows.Automation.AutomationProperties.SetName(Trigger, "切换聊天角色 · " + current.Name);
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        label.Children.Add(new TextBlock { Text = current.Name, MaxWidth = 62, TextTrimming = TextTrimming.CharacterEllipsis });
        arrow = new ContentPresenter { Content = false, ContentTemplate = (DataTemplate)owner.FindResource("DisclosureIndicator"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6,0,0,0), RenderTransformOrigin = new Point(.5,.5) };
        label.Children.Add(arrow);
        Trigger.Content = label;

        Roles = new ListBox { ItemsSource = characters, SelectedValuePath = "Id", SelectedValue = current.Id,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            ItemContainerStyle = (Style)owner.FindResource("ChatRoleRow") };
        System.Windows.Automation.AutomationProperties.SetName(Roles, "聊天角色");
        ScrollViewer.SetHorizontalScrollBarVisibility(Roles, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(Roles, ScrollBarVisibility.Auto);
        VirtualizingStackPanel.SetVirtualizationMode(Roles, VirtualizationMode.Recycling);
        arrow.RenderTransform = direction;
        Roles.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
        {
            var button = e.OriginalSource as Button;
            var choice = button == null ? null : button.DataContext as ChatCharacter;
            if (choice != null) choose(choice);
        }));
        var roster = new DockPanel();
        var rosterTitle = new TextBlock { Text = "切换角色", FontWeight = FontWeights.SemiBold, Margin = new Thickness(6,3,0,6) };
        DockPanel.SetDock(rosterTitle, Dock.Top);
        roster.Children.Add(rosterTitle);
        roster.Children.Add(Roles);
        Child = roster;
        Visibility = Visibility.Collapsed;
        VerticalAlignment = VerticalAlignment.Top;
        Padding = new Thickness(7);
        CornerRadius = new CornerRadius(15);
        BorderThickness = new Thickness(1);
        Background = CharacterTheme.Current.Brush("BubbleFill");
        BorderBrush = (Brush)owner.FindResource("Outline");
    }

    internal bool Open { get { return Visibility == Visibility.Visible; } }
    internal const double PreferredWidth = 148;

    internal void Position(bool left, double width, double height)
    {
        direction.Angle = left ? 90 : -90;
        arrow.Content = Open;
        if (!Open) return;
        DockPanel.SetDock(this, left ? Dock.Left : Dock.Right);
        Margin = left ? new Thickness(8,8,0,8) : new Thickness(0,8,8,8);
        Width = width - 8;
        MaxHeight = Math.Max(0, height - 16);
    }
}
