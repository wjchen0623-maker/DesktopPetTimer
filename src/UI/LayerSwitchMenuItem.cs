using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

internal sealed class LayerSwitchMenuItem : MenuItem
{
    private FrameworkElement lane, knob;
    private TranslateTransform position;
    private double pressX, startOffset;
    private ContextMenu dragHost;
    private bool moved;

    internal LayerSwitchMenuItem()
    {
        Header = "始终置顶";
        AutomationProperties.SetName(this, "始终置顶");
        ToolTip = "点击或拖动切换。左侧保持底层，右侧始终置顶。";
        IsCheckable = true;
        StaysOpenOnClick = true;
        SetResourceReference(StyleProperty, "PetLayerSwitch");
        Checked += delegate { Snap(true); };
        Unchecked += delegate { Snap(true); };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        lane = (FrameworkElement)GetTemplateChild("Lane");
        knob = (FrameworkElement)GetTemplateChild("Knob");
        if (lane == null || knob == null) { position = null; return; }
        position = new TranslateTransform();
        knob.RenderTransform = position;
        Snap(false);
    }

    private double Travel { get { return lane.Width - knob.Width; } }

    private void Snap(bool animate)
    {
        if (position == null) return;
        double from = position.X, to = IsChecked ? Travel : 0;
        position.BeginAnimation(TranslateTransform.XProperty, null);
        position.X = to;
        if (animate && IsVisible && SystemParameters.ClientAreaAnimation && Math.Abs(from - to) > .1)
            position.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(130))
            { DecelerationRatio = .8, FillBehavior = FillBehavior.Stop });
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (e.Handled || position == null || dragHost != null) return;
        dragHost = ItemsControl.ItemsControlFromItemContainer(this) as ContextMenu;
        if (dragHost == null) return;
        // The open menu already captures its subtree. A second capture on the knob
        // would compete with WPF when the pet changes its native window layer.
        dragHost.PreviewMouseMove += Drag;
        dragHost.PreviewMouseLeftButtonUp += EndDrag;
        dragHost.Closed += CancelDrag;
        moved = false;
        pressX = e.GetPosition(this).X;
        startOffset = position.X;
        position.BeginAnimation(TranslateTransform.XProperty, null);
        position.X = startOffset;
        e.Handled = true;
    }

    private void TrackPointer(double x)
    {
        double delta = x - pressX;
        if (Math.Abs(delta) >= SystemParameters.MinimumHorizontalDragDistance) moved = true;
        if (moved) position.X = Math.Max(0, Math.Min(Travel, startOffset + delta));
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) { CancelDrag(sender, e); return; }
        TrackPointer(e.GetPosition(this).X);
        e.Handled = true;
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var release = e.GetPosition(this);
        if (release.Y < 0 || release.Y > ActualHeight) { CancelDrag(sender, e); return; }
        TrackPointer(release.X);
        bool next = moved ? position.X >= Travel / 2 : !IsChecked;
        DetachDrag();
        if (next != IsChecked) IsChecked = next;
        else Snap(true);
    }

    private void CancelDrag(object sender, RoutedEventArgs e)
    {
        DetachDrag();
        Snap(false);
    }

    private void DetachDrag()
    {
        dragHost.PreviewMouseMove -= Drag;
        dragHost.PreviewMouseLeftButtonUp -= EndDrag;
        dragHost.Closed -= CancelDrag;
        dragHost = null;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Left || e.Key == Key.Right || e.Key == Key.Space)
        {
            IsChecked = e.Key == Key.Space ? !IsChecked : e.Key == Key.Right;
            e.Handled = true;
        }
        else base.OnPreviewKeyDown(e);
    }
}
