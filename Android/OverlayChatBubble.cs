using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Runtime;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using System.Text.Json.Nodes;

namespace DesktopPetTimer.Mobile;

// The bubble is a separate, small overlay. Until the input is explicitly tapped its window never takes keyboard focus.
internal sealed class OverlayChatBubble : IDisposable
{
    private static readonly Color Ink = Color.ParseColor("#F7EDF5"), Muted = Color.ParseColor("#C2B5C5");
    private readonly Context context;
    private readonly IWindowManager windows;
    private readonly ChatConversation conversation;
    private readonly LinearLayout root;
    private readonly ScrollView replyScroll;
    private readonly TextView reply, status;
    private readonly BubbleInput input;
    private readonly Button send;
    private readonly WindowManagerLayoutParams layout;
    private readonly Action close;
    private readonly InputMethodManager? keyboard;
    private BubbleBounds anchor;
    private JsonArray? shownHistory;
    private bool attached, editing, disposed;

    internal OverlayChatBubble(Context context, IWindowManager windows, PetPose pose, BubbleBounds anchor, Action fullChat, Action close)
    {
        this.context = new ContextThemeWrapper(context, Resource.Style.PetTheme);
        this.windows = windows;
        this.anchor = anchor;
        this.close = close;
        conversation = ChatSessions.For(context, pose);
        keyboard = context.GetSystemService(Context.InputMethodService)?.JavaCast<InputMethodManager>();

        root = new LinearLayout(this.context) { Orientation = Orientation.Vertical, FocusableInTouchMode = true };
        root.SetPadding(Dp(11), Dp(8), Dp(11), Dp(8));
        var background = new GradientDrawable();
        background.SetColor(Color.ParseColor("#30283A"));
        background.SetCornerRadius(Dp(16));
        background.SetStroke(Dp(2), Color.ParseColor(pose.Accent));
        root.Background = background;
        root.ContentDescription = "悬浮聊天气泡";
        root.Touch += (_, e) =>
        {
            if (e.Event?.ActionMasked != MotionEventActions.Outside) return;
            EndEditing();
            e.Handled = true;
        };

        var header = new LinearLayout(this.context) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var title = Text(pose.Character, 16, Ink); title.Typeface = Typeface.DefaultBold;
        header.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        header.AddView(SmallButton("展开", "完整聊天", fullChat), new LinearLayout.LayoutParams(Dp(65), Dp(40)));
        header.AddView(SmallButton("×", "关闭气泡", close), new LinearLayout.LayoutParams(Dp(42), Dp(40)));
        root.AddView(header);

        reply = Text("", 14, Ink);
        reply.SetPadding(Dp(2), Dp(5), Dp(2), Dp(5));
        replyScroll = new ScrollView(this.context) { FillViewport = true };
        replyScroll.AddView(reply);
        root.AddView(replyScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        status = Text("", 12, Muted);
        status.SetMaxLines(3);
        root.AddView(status);

        input = new BubbleInput(this.context, EndEditing)
        {
            Text = conversation.Draft, Hint = "想和她说点什么？", TextSize = 14
        };
        input.SetTextColor(Ink);
        input.SetHintTextColor(Muted);
        input.SetSingleLine(false);
        input.InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine;
        input.SetMaxLines(3);
        input.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(4000) });
        input.TextChanged += (_, _) => conversation.SetDraft(input.Text ?? "");
        input.Touch += (_, e) => { if (e.Event?.ActionMasked == MotionEventActions.Down) BeginEditing(); };
        var compose = new LinearLayout(this.context) { Orientation = Orientation.Horizontal };
        compose.SetGravity(GravityFlags.CenterVertical);
        compose.AddView(input, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        send = SmallButton("发送", "发送聊天消息", () =>
        {
            EndEditing();
            if (conversation.Busy) conversation.Cancel(); else _ = conversation.SendAsync();
        });
        compose.AddView(send, new LinearLayout.LayoutParams(Dp(82), Dp(45)));
        root.AddView(compose);

        layout = new WindowManagerLayoutParams(1, 1, WindowManagerTypes.ApplicationOverlay,
            WindowManagerFlags.NotFocusable | WindowManagerFlags.NotTouchModal | WindowManagerFlags.WatchOutsideTouch, Format.Translucent)
        {
            Gravity = GravityFlags.Top | GravityFlags.Left,
            SoftInputMode = SoftInput.AdjustResize | SoftInput.StateAlwaysHidden
        };
        conversation.Changed += Render;
        Render();
    }

