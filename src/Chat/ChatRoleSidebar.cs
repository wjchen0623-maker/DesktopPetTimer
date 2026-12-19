using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Media;

// Both parts live in the bubble window so they share its layer, palette and lifetime.
internal sealed class ChatRoleSidebar : Border
{
    internal readonly Button Trigger;
    internal readonly ListBox Roles;
    private readonly ContentPresenter arrow;
    private readonly RotateTransform direction = new RotateTransform();

    private readonly ObservableCollection<ChatCharacter> order;
    private readonly ChatSession session;
    private readonly DispatcherTimer scroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(170) };
    private ChatCharacter pressed;
    private Point start, pointer;
    private bool dragging;
    private Border guide;
    private ScrollViewer viewer;

    internal ChatRoleSidebar(Window owner, IList<ChatCharacter> characters, ChatSession session,
        Action toggle, Action<ChatCharacter> choose)
    {
        this.session = session;
        var current = session.Character;
        var available = characters.ToDictionary(c => c.Id);
        order = new ObservableCollection<ChatCharacter>(session.LoadSidebarOrder()
            .Where(id => id != null && available.ContainsKey(id)).Concat(characters.Select(c => c.Id)).Distinct().Select(id => available[id]));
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

        Roles = new ListBox { ItemsSource = order, SelectedValuePath = "Id", SelectedValue = current.Id,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            ItemContainerStyle = (Style)owner.FindResource("ChatRoleRow") };
        System.Windows.Automation.AutomationProperties.SetName(Roles, "聊天角色");
        ScrollViewer.SetHorizontalScrollBarVisibility(Roles, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(Roles, ScrollBarVisibility.Auto);
        VirtualizingStackPanel.SetVirtualizationMode(Roles, VirtualizationMode.Recycling);
        Roles.PreviewMouseLeftButtonDown += BeginDrag;
        Roles.PreviewMouseMove += MoveDrag;
        Roles.PreviewMouseLeftButtonUp += EndDrag;
        Roles.LostMouseCapture += delegate { if (!Roles.IsMouseCaptured) ResetDrag(); };
        Roles.IsVisibleChanged += delegate { if (!Roles.IsVisible) CancelDrag(); };
        scroll.Tick += delegate
        {
            if (pointer.Y < 18) viewer.LineUp(); else viewer.LineDown();
            viewer.UpdateLayout();
            DropIndex();
        };
        arrow.RenderTransform = direction;
        Roles.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
        {
            var button = e.OriginalSource as Button;
            var choice = button == null ? null : button.DataContext as ChatCharacter;
            if (choice != null) choose(choice);
        }));
        var roster = new DockPanel();
        var rosterTitle = new TextBlock { Text = "切换角色", FontWeight = FontWeights.SemiBold, Margin = new Thickness(6,3,0,6) };
        var header = new DockPanel();
        var hint = new TextBlock { Text = "拖动排序", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,3,2) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        DockPanel.SetDock(hint, Dock.Right);
        header.Children.Add(hint);
        header.Children.Add(rosterTitle);
        DockPanel.SetDock(header, Dock.Top);
        roster.Children.Add(header);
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

    private ListBoxItem RowAt(Point point)
    {
        var hit = Roles.InputHitTest(point) as DependencyObject;
        return hit == null ? null : ItemsControl.ContainerFromElement(Roles, hit) as ListBoxItem;
    }

    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        start = e.GetPosition(Roles);
        var row = RowAt(start);
        if (row == null || !Roles.CaptureMouse()) return;
        pressed = (ChatCharacter)row.DataContext;
        for (DependencyObject parent = row; parent != null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is ScrollViewer) { viewer = (ScrollViewer)parent; break; }
        e.Handled = true;
    }

    private void MoveDrag(object sender, MouseEventArgs e)
    {
        if (pressed == null) return;
        pointer = e.GetPosition(Roles);
        if (!dragging && Math.Abs(pointer.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragging = true;
        Roles.Cursor = Cursors.SizeNS;
        scroll.IsEnabled = viewer != null && new Rect(Roles.RenderSize).Contains(pointer) &&
            (pointer.Y < 18 || pointer.Y > Roles.ActualHeight - 18);
        DropIndex();
        e.Handled = true;
    }

    private int DropIndex()
    {
        if (guide != null) guide.Visibility = Visibility.Collapsed;
        if (!new Rect(Roles.RenderSize).Contains(pointer)) return -1;
        var row = RowAt(new Point(20, pointer.Y));
        if (row == null) return -1;
        int from = order.IndexOf(pressed), to = Roles.ItemContainerGenerator.IndexFromContainer(row);
        if (to < 0 || to == from) return -1;
        guide = (Border)row.Template.FindName("DropLine", row);
        guide.VerticalAlignment = to < from ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        guide.Visibility = Visibility.Visible;
        return to;
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (pressed == null) return;
        e.Handled = true;
        pointer = e.GetPosition(Roles);
        var row = RowAt(pointer);
        var item = pressed;
        bool moved = dragging || Math.Abs(pointer.Y - start.Y) >= SystemParameters.MinimumVerticalDragDistance;
        int to = moved ? DropIndex() : -1;
        Roles.ReleaseMouseCapture();
        if (!moved && row != null && row.DataContext == item)
            ((Button)row.Template.FindName("Pick", row)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (to < 0) return;
        var ids = order.Select(c => c.Id).ToList();
        int from = order.IndexOf(item);
        ids.RemoveAt(from);
        ids.Insert(to, item.Id);
        try { session.SaveSidebarOrder(ids.ToArray()); }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException)) throw;
            DialogTheme.Message(Window.GetWindow(this), "角色排序", "未能保存顺序，请检查聊天数据目录的写入权限。");
            return;
        }
        order.Move(from, to);
        Roles.ScrollIntoView(item);
    }

    internal bool CancelDrag()
    {
        if (pressed == null) return false;
        Roles.ReleaseMouseCapture();
        return true;
    }

    private void ResetDrag()
    {
        scroll.Stop();
        if (guide != null) guide.Visibility = Visibility.Collapsed;
        guide = null;
        viewer = null;
        pressed = null;
        dragging = false;
        Roles.ClearValue(CursorProperty);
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
