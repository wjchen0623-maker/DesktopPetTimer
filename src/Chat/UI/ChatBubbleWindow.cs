using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
    private readonly Action dismiss, settings, expand, openRoom;
    private readonly StackPanel content;
    private readonly TextBlock title, conversationTitle;
    private readonly Image portrait;
    private readonly ChatRoleSidebar sidebar;
    private readonly Border normalSurface;
    private readonly ThoughtBubbleView thought;
    private readonly DispatcherTimer animation = new DispatcherTimer();
    private readonly DispatcherTimer draftSave = new DispatcherTimer();
    private readonly Stopwatch clock = new Stopwatch();
    private TextBox input, reply;
    private double remaining, previousTick;
    private int thoughtRequest = -1;
    private bool pinned;
    private Action expireOpening;
    private bool positioning, closed, activatingOpening;
    private DispatcherOperation placement;
    internal ChatBubbleKind Kind { get; private set; }

    internal ChatBubbleWindow(Window owner, ChatSession session, Func<PetChatAnchor> anchor, Action dismiss, Action settings, Action expand, Action openRoom = null,
        IList<ChatCharacter> characters = null, Action<string> selectCharacter = null)
    {
        this.session = session;
        this.anchor = anchor;
        this.dismiss = dismiss;
        this.settings = settings;
        this.expand = expand;
        this.openRoom = openRoom;
        Owner = owner;
        OwnedWindowLayers.FollowOwner(this, delegate { return Kind != ChatBubbleKind.Input && !IsActive && !activatingOpening; });
        PreviewMouseDown += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) TryActivateOpening();
        };
        Title = session.Character.Name + " · 气泡聊天";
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
        portrait = DialogTheme.Portrait(28);
        header.Children.Add(portrait);
        var configure = ChatUi.Button("设置", settings);
        DockPanel.SetDock(configure, Dock.Right);
        header.Children.Add(configure);
        title = new TextBlock { Text = session.Character.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        conversationTitle = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 6, 0) };
        conversationTitle.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var heading = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (characters != null && characters.Count > 1 && selectCharacter != null)
        {
            var avatar = new Button { Style = (Style)FindResource("RoleAvatarButton") };
            avatar.Click += delegate { ToggleSidebar(); };
            header.Children.Add(avatar);
            sidebar = new ChatRoleSidebar(avatar, characters, session.Character.Id, session.SidebarOrder, delegate(ChatCharacter choice)
            {
                ToggleSidebar();
                if (choice.Id == session.Character.Id) return;
                try
                {
                    session.SaveBeforeSwitch();
                    selectCharacter(choice.Id);
                }
                catch (Exception error)
                {
                    if (!(error is ChatException || error is IOException || error is UnauthorizedAccessException)) throw;
                    DialogTheme.Message(closed ? owner : this, "切换角色", error is ChatException ? error.Message :
                        "聊天数据无法读写，请检查本地目录和磁盘空间。");
                }
            });
        }
        heading.Children.Add(title);
        heading.Children.Add(conversationTitle);
        header.Children.Add(heading);
        layout.Children.Add(header);
        content = new StackPanel();
        layout.Children.Add(content);
        normalSurface = new Border
        {
            Child = layout, Background = CharacterTheme.Current.Brush("BubbleFill"),
            BorderBrush = (Brush)FindResource("Accent"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20, 20, 20, 5), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(8),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.4 }
        };
        thought = new ThoughtBubbleView(async delegate { await session.RetryAsync(); }, dismiss) { Visibility = Visibility.Collapsed };
        var surfaces = new Grid();
        var chat = new DockPanel();
        if (sidebar != null) chat.Children.Add(sidebar);
        chat.Children.Add(normalSurface);
        surfaces.Children.Add(chat); surfaces.Children.Add(thought); Content = surfaces;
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
            if (e.Key != Key.Escape) return;
            if (SidebarOpen && sidebar.CancelDrag()) { e.Handled = true; return; }
            if (SidebarOpen) ToggleSidebar();
            else dismiss();
            e.Handled = true;
        };
        Closed += delegate
        {
            closed = true;
            if (placement != null && placement.Status == DispatcherOperationStatus.Pending) placement.Abort();
            animation.Stop(); draftSave.Stop(); session.SaveDraft();
        };
    }

    internal bool TryActivateOpening()
    {
        if (Kind != ChatBubbleKind.Opening || !IsVisible || !IsEnabled) return false;
        // Native activation can request a Z-order change before WPF sets IsActive.
        // Release the passive placement constraint only for this explicit gesture.
        activatingOpening = true;
        try { OwnedWindowLayers.BringForward(this); }
        finally { activatingOpening = false; }
        return true;
    }

    private bool SidebarOpen { get { return sidebar != null && sidebar.Open; } }

    private void ToggleSidebar()
    {
        bool open = !SidebarOpen;
        if (open) sidebar.RefreshOrder();
        sidebar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Reposition();
        if (open) sidebar.Roles.ScrollIntoView(sidebar.Roles.SelectedItem);
        else if (input != null) input.Focus();
    }

    internal Action FollowReminder;
    private void AddReminderAction(Panel actions)
    {
        if (FollowReminder != null) actions.Children.Add(ChatUi.Button("日程跟进",FollowReminder));
    }

    internal void Display(ChatBubbleKind kind, bool focus)
    {
        Render(kind, focus, null, null);
    }

    internal void DisplayOpening(string text, Action accept, ChatTopicReference material = null, Action rejectTopic = null, Action expire = null, Action rejectDirection = null)
    {
        expireOpening = expire;
        Render(ChatBubbleKind.Opening, false, text, accept, material, rejectTopic, rejectDirection);
    }

    private void Render(ChatBubbleKind kind, bool focus, string opening, Action acceptOpening, ChatTopicReference material = null, Action rejectTopic = null, Action rejectDirection = null)
    {
        if (SidebarOpen) sidebar.Visibility = Visibility.Collapsed;
        Kind = kind;
        bool streaming = kind == ChatBubbleKind.Thinking && !string.IsNullOrWhiteSpace(session.StreamingReply);
        bool cloud = !streaming && (kind == ChatBubbleKind.Thinking || kind == ChatBubbleKind.Error);
        normalSurface.Visibility = cloud ? Visibility.Collapsed : Visibility.Visible;
        thought.Visibility = cloud ? Visibility.Visible : Visibility.Collapsed;
        if (kind == ChatBubbleKind.Thinking && thoughtRequest != session.RequestVersion)
        {
            thought.BeginThought();
            thoughtRequest = session.RequestVersion;
        }
        if (kind == ChatBubbleKind.Thinking) thought.Tick(session.WaitElapsed.TotalSeconds);
        if (kind == ChatBubbleKind.Error) thought.ShowFailure(session.ErrorSummary, session.Error);
        content.Children.Clear();
        input = reply = null;
        remaining = kind == ChatBubbleKind.Opening ? 30 : session.Settings.AutoHideSeconds;
        pinned = false;
        title.Text = kind == ChatBubbleKind.Input ? "和" + session.Character.Name + "说句话" : kind == ChatBubbleKind.Error ? "这次没能回复" : session.Character.Name + "说";
        if (kind == ChatBubbleKind.Opening) title.Text = session.Character.Name + "想聊两句";
        if (sidebar != null)
        {
            bool canSwitch = kind == ChatBubbleKind.Input || kind == ChatBubbleKind.Reply;
            sidebar.Trigger.Visibility = canSwitch ? Visibility.Visible : Visibility.Collapsed;
            portrait.Visibility = canSwitch ? Visibility.Collapsed : Visibility.Visible;
        }
        conversationTitle.Text = session.CurrentConversation.Title;
        conversationTitle.ToolTip = conversationTitle.Text;
        if (kind == ChatBubbleKind.Input)
        {
            if (session.History.Count > 0)
            {
                content.Children.Add(ChatUi.Hint(session.Character.Name + "上次说"));
                var last = session.History[session.History.Count - 1];
                AddReply(last.Assistant, 150, last.AssistantStickerId);
                if (last.TopicMaterial != null) content.Children.Add(ChatUi.TopicAttribution(last.TopicMaterial));
                if (reply != null) reply.Margin = new Thickness(0, 0, 0, 10);
            }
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
            content.Children.Add(new ChatStickerPicker(session, false));
            content.Children.Add(ChatUi.Hint(session.State == ChatState.Cancelled ? "已停止。可以修改后再发送。" : "Enter 发送 · Shift+Enter 换行"));
            var actions = new WrapPanel();
            actions.Children.Add(ChatUi.Button("发送", Send, true));
            AddReminderAction(actions);
            actions.Children.Add(ChatUi.Button("对话列表", expand));
            if (openRoom != null) actions.Children.Add(ChatUi.Button("角色小屋", openRoom));
            content.Children.Add(actions);
        }
        else if (streaming)
        {
            AddReply(session.StreamingReply, 230);
            content.Children.Add(ChatUi.Hint("正在回复…"));
        }
        else if (cloud)
        {
            // Thinking and failure share the cloud. Details are available on
            // hover; only a failed request exposes the retry button.
        }
        else if (kind == ChatBubbleKind.Opening)
        {
            AddReply(opening, 140);
            if (material != null) content.Children.Add(ChatUi.TopicAttribution(material));
            var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var accept = ChatUi.Button("聊两句", acceptOpening, true);
            accept.ToolTip = "接受后写入「" + session.CurrentConversation.Title + "」" +
                (FollowReminder == null ? "" : "。日程问候只在本地回看，想继续聊可用「日程跟进」加入草稿。");
            actions.Children.Add(accept);
            AddReminderAction(actions);
            actions.Children.Add(ChatUi.Button("稍后", dismiss));
            if (rejectTopic != null) actions.Children.Add(ChatUi.Button("少聊此类", rejectTopic));
            if (rejectDirection != null)
            {
                var direction = ChatUi.Button("少用此问法", rejectDirection);
                direction.ToolTip = "下次换一种提问角度；本次收起，不会立即消耗额外模型额度。";
                actions.Children.Add(direction);
            }
            content.Children.Add(actions);
        }
        else
        {
            AddReply(session.Reply, 230, session.ReplyStickerId);
            if (session.History.Count > 0 && session.History[session.History.Count - 1].TopicMaterial != null)
                content.Children.Add(ChatUi.TopicAttribution(session.History[session.History.Count - 1].TopicMaterial));
            var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            actions.Children.Add(ChatUi.Button("继续聊", delegate { Display(ChatBubbleKind.Input, true); }, true));
            if (!string.IsNullOrEmpty(session.Reply)) actions.Children.Add(ChatUi.Button("复制", delegate { ChatUi.Copy(session.Reply); }));
            actions.Children.Add(ChatUi.Button("展开", expand));
            AddReminderAction(actions);
            if (openRoom != null) actions.Children.Add(ChatUi.Button("角色小屋", openRoom));
            if (session.Settings.AutoHideSeconds > 0)
            {
                var pin = ChatUi.Button("本条常驻", delegate { });
                pin.Click += delegate { pinned = !pinned; pin.Content = pinned ? "取消常驻" : "本条常驻"; };
                actions.Children.Add(pin);
            }
            content.Children.Add(actions);
        }
        if ((kind == ChatBubbleKind.Input || kind == ChatBubbleKind.Reply) && session.PendingMemoryCount > 0)
            content.Children.Add(ChatUi.Hint("有 " + session.PendingMemoryCount + " 条待确认记忆，可在完整聊天的「共享记忆」中查看。"));
        if ((kind == ChatBubbleKind.Input || kind == ChatBubbleKind.Reply) && session.PendingProfileRevisionCount > 0)
            content.Children.Add(ChatUi.Hint("有 " + session.PendingProfileRevisionCount + " 条画像更正待确认，可在完整聊天的「会话设置」中核对。"));
        if (!string.IsNullOrEmpty(session.Notice)) content.Children.Add(ChatUi.Hint(session.Notice));
        Reposition();
        if (!IsVisible) Show();
        UpdateLayout();
        Reposition();
        clock.Restart();
        previousTick = 0;
        if (kind == ChatBubbleKind.Thinking || kind == ChatBubbleKind.Opening ||
            (kind == ChatBubbleKind.Reply && session.Settings.AutoHideSeconds > 0)) animation.Start();
        else animation.Stop();
        if (focus && input != null)
        {
            Activate();
            input.Focus();
            input.CaretIndex = input.Text.Length;
        }
    }

    private void AddReply(string text, double maxHeight, string stickerId = null)
    {
        if (!string.IsNullOrEmpty(text))
        {
            reply = ChatUi.ReplyText(text, maxHeight);
            System.Windows.Automation.AutomationProperties.SetName(reply, session.Character.Name + "的回复");
            content.Children.Add(reply);
        }
        if (!string.IsNullOrEmpty(stickerId)) content.Children.Add(ChatUi.Sticker(session.Stickers, stickerId, 82));
    }

    private async void Send()
    {
        if (input != null) await session.SendAsync(input.Text, session.DraftStickerId);
    }

    private void OnTick(object sender, EventArgs e)
    {
        if (!IsVisible) return;
        double now = clock.Elapsed.TotalSeconds;
        double elapsed = now - previousTick;
        previousTick = now;
        if (Kind == ChatBubbleKind.Thinking) thought.Tick(session.WaitElapsed.TotalSeconds);
        bool timed = Kind == ChatBubbleKind.Opening || (Kind == ChatBubbleKind.Reply && session.Settings.AutoHideSeconds > 0);
        if (!timed || !IsEnabled || pinned || SidebarOpen || IsMouseOver ||
            (reply != null && reply.SelectionLength > 0)) return;
        remaining -= elapsed;
        if (remaining <= 0)
        {
            if (Kind == ChatBubbleKind.Opening && expireOpening != null) expireOpening();
            else dismiss();
        }
    }

    internal void Conceal()
    {
        draftSave.Stop();
        if (Kind != ChatBubbleKind.Opening) session.SaveDraft();
        animation.Stop();
        if (SidebarOpen) sidebar.Visibility = Visibility.Collapsed;
        Hide();
    }

    internal void Reposition()
    {
        if (positioning || closed) return;
        positioning = true;
        try
        {
            PetChatAnchor place = anchor();
            bool cloud = thought.Visibility == Visibility.Visible;
            double available = Math.Max(150, place.WorkArea.Width - 16);
            double panel = Math.Min(ChatRoleSidebar.PreferredWidth, Math.Max(96, available - 350));
            double extra = SidebarOpen ? panel : 0;
            double width = Math.Min(cloud ? ThoughtBubbleView.NaturalWidth : 350, available - extra);
            double total = width + extra;
            MaxHeight = Math.Max(100, place.WorkArea.Height - 16);
            if (Topmost != place.Topmost) Topmost = place.Topmost;
            // The message determines the height. A long roster scrolls independently.
            FrameworkElement surface = cloud ? (FrameworkElement)thought : normalSurface;
            surface.Measure(new Size(width, double.PositiveInfinity));
            double height = Math.Min(MaxHeight, SidebarOpen ? Math.Max(180, surface.DesiredSize.Height) : surface.DesiredSize.Height);
            Point position = ChatPlacement.Position(place, new Size(width, height), Kind);
            if (sidebar != null && (Kind == ChatBubbleKind.Input || SidebarOpen))
            {
                // Keep the chat adjacent to the pet. Use the other side if only it fits both panels.
                double rightSpace = place.WorkArea.Right - place.Body.Right - 16;
                double leftSpace = place.Body.Left - place.WorkArea.Left - 16;
                bool left = rightSpace < width + panel && leftSpace > rightSpace;
                sidebar.Position(left, panel, height);
                // Prefer a stable chat position when the expanded layout fits on one side.
                if (SidebarOpen || leftSpace >= width + panel || rightSpace >= width + panel)
                {
                    double x = left ? place.Body.Left - total - 8 : place.Body.Right + 8;
                    position.X = Math.Max(place.WorkArea.Left + 8, Math.Min(x, place.WorkArea.Right - total - 8));
                }
            }
            if (double.IsNaN(Width) || Math.Abs(Width - total) > 1) Width = total;
            if (double.IsNaN(Left) || Math.Abs(Left - position.X) > 1) Left = position.X;
            if (double.IsNaN(Top) || Math.Abs(Top - position.Y) > 1) Top = position.Y;
            if (cloud) thought.PointTail((place.Head.X - position.X) * ThoughtBubbleView.NaturalWidth / Width);
        }
        finally { positioning = false; }
    }
}
