using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using Android.Views;
using Android.Content.Res;

namespace DesktopPetTimer.Mobile;

[Service(Name = "com.sweetdream.pettimer.OverlayService", Exported = false)]
public sealed class FloatingPetService : Service
{
    internal const string HideAction = "com.sweetdream.pettimer.HIDE_OVERLAY";
    private const int NotificationId = 30;
    private static FloatingPetService? instance;
    private static bool panelVisible;
    private readonly Handler handler = new(Looper.MainLooper!);
    private IWindowManager? windows;
    private WindowManagerLayoutParams? layout;
    private PetView? pet;
    private OverlayChatBubble? bubble;
    private bool bubbleRequested;
    private bool attached, moving, secondTap;
    private float startX, startY;
    private int startLeft, startTop;
    private long lastTap;
    private Java.Lang.Runnable? tapAction, tick;

    internal static bool Active => instance is not null;

    internal static void SetPanelVisible(bool visible)
    {
        panelVisible = visible;
        if (instance is not null) instance.SyncVisibility();
    }

    internal static void UpdateAppearance() => instance?.ReloadAppearance();

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        instance = this;
        Countdown.CreateChannels(this);
        windows = GetSystemService(WindowService)!.JavaCast<IWindowManager>();
        tapAction = new Java.Lang.Runnable(() => { lastTap = 0; Open("timer"); });
        tick = new Java.Lang.Runnable(Tick);
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == HideAction || !Settings.CanDrawOverlays(this))
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }
        var hide = PendingIntent.GetService(this, 302, new Intent(this, typeof(FloatingPetService)).SetAction(HideAction),
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        var notice = new Notification.Builder(this, "overlay").SetSmallIcon(Android.Resource.Drawable.IcLockIdleAlarm)!
            .SetContentTitle("甜梦桌宠正在悬浮")!.SetContentText("点击打开设置")!.SetOngoing(true)!
            .SetContentIntent(Countdown.OpenPanel(this, 301))!.AddAction(new Notification.Action.Builder(null, "收起桌宠", hide).Build())!.Build();
        try { StartForeground(NotificationId, notice); }
        catch (Java.Lang.SecurityException) { StopSelf(); return StartCommandResult.NotSticky; }
        catch (Java.Lang.IllegalStateException) { StopSelf(); return StartCommandResult.NotSticky; }
        if (pet is null) CreatePet();
        SyncVisibility();
        handler.RemoveCallbacks(tick!);
        handler.Post(tick!);
        return StartCommandResult.NotSticky;
    }

    private void CreatePet()
    {
        pet = new PetView(this);
        pet.Touch += OnPetTouch;
        var prefs = Preferences.Get(this);
        layout = new WindowManagerLayoutParams(1, 1, WindowManagerTypes.ApplicationOverlay,
            WindowManagerFlags.NotFocusable | WindowManagerFlags.NotTouchModal, Format.Translucent)
        { Gravity = GravityFlags.Top | GravityFlags.Left, X = prefs.GetInt("overlay_x", int.MaxValue), Y = prefs.GetInt("overlay_y", Preferences.Dp(this, 150)) };
        ReloadAppearance();
    }

    private void ReloadAppearance()
    {
        if (pet is null || layout is null) return;
        pet.SetPose(PetCatalog.Current(this));
        int size = Preferences.Get(this).GetInt("size", 144);
        layout.Width = Preferences.Dp(this, size);
        layout.Height = Preferences.Dp(this, size * 1.5f);
        ClampPosition();
        UpdatePetLayout();
        SyncBubble();
    }

    private void SyncVisibility()
    {
        if (pet is null || layout is null) return;
        if (!Settings.CanDrawOverlays(this)) { CloseBubble(); StopSelf(); return; }
        if (!panelVisible && !attached)
        {
            try { ClampPosition(); windows!.AddView(pet, layout); attached = true; }
            catch (Java.Lang.SecurityException) { StopSelf(); }
            catch (WindowManagerBadTokenException) { StopSelf(); }
        }
        else if (panelVisible && attached) { CloseBubble(); Detach(); }
        SyncBubble();
    }

    private void ClampPosition()
    {
        if (layout is null) return;
        var metrics = Resources!.DisplayMetrics!;
        layout.X = Math.Clamp(layout.X, 0, Math.Max(0, metrics.WidthPixels - layout.Width));
        layout.Y = Math.Clamp(layout.Y, 0, Math.Max(0, metrics.HeightPixels - layout.Height));
    }

    private void OnPetTouch(object? sender, View.TouchEventArgs args)
    {
        var ev = args.Event;
        if (ev is null || layout is null) return;
        args.Handled = true;
        switch (ev.ActionMasked)
        {
            case MotionEventActions.Down:
                startX = ev.RawX; startY = ev.RawY; startLeft = layout.X; startTop = layout.Y;
                moving = false;
                secondTap = lastTap > 0 && SystemClock.UptimeMillis() - lastTap <= ViewConfiguration.DoubleTapTimeout;
                if (secondTap) handler.RemoveCallbacks(tapAction!);
                break;
            case MotionEventActions.Move:
                float dx = ev.RawX - startX, dy = ev.RawY - startY;
                if (!moving && Math.Abs(dx) + Math.Abs(dy) < ViewConfiguration.Get(this)!.ScaledTouchSlop) break;
                moving = true; lastTap = 0;
                handler.RemoveCallbacks(tapAction!);
                layout.X = startLeft + (int)dx; layout.Y = startTop + (int)dy;
                ClampPosition();
                UpdatePetLayout();
                SyncBubble();
                break;
            case MotionEventActions.Up:
                if (moving)
                {
                    Preferences.Get(this).Edit()!.PutInt("overlay_x", layout.X)!.PutInt("overlay_y", layout.Y)!.Apply();
                    break;
                }
                if (Countdown.Alerting(this)) { Countdown.Acknowledge(this); lastTap = 0; SyncBubble(); break; }
                if (secondTap) { lastTap = 0; ToggleBubble(); break; }
                lastTap = SystemClock.UptimeMillis();
                handler.PostDelayed(tapAction!, ViewConfiguration.DoubleTapTimeout);
                break;
            case MotionEventActions.Cancel:
                lastTap = 0;
                handler.RemoveCallbacks(tapAction!);
                break;
        }
    }

    private void Open(string panel)
    {
        CloseBubble();
        try
        {
            StartActivity(new Intent(this, typeof(MainActivity)).PutExtra("panel", panel)
                .SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop));
        }
        catch (Java.Lang.SecurityException) { }
        catch (ActivityNotFoundException) { }
    }

    private void Tick()
    {
        if (!Settings.CanDrawOverlays(this)) { StopSelf(); return; }
        Countdown.CheckExpired(this);
        pet?.RefreshCountdown();
        SyncBubble();
        handler.PostDelayed(tick!, Countdown.Running(this) ? 250 : 1000);
    }

    private void ToggleBubble()
    {
        if (bubbleRequested) { CloseBubble(); return; }
        bubbleRequested = true;
        SyncBubble();
    }

    private void SyncBubble()
    {
        if (!bubbleRequested || !attached || panelVisible || Countdown.Alerting(this) || layout is null)
        {
            RemoveBubble();
            return;
        }
        var anchor = new BubbleBounds(layout.X, layout.Y, layout.Width, layout.Height);
        if (bubble is not null) { bubble.Follow(anchor); return; }
        bubble = new OverlayChatBubble(this, windows!, PetCatalog.Current(this), anchor, () => Open("chat"), CloseBubble);
        if (bubble.Show()) return;
        CloseBubble();
    }

    private void CloseBubble()
    {
        bubbleRequested = false;
        RemoveBubble();
    }

    private void RemoveBubble()
    {
        var previous = bubble;
        bubble = null;
        previous?.Dispose();
    }

    public override void OnConfigurationChanged(Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        ClampPosition();
        UpdatePetLayout();
        SyncBubble();
    }

    private void UpdatePetLayout()
    {
        if (!attached || pet is null || layout is null) return;
        try { windows?.UpdateViewLayout(pet, layout); }
        catch (Java.Lang.SecurityException) { StopSelf(); }
        catch (WindowManagerBadTokenException) { StopSelf(); }
        catch (Java.Lang.IllegalArgumentException) { StopSelf(); }
    }

    private void Detach()
    {
        if (!attached || pet is null) return;
        try { windows?.RemoveView(pet); }
        catch (Java.Lang.IllegalArgumentException) { }
        attached = false;
    }

    public override void OnDestroy()
    {
        if (tapAction is not null) handler.RemoveCallbacks(tapAction);
        if (tick is not null) handler.RemoveCallbacks(tick);
        CloseBubble();
        Detach();
        if (pet is not null) { pet.Touch -= OnPetTouch; pet.Dispose(); pet = null; }
        instance = null;
        StopForeground(StopForegroundFlags.Remove);
        base.OnDestroy();
    }
}
