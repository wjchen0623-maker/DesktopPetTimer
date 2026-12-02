using System;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal sealed partial class PetWindow : Window
{
    /// <summary>计时器数字（倒计时显示）的字体定义；输入框需要与它保持一致。</summary>
    internal static readonly FontFamily TimerFontFamily = new FontFamily("Consolas");
    internal static readonly Brush TimerForeground = Brushes.Aquamarine;
    internal const double TimerFontSize = 14.5;
    internal const int SingleClickDelayMilliseconds = 180;
    private readonly DispatcherTimer refresh = new DispatcherTimer();
    private readonly DispatcherTimer singleClick = new DispatcherTimer();
    private readonly PetClickGesture clickGesture = new PetClickGesture();
    private readonly DispatcherTimer previewTimer = new DispatcherTimer();
    private readonly TextBlock digits;
    private readonly Border flash;
    private readonly DropShadowEffect glow;
    private readonly Image sprite;
    private readonly Image glowSprite;
    private readonly PetCrossFadeEffect transition = new PetCrossFadeEffect();
    private readonly Grid screen;
    private readonly Canvas art;
    private readonly TranslateTransform motion = new TranslateTransform();
    private readonly Forms.NotifyIcon tray;
    private readonly System.Drawing.Icon appIcon;
    private readonly MenuItem topItem;
    private readonly MenuItem bottomItem;
    private readonly Forms.ToolStripMenuItem trayTop;
    private readonly Forms.ToolStripMenuItem trayBottom;
    private readonly string preferencesPath;
    private readonly PetCharacterLibrary characters;
    private DateTimeOffset? deadline;
    private TimeSpan lastDuration = TimeSpan.Zero;
    private TimeSpan defaultDuration = TimeSpan.Zero;
    private Point? pressPoint;
    private bool chatPress;
    private bool alertPress;
    private bool alwaysOnTop = true;
    private bool playSound = true;
    private int scalePercent = 100;
    private bool wheelScalingEnabled;
    private int wheelRemainder;
    private double ScaleFactor { get { return scalePercent / 100.0; } }
    private Point? scaleAnchor;
    private Point lastScalePosition;
    private bool alerting;
    private bool previewing;
    private AlertEffect alertEffect = AlertEffect.Glow;
    private AlertEffectsWindow effectsWindow;
    private TimerDialog settingsDialog;
    private AppearanceDialog appearanceDialog;
    private PetAppearance appearance = PetAppearance.All[0];
    private HwndSource source;
    private ChatController chat;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        public IntPtr Window, InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X, Y;
        public ScreenPoint(int x, int y) { X = x; Y = y; }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(ScreenPoint point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [STAThread]
    private static void Main(string[] args)
    {
        var app = new Application();
        var pet = new PetWindow();
        DateTimeOffset resumeUntil;
        if (args.Length == 2 && args[0] == "--resume-until" &&
            DateTimeOffset.TryParse(args[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out resumeUntil) &&
            (resumeUntil - DateTimeOffset.UtcNow).TotalSeconds <= 359999)
        {
            pet.Loaded += delegate
            {
                pet.deadline = resumeUntil;
                TimeSpan remaining = resumeUntil - DateTimeOffset.UtcNow;
                if (remaining > TimeSpan.Zero) pet.lastDuration = remaining;
                pet.UpdateCountdown();
                if (pet.deadline.HasValue) pet.refresh.Start();
            };
        }
        app.Run(pet);
    }

    internal PetWindow() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DesktopPetTimer", "preferences.txt")) { }

    internal PetWindow(string preferencesPath)
    {
        this.preferencesPath = preferencesPath;
        characters = new PetCharacterLibrary(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(preferencesPath)),"Characters"));
        LoadPreferences();
        Title = "甜梦计时";
        using (Stream stream = AppResources.Open("AppIcon.ico"))
        using (var loadedIcon = new System.Drawing.Icon(stream, 32, 32))
            appIcon = (System.Drawing.Icon)loadedIcon.Clone();
        Icon = AppResources.Image("AppIcon.ico");
        Width = PetScale.BaseWidth * ScaleFactor;
        Height = PetScale.BaseHeight * ScaleFactor;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = alwaysOnTop;
        ShowActivated = false;
        ShowInTaskbar = false;
        Left = SystemParameters.WorkArea.Right - Width - 16;
        Top = SystemParameters.WorkArea.Bottom - Height - 16;
        UseLayoutRounding = true;

        art = new Canvas { Width = PetScale.BaseWidth, Height = PetScale.BaseHeight, RenderTransform = motion };
        sprite = new Image { Stretch = Stretch.Fill };
        glow = new DropShadowEffect { Color = Colors.HotPink, ShadowDepth = 0, BlurRadius = 18, Opacity = 0 };
        glowSprite = new Image { Stretch = Stretch.Fill, Effect = glow, IsHitTestVisible = false, Visibility = Visibility.Hidden };
        RenderOptions.SetBitmapScalingMode(glowSprite, BitmapScalingMode.HighQuality);
        art.Children.Add(glowSprite);
        sprite.Effect = transition;
        RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.HighQuality);
        art.Children.Add(sprite);

        screen = new Grid { IsHitTestVisible = false };
        art.Children.Add(screen);
        flash = new Border { CornerRadius = new CornerRadius(4), Background = Brushes.DarkCyan, Opacity = 0 };
        screen.Children.Add(flash);
        digits = new TextBlock
        {
            Text = "00:00:00",
            FontFamily = TimerFontFamily,
            FontWeight = FontWeights.Bold,
            FontSize = TimerFontSize,
            Foreground = TimerForeground,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        screen.Children.Add(digits);
        appearance.Arrange(sprite, screen, digits, 280, 420, 10);
        ApplyMotion();
        // Keep artwork, digits, glow and expression motion in one coordinate system.
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = art, ClipToBounds = true };
        sprite.RenderTransform = screen.RenderTransform = entryShift;

        sprite.Cursor = Cursors.Hand;
        sprite.MouseLeftButtonDown += BeginPress;
        sprite.MouseMove += MovePet;
        sprite.MouseLeftButtonUp += EndPress;
        sprite.LostMouseCapture += delegate
        {
            if (pressPoint.HasValue) CancelClickGesture();
            pressPoint = null;
            alertPress = false;
        };
        sprite.MouseLeave += delegate { wheelRemainder = 0; };

        var menu = new ContextMenu();
        PetMenuTheme.Apply(menu);
        menu.Opened += delegate { CancelClickGesture(); CancelIdleAnimation(); };
        var setup = new MenuItem { Header = "设置计时", InputGestureText = "单击" };
        setup.Click += delegate { OpenSettings(); };
        var talk = new MenuItem { Header = "对话…", InputGestureText = "双击" };
        talk.Click += delegate { OpenChat(false); };
        var chatSetup = new MenuItem { Header = "聊天设置…" };
        chatSetup.Click += delegate { OpenChat(true); };
        var gallery = new MenuItem { Header = "形象与表情…" };
        gallery.Click += delegate { OpenAppearance(); };
        var reminders = new MenuItem { Header = "日程提醒…" };
        reminders.Click += delegate { OpenReminders(); };
        actionsItem = new MenuItem { Header = "动作预览", ToolTip = "只显示适配当前立绘的动作" };
        idleItem = new MenuItem { Header = "空闲时随机动作", IsCheckable = true };
        idleItem.Click += delegate { SetIdleAnimationEnabled(idleItem.IsChecked); };
        topItem = new MenuItem { Header = "始终置顶", IsCheckable = true };
        bottomItem = new MenuItem { Header = "保持底层", IsCheckable = true };
        topItem.Click += delegate { SetLayer(true); };
        bottomItem.Click += delegate { SetLayer(false); };
        var acknowledge = new MenuItem { Header = "确认到时提醒" };
        acknowledge.Click += delegate { StopAlert(); };
        var exit = new MenuItem { Header = "退出" };
        exit.Click += delegate { Close(); };
        menu.Items.Add(setup);
        menu.Items.Add(talk);
        menu.Items.Add(chatSetup);
        menu.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        menu.Items.Add(gallery);
        menu.Items.Add(reminders);
        menu.Items.Add(actionsItem);
        entryItem = new MenuItem { Header = "预览角色入场" };
        entryItem.Click += delegate { QueueEntrance(); };
        menu.Items.Add(entryItem);
        menu.Items.Add(idleItem);
        menu.Items.Add(topItem);
        menu.Items.Add(bottomItem);
        menu.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        menu.Items.Add(acknowledge);
        menu.Items.Add(exit);
        sprite.ContextMenu = menu;

        var trayMenu = new Forms.ContextMenuStrip();
        PetMenuTheme.Apply(trayMenu);
        trayMenu.Opening += delegate { CancelClickGesture(); CancelIdleAnimation(); };
        trayMenu.Items.Add("设置计时", null, delegate { OpenSettings(); });
        trayMenu.Items.Add("对话…", null, delegate { OpenChat(false); });
        trayMenu.Items.Add("聊天设置…", null, delegate { OpenChat(true); });
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("形象与表情…", null, delegate { OpenAppearance(); });
        trayMenu.Items.Add("日程提醒…", null, delegate { OpenReminders(); });
        trayActions = new Forms.ToolStripMenuItem("动作预览");
        trayActions.DropDown.Renderer = trayMenu.Renderer;
        trayActions.DropDown.BackColor = trayMenu.BackColor;
        trayActions.DropDown.Font = trayMenu.Font;
        trayIdle = new Forms.ToolStripMenuItem("空闲时随机动作", null, delegate { SetIdleAnimationEnabled(!idleAnimationEnabled); });
        trayMenu.Items.Add(trayActions);
        trayEntry = new Forms.ToolStripMenuItem("预览角色入场",null,delegate { QueueEntrance(); });
        trayMenu.Items.Add(trayEntry);
        trayMenu.Items.Add(trayIdle);
        trayTop = new Forms.ToolStripMenuItem("始终置顶", null, delegate { SetLayer(true); });
        trayBottom = new Forms.ToolStripMenuItem("保持底层", null, delegate { SetLayer(false); });
        trayMenu.Items.Add(trayTop);
        trayMenu.Items.Add(trayBottom);
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("确认到时提醒", null, delegate { StopAlert(); });
        trayMenu.Items.Add("退出", null, delegate { Close(); });
        AddDevelopmentPreviewMenus(menu, trayMenu);
        tray = new Forms.NotifyIcon
        {
            Icon = appIcon,
            Text = "甜梦计时 · 双击设置",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        tray.DoubleClick += delegate { OpenSettings(); };
        tray.BalloonTipClicked += delegate { OpenSettings(); };
        UpdateLayerChecks();
        UpdateIdleChecks();

        SourceInitialized += delegate
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source.AddHook(EnforceLayer);
            source.AddHook(HandleWheelMessage);
        };
        Loaded += delegate { ApplyLayer(true); InitializeIdleAnimation(); };
        Loaded += delegate { RestoreProactiveChat(); };
        Loaded += delegate { InitializeReminders(); };
        StateChanged += delegate { if (WindowState != WindowState.Normal) CancelIdleAnimation(); };
        // Keep single-click settings responsive instead of waiting the full Windows double-click interval.
        singleClick.Interval = TimeSpan.FromMilliseconds(Math.Min(SingleClickDelayMilliseconds, Forms.SystemInformation.DoubleClickTime));
        singleClick.Tick += delegate { singleClick.Stop(); OpenSettings(true); };
        refresh.Interval = TimeSpan.FromMilliseconds(100);
        refresh.Tick += delegate { UpdateCountdown(); };
        previewTimer.Interval = TimeSpan.FromSeconds(5);
        previewTimer.Tick += delegate { StopAlert(); };
        Closed += delegate
        {
            CancelClickGesture();
            refresh.Stop();
            previewTimer.Stop();
            CloseReminders();
            if (idleAnimator != null) idleAnimator.Dispose();
            CloseThoughtPreview();
            StopVisuals();
            if (chat != null) chat.Dispose();
            if (source != null)
            {
                source.RemoveHook(EnforceLayer);
                source.RemoveHook(HandleWheelMessage);
            }
            tray.Dispose();
            appIcon.Dispose();
            trayMenu.Dispose();
        };
    }

    private void SetAppearance(PetAppearance selected)
    {
        bool characterChanged = !ReferenceEquals(appearance.Character, selected.Character);
        if (characterChanged && chat != null && chat.BackupBusy) return;
        CancelIdleAnimation();
        selected.Arrange(sprite, screen, digits, 280, 420, 10);
        appearance = selected;
        UpdateIdleChecks();
        ApplyMotion();
        if (alerting || previewing) StartVisuals();
        SavePreferences();
        if (characterChanged) RebindChatAfterAppearance();
        if (chat != null || thoughtPreview != null)
        {
            UpdateLayout();
            if (chat != null) chat.RefreshPlacement();
            if (thoughtPreview != null) thoughtPreview.RefreshPlacement();
        }
    }

    private void ApplyMotion()
    {
        motion.BeginAnimation(TranslateTransform.XProperty, null);
        motion.BeginAnimation(TranslateTransform.YProperty, null);
        if (appearance.IdleMotion == null) return;
        bool happy = appearance.IdleMotion == "bounce";
        bool angry = appearance.IdleMotion == "shake";
        var animation = new DoubleAnimation
        {
            From = happy ? 0 : -1.5,
            To = happy ? -4 : 1.5,
            Duration = TimeSpan.FromSeconds(angry ? 0.14 : 1.1),
            AutoReverse = true,
            RepeatBehavior = angry ? new RepeatBehavior(3) : RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop
        };
        motion.BeginAnimation(happy ? TranslateTransform.YProperty : TranslateTransform.XProperty, animation);
    }

    private void SetScalePercent(int percent)
    {
        int normalized = PetScale.Normalize(percent);
        if (normalized == scalePercent) return;
        // Retain an exact anchor across successive slider steps to avoid cumulative DPI rounding drift.
        bool samePosition = scaleAnchor.HasValue && Math.Abs(Left - lastScalePosition.X) < 1 &&
            Math.Abs(Top - lastScalePosition.Y) < 1;
        double center = samePosition ? scaleAnchor.Value.X : Left + Width / 2;
        double bottom = samePosition ? scaleAnchor.Value.Y : Top + Height;
        scaleAnchor = new Point(center, bottom);
        var display = Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
        var presentation = PresentationSource.FromVisual(this);
        Matrix fromDevice = presentation == null ? Matrix.Identity : presentation.CompositionTarget.TransformFromDevice;
        Point topLeft = fromDevice.Transform(new Point(display.Left, display.Top));
        Point bottomRight = fromDevice.Transform(new Point(display.Right, display.Bottom));
        scalePercent = normalized;
        Width = PetScale.BaseWidth * ScaleFactor;
        Height = PetScale.BaseHeight * ScaleFactor;
        // Anchor the feet and keep the resized window within its current monitor.
        Left = Math.Max(topLeft.X, Math.Min(center - Width / 2, bottomRight.X - Width));
        Top = Math.Max(topLeft.Y, Math.Min(bottom - Height, bottomRight.Y - Height));
        lastScalePosition = new Point(Left, Top);
        SavePreferences();
    }

    private void SetWheelScalingEnabled(bool enabled)
    {
        wheelScalingEnabled = enabled;
        wheelRemainder = 0;
        SavePreferences();
    }

    private IntPtr HandleWheelMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int MouseWheelMessage = 0x020A;
        if (message != MouseWheelMessage || !wheelScalingEnabled || !IsVisible || !IsEnabled) return IntPtr.Zero;
        // Native wheel coordinates also work when Windows routes the wheel to an inactive window.
        // Verify the window under the pointer so a focused but covered pet cannot resize accidentally.
        long coordinates = lParam.ToInt64();
        var point = new ScreenPoint(unchecked((short)(coordinates & 0xffff)), unchecked((short)((coordinates >> 16) & 0xffff)));
        if (WindowFromPoint(point) != window || Mouse.Captured != null)
        {
            wheelRemainder = 0;
            return IntPtr.Zero;
        }
        Point local = PointFromScreen(new Point(point.X, point.Y));
        if (InputHitTest(local) != sprite)
        {
            wheelRemainder = 0;
            return IntPtr.Zero;
        }
        int delta = unchecked((short)((wParam.ToInt64() >> 16) & 0xffff));
        if (delta == 0) return IntPtr.Zero;
        handled = true;
        // High-resolution wheels may deliver fractions of the standard 120-unit detent.
        if (Math.Sign(wheelRemainder) != Math.Sign(delta)) wheelRemainder = 0;
        wheelRemainder += delta;
        int steps = wheelRemainder / 120;
        wheelRemainder %= 120;
        if (steps != 0) SetScalePercent(scalePercent + steps * PetScale.Step);
        return IntPtr.Zero;
    }

}
