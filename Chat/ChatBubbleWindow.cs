using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

internal sealed class ChatBubbleWindow : Window
{
    private readonly ChatSession session;
    private readonly Func<PetChatAnchor> anchor;
    private readonly Action dismiss, settings, expand;
    private readonly StackPanel content;
    private readonly TextBlock title;
    private readonly Border normalSurface;
    private readonly ThoughtBubbleView thought;
    private readonly DispatcherTimer animation = new DispatcherTimer();
    private readonly DispatcherTimer draftSave = new DispatcherTimer();
    private readonly Stopwatch clock = new Stopwatch();
    private TextBox input, reply;
    private double remaining, previousTick;
    private int thoughtRequest = -1;
    private bool pinned;
    private bool positioning, closed;
    private DispatcherOperation placement;
    internal ChatBubbleKind Kind { get; private set; }

    internal ChatBubbleWindow(Window owner, ChatSession session, Func<PetChatAnchor> anchor, Action dismiss, Action settings, Action expand)
    {
        this.session = session;
        this.anchor = anchor;
        this.dismiss = dismiss;
        this.settings = settings;
        this.expand = expand;
        Owner = owner;
        Title = ChatSettings.CharacterName + " · 气泡聊天";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        SizeToContent = SizeToContent.Height;
        ChatUi.Resources(this, true);
        var layout = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var close = ChatUi.Button("×", dismiss);
        close.Margin = new Thickness(3, 0, 0, 0);
        close.ToolTip = "收起气泡，保留聊天记录";
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        var configure = ChatUi.Button("设置", settings);
        DockPanel.SetDock(configure, Dock.Right);
        header.Children.Add(configure);
        title = new TextBlock { Text = ChatSettings.CharacterName, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(title);
        layout.Children.Add(header);
        content = new StackPanel();
        layout.Children.Add(content);
        normalSurface = new Border
        {
            Child = layout, Background = new SolidColorBrush(Color.FromRgb(28, 20, 30)),
            BorderBrush = (Brush)FindResource("Accent"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20, 20, 20, 5), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(8),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.4 }
        };
        thought = new ThoughtBubbleView(session.Stop, settings, dismiss) { Visibility = Visibility.Collapsed };
        var surfaces = new Grid();
        surfaces.Children.Add(normalSurface); surfaces.Children.Add(thought); Content = surfaces;
        animation.Interval = TimeSpan.FromMilliseconds(250);
        animation.Tick += OnTick;
        draftSave.Interval = TimeSpan.FromMilliseconds(600);
        draftSave.Tick += delegate { draftSave.Stop(); session.SaveDraft(); };
        SizeChanged += delegate
        {
            if (placement == null || placement.Status != DispatcherOperationStatus.Pending)
                placement = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Reposition));
        };
        PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { dismiss(); e.Handled = true; }
        };
        Closed += delegate
        {
            closed = true;
            if (placement != null && placement.Status == DispatcherOperationStatus.Pending) placement.Abort();
            animation.Stop(); draftSave.Stop(); session.SaveDraft();
        };
    }

    internal void Display(ChatBubbleKind kind, bool focus)
    {
        Kind = kind;
        normalSurface.Visibility = kind == ChatBubbleKind.Thinking ? Visibility.Collapsed : Visibility.Visible;
        thought.Visibility = kind == ChatBubbleKind.Thinking ? Visibility.Visible : Visibility.Collapsed;
        if (kind == ChatBubbleKind.Thinking && thoughtRequest != session.RequestVersion)
        {
            thought.BeginThought();
            thoughtRequest = session.RequestVersion;
        }
        content.Children.Clear();
        input = reply = null;
        remaining = session.Settings.AutoHideSeconds;
        pinned = false;
        title.Text = kind == ChatBubbleKind.Input ? "和" + ChatSettings.CharacterName + "说句话" : kind == ChatBubbleKind.Error ? "这次没能回复" : ChatSettings.CharacterName + "说";
        if (kind == ChatBubbleKind.Input)
        {
            input = ChatUi.Input(session.Draft, true, 82);
            System.Windows.Automation.AutomationProperties.SetName(input, "聊天输入");
            input.TextChanged += delegate(object sender, TextChangedEventArgs e)
            { session.Draft = ((TextBox)sender).Text; draftSave.Stop(); draftSave.Start(); };
            input.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                { e.Handled = true; Send(); }
            };
            content.Children.Add(input);
            content.Children.Add(ChatUi.Hint(session.State == ChatState.Cancelled ? "已停止。可以修改后再发送。" : "Enter 发送 · Shift+Enter 换行"));
            var actions = new WrapPanel();
            actions.Children.Add(ChatUi.Button("发送", Send, true));
            actions.Children.Add(ChatUi.Button("聊天记录", expand));
            content.Children.Add(actions);
        }
        else if (kind == ChatBubbleKind.Thinking)
        {
            // The cloud has its own compact controls and thought caption.
        }
        else if (kind == ChatBubbleKind.Error)
        {
            var error = ChatUi.Hint(session.Error);
            error.SetResourceReference(TextBlock.ForegroundProperty, "Error");
            content.Children.Add(error);
            var actions = new WrapPanel();
            actions.Children.Add(ChatUi.Button("重试", async delegate { await session.SendAsync(session.LastInput); }, true));
            actions.Children.Add(ChatUi.Button("修改输入", delegate { Display(ChatBubbleKind.Input, true); }));
            content.Children.Add(actions);
        }
        else
        {
            reply = ChatUi.ReplyText(session.Reply, 230);
            content.Children.Add(reply);
            var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            actions.Children.Add(ChatUi.Button("继续聊", delegate { Display(ChatBubbleKind.Input, true); }, true));
            actions.Children.Add(ChatUi.Button("复制", delegate { ChatUi.Copy(session.Reply); }));
            actions.Children.Add(ChatUi.Button("展开", expand));
            var pin = ChatUi.Button("常驻", delegate { });
            pin.Click += delegate { pinned = !pinned; pin.Content = pinned ? "取消常驻" : "常驻"; };
            actions.Children.Add(pin);
            content.Children.Add(actions);
        }
        if (!string.IsNullOrEmpty(session.Notice)) content.Children.Add(ChatUi.Hint(session.Notice));
        Reposition();
        if (!IsVisible) Show();
        UpdateLayout();
        Reposition();
        clock.Restart();
        previousTick = 0;
        if (kind == ChatBubbleKind.Thinking || (kind == ChatBubbleKind.Reply && session.Settings.AutoHideSeconds > 0)) animation.Start();
        else animation.Stop();
        if (focus && input != null)
        {
            Activate();
            input.Focus();
            input.CaretIndex = input.Text.Length;
        }
    }

    private async void Send()
    {
        if (input != null) await session.SendAsync(input.Text);
    }

    private void OnTick(object sender, EventArgs e)
    {
        if (!IsVisible) return;
        double now = clock.Elapsed.TotalSeconds;
        double elapsed = now - previousTick;
        previousTick = now;
        if (Kind == ChatBubbleKind.Thinking) thought.Tick();
        if (Kind != ChatBubbleKind.Reply || session.Settings.AutoHideSeconds == 0 || pinned || IsMouseOver ||
            (reply != null && reply.SelectionLength > 0)) return;
        remaining -= elapsed;
        if (remaining <= 0) dismiss();
    }

    internal void Conceal()
    {
        draftSave.Stop();
        session.SaveDraft();
        animation.Stop();
        Hide();
    }

    internal void Reposition()
    {
        if (positioning || closed) return;
        positioning = true;
        try
        {
        PetChatAnchor place = anchor();
        double width = Math.Min(Kind == ChatBubbleKind.Thinking ? ThoughtBubbleView.NaturalWidth : 350, Math.Max(150, place.WorkArea.Width - 16));
        // WPF can round native window dimensions by a fraction of a DIP. Do not feed that rounding back into layout.
        if (double.IsNaN(Width) || Math.Abs(Width - width) > 1) Width = width;
        MaxHeight = Math.Max(100, place.WorkArea.Height - 16);
        if (Topmost != place.Topmost) Topmost = place.Topmost;
        // Measure the NEW content, not the previous input/reply window's height.
        // This prevents a first-frame jump or overlap when switching to thinking.
        var surface = (FrameworkElement)Content;
        surface.Measure(new Size(Width, double.PositiveInfinity));
        double height = Math.Min(MaxHeight, surface.DesiredSize.Height);
        Point position = ChatPlacement.Position(place, new Size(Width, height), Kind);
        if (double.IsNaN(Left) || Math.Abs(Left - position.X) > 1) Left = position.X;
        if (double.IsNaN(Top) || Math.Abs(Top - position.Y) > 1) Top = position.Y;
        if (Kind == ChatBubbleKind.Thinking) thought.PointTail((place.Head.X - position.X) * ThoughtBubbleView.NaturalWidth / Width);
        }
        finally { positioning = false; }
    }
}