    internal bool Show()
    {
        if (disposed) return false;
        Position();
        try
        {
            windows.AddView(root, layout);
            attached = true;
            root.RequestFocus();
            return true;
        }
        catch (Java.Lang.SecurityException) { return false; }
        catch (WindowManagerBadTokenException) { return false; }
    }

    internal void Follow(BubbleBounds pet)
    {
        anchor = pet;
        if (Position()) UpdateWindow();
    }

    private int Dp(float value) => Preferences.Dp(context, value);

    private TextView Text(string value, float size, Color color)
    {
        var text = new TextView(context) { Text = value, TextSize = size };
        text.SetTextColor(color);
        return text;
    }

    private Button SmallButton(string text, string description, Action clicked)
    {
        var button = new Button(context) { Text = text, ContentDescription = description, TextSize = 13 };
        button.SetAllCaps(false);
        button.SetTextColor(Ink);
        button.SetPadding(Dp(3), 0, Dp(3), 0);
        button.SetMinWidth(0);
        button.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Color.ParseColor("#493949"));
        button.Click += (_, _) => clicked();
        return button;
    }

    private void Render()
    {
        if (disposed) return;
        if (!ReferenceEquals(shownHistory, conversation.History))
        {
            shownHistory = conversation.History;
            var last = shownHistory.LastOrDefault() as JsonObject;
            reply.Text = last is null ? "还没有聊天记录。" : last["assistant"]?.GetValue<string>() ?? "";
            replyScroll.Post(() => replyScroll.FullScroll(FocusSearchDirection.Up));
        }
        if (input.Text != conversation.Draft) input.Text = conversation.Draft;
        input.Enabled = !conversation.Busy;
        status.Text = conversation.Status;
        status.Visibility = conversation.Status.Length == 0 ? ViewStates.Gone : ViewStates.Visible;
        send.Text = conversation.Busy ? "取消生成" : "发送";
        send.ContentDescription = conversation.Busy ? "取消生成" : "发送聊天消息";
    }

    private bool Position()
    {
        var metrics = context.Resources!.DisplayMetrics!;
        var bounds = BubblePlacement.Place(anchor, metrics.WidthPixels, metrics.HeightPixels, Dp(290), Dp(205), Dp(8), editing);
        bool changed = layout.Width != bounds.Width || layout.Height != bounds.Height || layout.X != bounds.X || layout.Y != bounds.Y;
        layout.Width = bounds.Width; layout.Height = bounds.Height; layout.X = bounds.X; layout.Y = bounds.Y;
        return changed;
    }

    private void UpdateWindow()
    {
        if (!attached || disposed) return;
        try { windows.UpdateViewLayout(root, layout); }
        catch (Java.Lang.SecurityException) { close(); }
        catch (WindowManagerBadTokenException) { close(); }
        catch (Java.Lang.IllegalArgumentException) { close(); }
    }

    private void BeginEditing()
    {
        if (disposed || !attached || editing || conversation.Busy) return;
        editing = true;
        layout.Flags &= ~WindowManagerFlags.NotFocusable;
        Position(); UpdateWindow();
        if (disposed) return;
        input.RequestFocus();
        input.PostDelayed(() => { if (attached && editing && !disposed) keyboard?.ShowSoftInput(input, ShowFlags.Implicit); }, 100);
    }

    private void EndEditing()
    {
        if (!editing) return;
        editing = false;
        if (input.WindowToken is { } token) keyboard?.HideSoftInputFromWindow(token, HideSoftInputFlags.None);
        input.ClearFocus();
        root.RequestFocus();
        layout.Flags |= WindowManagerFlags.NotFocusable;
        Position(); UpdateWindow();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        conversation.Changed -= Render;
        if (editing && input.WindowToken is { } token) keyboard?.HideSoftInputFromWindow(token, HideSoftInputFlags.None);
        if (attached)
        {
            try { windows.RemoveView(root); }
            catch (Java.Lang.IllegalArgumentException) { }
            attached = false;
        }
        root.Dispose();
        layout.Dispose();
    }

    private sealed class BubbleInput(Context context, Action back) : EditText(context)
    {
        public override bool OnKeyPreIme(Keycode keyCode, KeyEvent? e)
        {
            if (keyCode == Keycode.Back && e?.Action == KeyEventActions.Up) back();
            return base.OnKeyPreIme(keyCode, e);
        }
    }
}
