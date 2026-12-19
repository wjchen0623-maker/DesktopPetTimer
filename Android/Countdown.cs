using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;

namespace DesktopPetTimer.Mobile;

internal static class Countdown
{
    internal const int MaxSeconds = 359999;
    internal const string FinishAction = "com.sweetdream.pettimer.FINISH";
    internal const string ConfirmAction = "com.sweetdream.pettimer.CONFIRM";
    private const int NotificationId = 20;
    private const int AlertId = 21;

    private static long Deadline(Context context) => Preferences.Get(context).GetLong("deadline", 0);
    internal static bool Running(Context context) => Deadline(context) > 0;
    internal static bool Alerting(Context context) => Preferences.Get(context).GetBoolean("alerting", false);
    internal static long RemainingMs(Context context) => Math.Max(0, Deadline(context) - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    internal static string RemainingText(Context context) => FormatSeconds((RemainingMs(context) + 999) / 1000);
    internal static string FormatSeconds(long seconds) => $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";

    internal static bool CanNotify(Context context) => !OperatingSystem.IsAndroidVersionAtLeast(33) ||
        context.CheckSelfPermission(Android.Manifest.Permission.PostNotifications) == Android.Content.PM.Permission.Granted;

    internal static bool CanScheduleExact(Context context) => !OperatingSystem.IsAndroidVersionAtLeast(31) ||
        ((AlarmManager)context.GetSystemService(Context.AlarmService)!).CanScheduleExactAlarms();

    internal static void Start(Context context, int seconds)
    {
        if (seconds is < 1 or > MaxSeconds) throw new ArgumentOutOfRangeException(nameof(seconds));
        CancelAlarm(context);
        long end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + seconds * 1000L;
        Preferences.Get(context).Edit()!.PutLong("deadline", end)!.PutInt("last_duration", seconds)!
            .PutBoolean("alerting", false)!.Commit();
        Manager(context).Cancel(AlertId);
        Schedule(context, end);
        ShowRunning(context, end);
    }

    internal static void Stop(Context context)
    {
        CancelAlarm(context);
        Preferences.Get(context).Edit()!.PutLong("deadline", 0)!.PutBoolean("alerting", false)!.Commit();
        Manager(context).Cancel(NotificationId);
        Manager(context).Cancel(AlertId);
    }

    internal static void Acknowledge(Context context)
    {
        if (!Alerting(context)) return;
        Preferences.Get(context).Edit()!.PutBoolean("alerting", false)!.Commit();
        Manager(context).Cancel(AlertId);
    }

    internal static void CheckExpired(Context context)
    {
        long end = Deadline(context);
        if (end <= 0 || RemainingMs(context) > 0) return;
        Preferences.Get(context).Edit()!.PutLong("deadline", 0)!.PutBoolean("alerting", true)!.Commit();
        CancelAlarm(context);
        Manager(context).Cancel(NotificationId);
        ShowAlert(context);
    }

    internal static void Restore(Context context)
    {
        CheckExpired(context);
        long end = Deadline(context);
        if (end <= 0) return;
        Schedule(context, end);
        ShowRunning(context, end);
    }

    private static PendingIntent? AlarmIntent(Context context, PendingIntentFlags flag) =>
        PendingIntent.GetBroadcast(context, 200, new Intent(context, typeof(AlarmReceiver)).SetAction(FinishAction), flag | PendingIntentFlags.Immutable);

    private static void CancelAlarm(Context context)
    {
        var pending = AlarmIntent(context, PendingIntentFlags.NoCreate);
        if (pending is null) return;
        ((AlarmManager)context.GetSystemService(Context.AlarmService)!).Cancel(pending);
        pending.Cancel();
    }

    private static void Schedule(Context context, long end)
    {
        var alarm = (AlarmManager)context.GetSystemService(Context.AlarmService)!;
        var pending = AlarmIntent(context, PendingIntentFlags.UpdateCurrent)!;
        if (CanScheduleExact(context))
        {
            try { alarm.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, end, pending); return; }
            catch (Java.Lang.SecurityException) { /* Permission may be revoked between check and schedule. */ }
        }
        alarm.SetAndAllowWhileIdle(AlarmType.RtcWakeup, end, pending);
    }

    internal static NotificationManager Manager(Context context) => (NotificationManager)context.GetSystemService(Context.NotificationService)!;

    internal static void CreateChannels(Context context)
    {
        var notifications = Manager(context);
        notifications.CreateNotificationChannel(new NotificationChannel("timer", "倒计时", NotificationImportance.Low));
        var alert = new NotificationChannel("alert", "到时提醒", NotificationImportance.High);
        alert.EnableVibration(true);
        alert.SetSound(Settings.System.DefaultNotificationUri, new Android.Media.AudioAttributes.Builder()!
            .SetUsage(Android.Media.AudioUsageKind.NotificationEvent)!.Build());
        notifications.CreateNotificationChannel(alert);
        notifications.CreateNotificationChannel(new NotificationChannel("overlay", "悬浮桌宠", NotificationImportance.Low));
    }

    internal static PendingIntent OpenPanel(Context context, int code, string panel = "timer") =>
        PendingIntent.GetActivity(context, code, new Intent(context, typeof(MainActivity)).PutExtra("panel", panel)
            .SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop), PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;

    private static void ShowRunning(Context context, long end)
    {
        if (!CanNotify(context)) return;
        CreateChannels(context);
        var notification = new Notification.Builder(context, "timer")
            .SetSmallIcon(Android.Resource.Drawable.IcLockIdleAlarm)!.SetContentTitle("甜梦桌宠 · 倒计时")!
            .SetContentText("点击查看或取消本轮计时")!.SetWhen(end)!.SetShowWhen(true)!
            .SetUsesChronometer(true)!.SetChronometerCountDown(true)!.SetOngoing(true)!
            .SetContentIntent(OpenPanel(context, 201))!.SetOnlyAlertOnce(true)!.Build();
        Manager(context).Notify(NotificationId, notification);
    }

    private static void ShowAlert(Context context)
    {
        if (!CanNotify(context)) return;
        CreateChannels(context);
        var confirm = PendingIntent.GetBroadcast(context, 202, new Intent(context, typeof(AlarmReceiver)).SetAction(ConfirmAction),
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        var alert = new Notification.Builder(context, "alert")
            .SetSmallIcon(Android.Resource.Drawable.IcLockIdleAlarm)!.SetContentTitle("甜梦桌宠 · 时间到！")!
            .SetContentText("本轮计时已结束。")!.SetContentIntent(OpenPanel(context, 203))!
            .AddAction(new Notification.Action.Builder(null, "收到", confirm).Build())!.SetAutoCancel(false)!
            .SetCategory(Notification.CategoryAlarm)!.Build();
        Manager(context).Notify(AlertId, alert);
    }
}

[BroadcastReceiver(Name = "com.sweetdream.pettimer.AlarmReceiver", Enabled = true, Exported = false)]
[IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced, "android.app.action.SCHEDULE_EXACT_ALARM_PERMISSION_STATE_CHANGED" })]
public sealed class AlarmReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        if (intent?.Action == Countdown.ConfirmAction) { Countdown.Acknowledge(context); return; }
        if (intent?.Action == Countdown.FinishAction) { Countdown.CheckExpired(context); return; }
        Countdown.Restore(context);
    }
}
