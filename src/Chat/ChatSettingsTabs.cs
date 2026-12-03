using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

internal enum ChatSettingsPage { Connection, Dialogue, Proactive }

internal sealed class ChatSettingsTabs : UniformGrid
{
    private readonly Action<ChatSettingsPage> showPage;
    private readonly Action<string[]> saveOrder;
    private Button pressed;
    private Point start;
    private bool dragging;

    internal ChatSettingsTabs(string[] saved, Action<ChatSettingsPage> showPage, Action<string[]> saveOrder)
    {
        this.showPage = showPage;
        this.saveOrder = saveOrder;
        var defaults = Enum.GetNames(typeof(ChatSettingsPage));
        Columns = defaults.Length;
        Rows = 1;
        ClipToBounds = true;
        foreach (string id in (saved ?? new string[0]).Where(defaults.Contains).Concat(defaults).Distinct())
        {
            var page = (ChatSettingsPage)Enum.Parse(typeof(ChatSettingsPage), id);
            var button = new Button { Content = page == ChatSettingsPage.Connection ? "模型连接" :
                page == ChatSettingsPage.Dialogue ? "对话设置" : "主动搭话", Tag = page,
                Padding = new Thickness(6, 9, 6, 9), Margin = new Thickness(3, 0, 3, 0),
                ToolTip = "点击切换，按住左右拖动调整顺序", RenderTransform = new TranslateTransform() };
            button.Click += delegate { Select(page); };
            button.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                button.Focus();
                start = e.GetPosition(this);
                if (!CaptureMouse()) return;
                pressed = button;
                e.Handled = true;
            };
            Children.Add(button);
        }
        Select((ChatSettingsPage)((Button)Children[0]).Tag);
    }

    internal void Select(ChatSettingsPage page)
    {
        foreach (Button button in Children)
        {
            bool active = (ChatSettingsPage)button.Tag == page;
            if (active) button.SetResourceReference(StyleProperty, "PrimaryButton");
            else button.ClearValue(StyleProperty);
            AutomationProperties.SetItemStatus(button, active ? "当前页" : "");
        }
        showPage(page);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (pressed == null) return;
        Point position = e.GetPosition(this);
        double dx = position.X - start.X;
        if (!dragging && Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance) return;
        dragging = true;
        Cursor = Cursors.SizeWE;
        int from = Children.IndexOf(pressed), to = IndexAt(position);
        double width = ActualWidth / Columns;
        for (int i = 0; i < Columns; i++)
        {
            double shift = 0;
            if (i == from) shift = Math.Max(-from * width, Math.Min((Columns - 1 - from) * width, dx));
            else if (i > from && i <= to) shift = -width;
            else if (i < from && i >= to) shift = width;
            ((TranslateTransform)Children[i].RenderTransform).X = shift;
        }
        SetZIndex(pressed, 1);
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (pressed == null) return;
        Button button = pressed;
        Point position = e.GetPosition(this);
        bool moved = dragging || Math.Abs(position.X - start.X) >= SystemParameters.MinimumHorizontalDragDistance;
        bool inside = new Rect(RenderSize).Contains(position);
        int from = Children.IndexOf(button), to = IndexAt(position);
        ReleaseMouseCapture();
        e.Handled = true;
        if (!inside) return;
        if (!moved && to == from) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        else if (moved && to != from)
        {
            Children.RemoveAt(from);
            Children.Insert(to, button);
            button.Focus();
            saveOrder(Children.Cast<Button>().Select(b => b.Tag.ToString()).ToArray());
        }
    }

    private int IndexAt(Point position)
    {
        return Math.Max(0, Math.Min(Columns - 1, (int)(position.X * Columns / ActualWidth)));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (pressed == null) return;
        SetZIndex(pressed, 0);
        foreach (Button button in Children) ((TranslateTransform)button.RenderTransform).X = 0;
        pressed = null;
        dragging = false;
        ClearValue(CursorProperty);
    }
}
