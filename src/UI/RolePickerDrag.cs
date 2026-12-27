using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

// Keep the ComboBox's native mouse capture. A normal click or keyboard selection
// still belongs to WPF. A vertical drag consumes the release before it selects a row.
internal sealed class RolePickerDrag
{
    private readonly ComboBox picker;
    private readonly Action<int,int> move;
    private readonly DispatcherTimer scroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(170) };
    private ScrollViewer list;
    private Border guide;
    private int from = -1;
    private Point start, pointer;
    private bool dragging;

    internal RolePickerDrag(ComboBox picker, Action<int,int> move)
    {
        this.picker = picker;
        this.move = move;
        picker.PreviewMouseLeftButtonDown += Begin;
        picker.PreviewMouseMove += Drag;
        picker.PreviewMouseLeftButtonUp += End;
        picker.DropDownClosed += delegate { Reset(); };
        picker.LostMouseCapture += delegate { if (!picker.IsMouseCaptureWithin) Reset(); };
        scroll.Tick += delegate
        {
            if (pointer.Y < 16) list.LineUp(); else list.LineDown();
            list.UpdateLayout();
            Target();
        };
    }

    private void Begin(object sender, MouseButtonEventArgs e)
    {
        if (!picker.IsDropDownOpen || picker.Items.Count < 2) return;
        var row = ItemsControl.ContainerFromElement(picker, e.OriginalSource as DependencyObject) as ComboBoxItem;
        if (row == null) return;
        for (DependencyObject parent = row; parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            list = parent as ScrollViewer;
            if (list != null) break;
        }
        if (list == null) return;
        from = picker.ItemContainerGenerator.IndexFromContainer(row);
        start = e.GetPosition(list);
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        if (from < 0) return;
        if (e.LeftButton != MouseButtonState.Pressed) { Reset(); return; }
        pointer = e.GetPosition(list);
        if (!dragging && Math.Abs(pointer.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragging = true;
        e.Handled = true;
        list.Cursor = Cursors.SizeNS;
        scroll.IsEnabled = list.ScrollableHeight > 0 && new Rect(list.RenderSize).Contains(pointer) &&
            (pointer.Y < 16 || pointer.Y > list.ActualHeight - 16);
        Target();
    }

    private int Target()
    {
        if (guide != null) guide.Visibility = Visibility.Collapsed;
        if (!new Rect(list.RenderSize).Contains(pointer)) return -1;
        var hit = list.InputHitTest(pointer) as DependencyObject;
        var row = hit == null ? null : ItemsControl.ContainerFromElement(picker, hit) as ComboBoxItem;
        if (row == null) return -1;
        int to = picker.ItemContainerGenerator.IndexFromContainer(row);
        if (to < 0 || to == from) return -1;
        guide = (Border)row.Template.FindName("DropLine", row);
        guide.VerticalAlignment = to < from ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        guide.Visibility = Visibility.Visible;
        return to;
    }

    private void End(object sender, MouseButtonEventArgs e)
    {
        if (from < 0) return;
        pointer = e.GetPosition(list);
        int source = from;
        bool moved = dragging || Math.Abs(pointer.Y - start.Y) >= SystemParameters.MinimumVerticalDragDistance;
        int to = moved ? Target() : -1;
        Reset();
        if (!moved) return;
        e.Handled = true;
        if (to >= 0) move(source, to);
    }

    private void Reset()
    {
        scroll.Stop();
        if (guide != null) guide.Visibility = Visibility.Collapsed;
        if (list != null) list.ClearValue(FrameworkElement.CursorProperty);
        guide = null;
        list = null;
        from = -1;
        dragging = false;
    }
}
