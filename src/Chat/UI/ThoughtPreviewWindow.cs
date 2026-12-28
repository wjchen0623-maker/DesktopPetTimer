using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal enum ThoughtPreviewState { Thinking, Slow, ConnectionFailure, Timeout }

// Development-only host for the production view. It deliberately has no chat
// session, model client or storage, so every control is safe to try offline.
internal sealed class ThoughtPreviewWindow : Window
{
    private readonly Window pet;
    private readonly Func<PetChatAnchor> anchor;
    private readonly ThoughtBubbleView thought;
    private readonly DispatcherTimer animation = new DispatcherTimer();
    private DispatcherOperation placement;
    private bool closed, positioning;
    internal ThoughtPreviewState State { get; private set; }

    internal ThoughtPreviewWindow(Window pet, Func<PetChatAnchor> anchor)
    {
        this.pet = pet; this.anchor = anchor;
        Owner = pet; Title = "开发预览 · 思考框";
        OwnedWindowLayers.FollowOwner(this);
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent;
        ShowActivated = false; SizeToContent = SizeToContent.Height;
        ChatUi.Resources(this, true);
        thought = new ThoughtBubbleView(delegate { Display(ThoughtPreviewState.Thinking); }, Close,
            "开发预览：仅切回思考样式，不发送请求");
        Content = thought;
        animation.Interval = TimeSpan.FromMilliseconds(250);
        animation.Tick += delegate { thought.Tick(0); };
        pet.LocationChanged += OnMoved; pet.SizeChanged += OnSized;
        SizeChanged += OnSized;
        PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        Closed += delegate
        {
            closed = true; animation.Stop();
            if (placement != null && placement.Status == DispatcherOperationStatus.Pending) placement.Abort();
            pet.LocationChanged -= OnMoved; pet.SizeChanged -= OnSized;
        };
    }

    internal void Display(ThoughtPreviewState state, int shapeIndex = -1, int captionIndex = -1)
    {
        if (closed) return;
        State = state; animation.Stop(); thought.BeginThought(shapeIndex, captionIndex);
        string hint = "开发预览：不调用模型、不记录聊天。在「开发预览 → 思考框」中可选择轮廓和文案。";
        if (state == ThoughtPreviewState.Thinking) { thought.Tick(0); animation.Start(); }
        else if (state == ThoughtPreviewState.Slow) thought.Tick(21);
        else thought.ShowFailure(state == ThoughtPreviewState.Timeout ? "等待回复超时" : "连接不上模型",
            hint + " 此处为模拟提示，点击重试只切回正常思考。 ");
        ToolTip = hint;
        RefreshPlacement();
        if (!IsVisible) Show();
        UpdateLayout(); RefreshPlacement();
        OwnedWindowLayers.SyncChildren(pet, pet.Topmost);
    }

    private void OnMoved(object sender, EventArgs e) { QueuePlacement(); }
    private void OnSized(object sender, SizeChangedEventArgs e) { QueuePlacement(); }
    private void QueuePlacement()
    {
        if (closed || (placement != null && placement.Status == DispatcherOperationStatus.Pending)) return;
        placement = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RefreshPlacement));
    }
    internal void RefreshPlacement()
    {
        if (closed || positioning) return;
        positioning = true;
        try
        {
            PetChatAnchor place = anchor();
            double width = Math.Min(ThoughtBubbleView.NaturalWidth, Math.Max(150, place.WorkArea.Width - 16));
            if (double.IsNaN(Width) || Math.Abs(Width - width) > 1) Width = width;
            if (Topmost != place.Topmost) Topmost = place.Topmost;
            thought.Measure(new Size(Width, double.PositiveInfinity));
            Point position = ChatPlacement.Position(place, new Size(Width, thought.DesiredSize.Height), ChatBubbleKind.Thinking);
            if (double.IsNaN(Left) || Math.Abs(Left - position.X) > 1) Left = position.X;
            if (double.IsNaN(Top) || Math.Abs(Top - position.Y) > 1) Top = position.Y;
            thought.PointTail((place.Head.X - position.X) * ThoughtBubbleView.NaturalWidth / Width);
        }
        finally { positioning = false; }
    }
}
