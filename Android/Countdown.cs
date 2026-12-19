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

    private const string GenerationExtra = "timer_generation";

    private static CountdownState Read(Context context)
    {
        var preferences = Preferences.Get(context);
        return new(preferences.GetLong(GenerationExtra, 0), preferences.GetLong("deadline", 0), preferences.GetBoolean("alerting", false));
    }

    private static void Save(Context context, CountdownState state, int? lastDuration = null)
    {
        using var editor = Preferences.Get(context).Edit()!;
        editor.PutLong(GenerationExtra, state.Generation);
        editor.PutLong("deadline", state.Deadline);
        editor.PutBoolean("alerting", state.Alerting);
        if (lastDuration.HasValue) editor.PutInt("last_duration", lastDuration.Value);
        if (!editor.Commit()) throw new IOException("无法保存计时状态，请重试。");
    }

    internal static bool Running(Context context) => Read(context).Running;
    internal static bool Alerting(Context context) => Read(context).Alerting;
    internal static long RemainingMs(Context context) => Read(context).Remaining(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    internal static string RemainingText(Context context) => FormatSeconds((RemainingMs(context) + 999) / 1000);
    internal static string FormatSeconds(long seconds) => $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";

    internal static bool HasNotificationPermission(Context context) => !OperatingSystem.IsAndroidVersionAtLeast(33) ||
        context.CheckSelfPermission(Android.Manifest.Permission.PostNotifications) == Android.Content.PM.Permission.Granted;

    internal static bool CanNotify(Context context) => CanNotifyChannel(context, "alert");

    private static bool CanNotifyChannel(Context context, string channel) => HasNotificationPermission(context) &&
        Manager(context).AreNotificationsEnabled() && Manager(context).GetNotificationChannel(channel)?.Importance != NotificationImportance.None;

    internal static bool CanScheduleExact(Context context) => !OperatingSystem.IsAndroidVersionAtLeast(31) ||
        ((AlarmManager)context.GetSystemService(Context.AlarmService)!).CanScheduleExactAlarms();

    internal static void Start(Context context, int seconds)
    {
        if (seconds is < 1 or > MaxSeconds) throw new ArgumentOutOfRangeException(nameof(seconds));
        var previous = Read(context);
        var state = previous.Start(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), seconds);
        Save(context, state, seconds);
        CancelAlarm(context, previous.Generation);
        Manager(context).Cancel(AlertId);
        Schedule(context, state);
        ShowRunning(context, state.Deadline);
    }

    internal static void Stop(Context context)
    {
        var previous = Read(context);
        Save(context, previous.Stop());
        CancelAlarm(context, previous.Generation);
        Manager(context).Cancel(NotificationId);
        Manager(context).Cancel(AlertId);
    }

    internal static void Acknowledge(Context context, long? generation = null)
    {
        var previous = Read(context);
        var state = previous.Acknowledge(generation);
        if (state == previous) return;
        Save(context, state);
        Manager(context).Cancel(AlertId);
    }

    internal static void CheckExpired(Context context, long? generation = null)
    {
        var previous = Read(context);
        var state = previous.Expire(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), generation);
        if (state == previous) return;
        Save(context, state);
        CancelAlarm(context, previous.Generation);
        Manager(context).Cancel(NotificationId);
        ShowAlert(context, state.Generation);
    }

    internal static void Restore(Context context)
    {
        CheckExpired(context);
        var state = Read(context);
        if (state.Running)
        {
            Schedule(context, state);
            ShowRunning(context, state.Deadline);
        }
        else if (state.Alerting && Preferences.Get(context).GetLong("notified_generation", -1) != state.Generation)
            ShowAlert(context, state.Generation);
    }

    private static Intent TimerIntent(Context context, string action, long generation)
    {
        var intent = new Intent(context, typeof(AlarmReceiver)).SetAction(action)!;
        // Older versions had no data URI or generation; retain their PendingIntent identity for cancellation.
        if (generation != 0) intent.SetData(Android.Net.Uri.Parse("pet://countdown/" + generation.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        intent.PutExtra(GenerationExtra, generation);
        return intent;
    }

    internal static long IntentGeneration(Intent? intent) => intent?.GetLongExtra(GenerationExtra, 0) ?? 0;

    private static PendingIntent? AlarmIntent(Context context, long generation, PendingIntentFlags flag) =>
        PendingIntent.GetBroadcast(context, 200, TimerIntent(context, FinishAction, generation), flag | PendingIntentFlags.Immutable);

    private static void CancelAlarm(Context context, long generation)
    {
        var pending = AlarmIntent(context, generation, PendingIntentFlags.NoCreate);
        if (pending is null) return;
        ((AlarmManager)context.GetSystemService(Context.AlarmService)!).Cancel(pending);
        pending.Cancel();
    }

    private static void Schedule(Context context, CountdownState state)
    {
        var alarm = (AlarmManager)context.GetSystemService(Context.AlarmService)!;
        var pending = AlarmIntent(context, state.Generation, PendingIntentFlags.UpdateCurrent)!;
        if (CanScheduleExact(context))
        {
            try { alarm.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, state.Deadline, pending); return; }
            catch (Java.Lang.SecurityException) { /* Permission may be revoked between check and schedule. */ }
        }
        alarm.SetAndAllowWhileIdle(AlarmType.RtcWakeup, state.Deadline, pending);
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
        CreateChannels(context);
        if (!CanNotifyChannel(context, "timer")) return;
        var notification = new Notification.Builder(context, "timer")
            .SetSmallIcon(Android.Resource.Drawable.IcLockIdleAlarm)!.SetContentTitle("甜梦桌宠 · 倒计时")!
            .SetContentText("点击查看或取消本轮计时")!.SetWhen(end)!.SetShowWhen(true)!
            .SetUsesChronometer(true)!.SetChronometerCountDown(true)!.SetOngoing(true)!
            .SetContentIntent(OpenPanel(context, 201))!.SetOnlyAlertOnce(true)!.Build();
        Manager(context).Notify(NotificationId, notification);
    }

    private static void ShowAlert(Context context, long generation)
    {
        CreateChannels(context);
        if (!CanNotify(context)) return;
        var confirm = PendingIntent.GetBroadcast(context, 202, TimerIntent(context, ConfirmAction, generation),
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        var alert = new Notification.Builder(context, "alert")
            .SetSmallIcon(Android.Resource.Drawable.IcLockIdleAlarm)!.SetContentTitle("甜梦桌宠 · 时间到！")!
            .SetContentText("本轮计时已结束。")!.SetContentIntent(OpenPanel(context, 203))!
            .AddAction(new Notification.Action.Builder(null, "收到", confirm).Build())!.SetAutoCancel(false)!.SetOnlyAlertOnce(true)!
            .SetCategory(Notification.CategoryAlarm)!.Build();
        Manager(context).Notify(AlertId, alert);
        Preferences.Get(context).Edit()!.PutLong("notified_generation", generation)!.Apply();
    }
}

[BroadcastReceiver(Name = "com.sweetdream.pettimer.AlarmReceiver", Enabled = true, Exported = false)]
[IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced, "android.app.action.SCHEDULE_EXACT_ALARM_PERMISSION_STATE_CHANGED" })]
public sealed class AlarmReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        if (intent?.Action == Countdown.ConfirmAction) { Countdown.Acknowledge(context, Countdown.IntentGeneration(intent)); return; }
        if (intent?.Action == Countdown.FinishAction) { Countdown.CheckExpired(context, Countdown.IntentGeneration(intent)); return; }
        Countdown.Restore(context);
    }
}
