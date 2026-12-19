using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Text;
using Android.Views;
using Android.Widget;
using System.Globalization;
using System.Text.Json.Nodes;

namespace DesktopPetTimer.Mobile;

[Activity(Name = "com.sweetdream.pettimer.MainActivity", Label = "甜梦桌宠", MainLauncher = true,
    Exported = true, LaunchMode = LaunchMode.SingleTop, Theme = "@style/PetTheme", WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class MainActivity : Activity
{
    private static readonly Color Ink = Color.ParseColor("#F7EDF5");
    private static readonly Color Muted = Color.ParseColor("#C2B5C5");
    private static readonly Color Panel = Color.ParseColor("#393142");
    private readonly Handler handler = new(Looper.MainLooper!);
    private Java.Lang.Runnable? tick;
    private string page = "timer";
    private LinearLayout? body;
    private TextView? clock, timerStatus, overlayStatus, permissionStatus;
    private PetView? preview;
    private EditText? hours, minutes, seconds;
    private Button? overlayButton, confirmButton;
    private ChatStorage? chat;
    private ChatConversation? conversation;
    private Action? chatChanged;
    private bool awaitingOverlayPermission;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        chat = new ChatStorage(this);
        Countdown.CreateChannels(this);
        Countdown.Restore(this);
        page = savedInstanceState?.GetString("panel") ?? Intent?.GetStringExtra("panel") ?? "timer";
        awaitingOverlayPermission = savedInstanceState?.GetBoolean("awaiting_overlay") ?? false;
        tick = new Java.Lang.Runnable(Tick);
        ShowPage(page);
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        outState.PutString("panel", page);
        outState.PutBoolean("awaiting_overlay", awaitingOverlayPermission);
        base.OnSaveInstanceState(outState);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent is not null) Intent = intent;
        ShowPage(intent?.GetStringExtra("panel") ?? "timer");
    }

    protected override void OnResume()
    {
        base.OnResume();
        FloatingPetService.SetPanelVisible(true);
        Countdown.Restore(this);
        if (awaitingOverlayPermission)
        {
            awaitingOverlayPermission = false;
            if (Settings.CanDrawOverlays(this)) StartOverlay();
            else ToastText("未开启悬浮窗权限，仍可在应用内计时和聊天。");
        }
        RefreshTimer();
        handler.Post(tick!);
    }

    protected override void OnPause()
    {
        handler.RemoveCallbacks(tick!);
        FloatingPetService.SetPanelVisible(false);
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        handler.RemoveCallbacks(tick!);
        DetachChat();
        if (preview is not null) { (preview.Parent as ViewGroup)?.RemoveView(preview); preview.Dispose(); preview = null; }
        base.OnDestroy();
    }

    private int Dp(float value) => Preferences.Dp(this, value);

    private void ShowPage(string selected)
    {
        DetachChat();
        if (preview is not null) { (preview.Parent as ViewGroup)?.RemoveView(preview); preview.Dispose(); preview = null; }
        clock = timerStatus = overlayStatus = permissionStatus = null;
        overlayButton = confirmButton = null;
        page = selected == "chat" ? "chat" : "timer";
        var frame = new LinearLayout(this) { Orientation = Orientation.Vertical };
        frame.SetFitsSystemWindows(true);
        frame.SetBackgroundColor(Color.ParseColor("#24212E"));
        var outer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        outer.SetPadding(Dp(16), Dp(8), Dp(16), Dp(4));
        frame.AddView(outer, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        var title = Label("甜梦桌宠", 24, Ink);
        title.Typeface = Typeface.DefaultBold;
        outer.AddView(title);
        var nav = Row();
        var timer = Button("计时", () => ShowPage("timer"));
        var talking = Button("聊天", () => ShowPage("chat"));
        (page == "timer" ? timer : talking).SetTextColor(Color.ParseColor("#FFB4CC"));
        nav.AddView(timer, Weighted()); nav.AddView(talking, Weighted());
        outer.AddView(nav);
        var scroll = new ScrollView(this) { FillViewport = true };
        body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        body.SetPadding(0, Dp(8), 0, Dp(18));
        scroll.AddView(body);
        outer.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        SetContentView(frame);
        if (page == "chat") BuildChat(); else BuildTimer();
    }

    private TextView Label(string text, float size = 15, Color? color = null)
    {
        var view = new TextView(this) { Text = text, TextSize = size };
        view.SetTextColor(color ?? Ink);
        view.SetPadding(Dp(2), Dp(5), Dp(2), Dp(5));
        return view;
    }

    private LinearLayout Row()
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        return row;
    }
    private static LinearLayout.LayoutParams Weighted() => new(0, ViewGroup.LayoutParams.WrapContent, 1);

    private Button Button(string label, Action action)
    {
        var b = new Button(this) { Text = label, TextSize = 15 };
        b.SetAllCaps(false);
        b.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Panel);
        b.SetTextColor(Ink);
        b.Click += (_, _) => action();
        return b;
    }

    private EditText Field(string hint, string value, InputTypes type, int lines = 1)
    {
        var field = new EditText(this) { Hint = hint, Text = value, TextSize = 16 };
        field.SetTextColor(Ink); field.SetHintTextColor(Muted);
        if (lines == 1) field.SetSingleLine(true); else field.SetMinLines(lines);
        field.InputType = type;
        if (type.HasFlag(InputTypes.TextVariationPassword))
            field.TransformationMethod = Android.Text.Method.PasswordTransformationMethod.Instance;
        return field;
    }

    private void Section(string title) { var h = Label(title, 17, Color.ParseColor("#FFB4CC")); h.Typeface = Typeface.DefaultBold; body!.AddView(h); }

    private void BuildTimer()
    {
        var pose = PetCatalog.Current(this);
        var portraitRow = Row(); portraitRow.SetGravity(GravityFlags.Center);
        preview = new PetView(this); preview.SetPose(pose);
        portraitRow.AddView(preview, new LinearLayout.LayoutParams(Dp(142), Dp(213)));
        body!.AddView(portraitRow);
        clock = Label(Countdown.RemainingText(this), 30); clock.Gravity = GravityFlags.Center; clock.Typeface = Typeface.Monospace;
        body.AddView(clock);
        timerStatus = Label("", 14, Muted); timerStatus.Gravity = GravityFlags.Center; body.AddView(timerStatus);
        Section("设置倒计时");
        var timeRow = Row();
        int duration = Preferences.Get(this).GetInt(Countdown.Running(this) ? "last_duration" : "default_duration", 0);
        hours = DurationField("时", duration / 3600); minutes = DurationField("分", duration / 60 % 60); seconds = DurationField("秒", duration % 60);
        timeRow.AddView(hours, Weighted()); timeRow.AddView(Label("时", 14)); timeRow.AddView(minutes, Weighted()); timeRow.AddView(Label("分", 14)); timeRow.AddView(seconds, Weighted()); timeRow.AddView(Label("秒", 14)); body.AddView(timeRow);
        var defaults = Row();
        defaults.AddView(Button("保存默认时长", () => { if (ReadDuration() is int value) { Preferences.Get(this).Edit()!.PutInt("default_duration", value)!.Apply(); ToastText("默认时长已保存"); } }), Weighted());
        defaults.AddView(Button("清除默认", () => { Preferences.Get(this).Edit()!.Remove("default_duration")!.Apply(); if (!Countdown.Running(this)) { hours.Text = minutes.Text = seconds.Text = ""; } ToastText("默认时长已清除"); }), Weighted());
        body.AddView(defaults);
        var actions = Row();
        actions.AddView(Button("开始／重设", () =>
        {
            if (ReadDuration() is not int value) return;
            if (value == 0) { ToastText("请输入至少 1 秒的时长"); return; }
            TimerAction(() => Countdown.Start(this, value));
        }), Weighted());
        actions.AddView(Button("停止计时", () => TimerAction(() => Countdown.Stop(this))), Weighted());
        body.AddView(actions);
        confirmButton = Button("收到，关闭提醒", () => TimerAction(() => Countdown.Acknowledge(this))); body.AddView(confirmButton);
        permissionStatus = Label("", 13, Muted); body.AddView(permissionStatus);
        var permissions = Row();
        permissions.AddView(Button("通知权限", RequestNotifications), Weighted());
        permissions.AddView(Button("精确提醒权限", RequestExactAlarm), Weighted()); body.AddView(permissions);
        Section("悬浮桌宠");
        overlayStatus = Label("", 14, Muted); body.AddView(overlayStatus);
        overlayButton = Button("开启悬浮桌宠", ToggleOverlay); body.AddView(overlayButton);
        body.AddView(Label("桌宠可拖动。单击设置计时，双击打开悬浮聊天气泡。时间到后单击即可确认。", 13, Muted));
        Section("角色小屋");
        var options = PetCatalog.All(this);
        body.AddView(Label(pose.ToString(), 14));
        body.AddView(Button("更换角色或表情", () => PickPose(options)));
        body.AddView(Label("悬浮大小", 14, Muted));
        var size = new SeekBar(this) { Max = 170, Progress = Preferences.Get(this).GetInt("size", 144) - 90 };
        var sizeLabel = Label($"{size.Progress + 90} dp", 13, Muted);
        size.ProgressChanged += (_, e) => { sizeLabel.Text = $"{e.Progress + 90} dp"; Preferences.Get(this).Edit()!.PutInt("size", e.Progress + 90)!.Apply(); FloatingPetService.UpdateAppearance(); };
        body.AddView(size); body.AddView(sizeLabel);
        RefreshTimer();
    }

    private EditText DurationField(string hint, int value)
    {
        var field = Field("00", value == 0 ? "" : value.ToString("00", CultureInfo.InvariantCulture), InputTypes.ClassNumber);
        field.ContentDescription = hint;
        field.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(2) }); field.Gravity = GravityFlags.Center;
        return field;
    }

    private int? ReadDuration()
    {
        int Read(EditText field) => string.IsNullOrWhiteSpace(field.Text) ? 0 : int.TryParse(field.Text, out int value) ? value : -1;
        int h = Read(hours!), m = Read(minutes!), s = Read(seconds!);
        if (h is < 0 or > 99 || m is < 0 or > 59 || s is < 0 or > 59) { ToastText("小时 0–99、分钟和秒钟 0–59"); return null; }
        return h * 3600 + m * 60 + s;
    }

    private void PickPose(IReadOnlyList<PetPose> options)
    {
        new AlertDialog.Builder(this).SetTitle("角色与表情")!.SetItems(options.Select(p => p.ToString()).ToArray(), (_, e) =>
        {
            Preferences.Get(this).Edit()!.PutString("pose", options[e.Which].Key)!.Apply();
            FloatingPetService.UpdateAppearance(); ShowPage(page);
        })!.Show();
    }

    private void ToggleOverlay()
    {
        if (FloatingPetService.Active) { StopService(new Intent(this, typeof(FloatingPetService))); RefreshTimer(); return; }
        if (!Settings.CanDrawOverlays(this))
        {
            awaitingOverlayPermission = OpenSettings(new Intent(Settings.ActionManageOverlayPermission, Android.Net.Uri.Parse("package:" + PackageName)));
            return;
        }
        StartOverlay();
    }

    private void StartOverlay()
    {
        try
        {
            StartForegroundService(new Intent(this, typeof(FloatingPetService)));
            ToastText("悬浮桌宠已开启，返回桌面即可看到");
        }
        catch (Java.Lang.IllegalStateException) { ToastText("系统暂时禁止启动悬浮窗，请回到计时页重试。"); }
        catch (Java.Lang.SecurityException) { ToastText("悬浮窗权限不可用，请检查授权。"); }
    }

    private void RequestNotifications()
    {
        var preferences = Preferences.Get(this);
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && !Countdown.HasNotificationPermission(this) &&
            (!preferences.GetBoolean("asked_notifications", false) || ShouldShowRequestPermissionRationale(Android.Manifest.Permission.PostNotifications)))
        {
            preferences.Edit()!.PutBoolean("asked_notifications", true)!.Apply();
            RequestPermissions(new[] { Android.Manifest.Permission.PostNotifications }, 100);
        }
        else OpenSettings(new Intent(Settings.ActionAppNotificationSettings).PutExtra(Settings.ExtraAppPackage, PackageName));
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != 100) return;
        TimerAction(() => Countdown.Restore(this));
    }

    private void RequestExactAlarm()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            OpenSettings(new Intent(Settings.ActionRequestScheduleExactAlarm, Android.Net.Uri.Parse("package:" + PackageName)));
        else ToastText("此 Android 版本无需单独开启精确提醒权限");
    }

    private bool OpenSettings(Intent intent)
    {
        try { StartActivity(intent); return true; }
        catch (ActivityNotFoundException) { ToastText("无法打开此权限页面，请在系统设置中找到甜梦桌宠。"); }
        catch (Java.Lang.SecurityException) { ToastText("系统限制了此权限页面，请在系统设置中操作。"); }
        return false;
    }

    private void TimerAction(Action action)
    {
        try { action(); }
        catch (IOException ex) { ToastText(ex.Message); }
        RefreshTimer();
    }

    private void Tick()
    {
        Countdown.CheckExpired(this); RefreshTimer();
        handler.PostDelayed(tick!, Countdown.Running(this) ? 250 : 1000);
    }

    private void RefreshTimer()
    {
        if (page != "timer" || clock is null) return;
        string time = Countdown.RemainingText(this);
        if (clock.Text != time) clock.Text = time;
        preview!.RefreshCountdown();
        bool alerting = Countdown.Alerting(this);
        timerStatus!.Text = alerting ? "时间到！" : Countdown.Running(this) ? "计时中" : "等待设定时长";
        confirmButton!.Visibility = alerting ? ViewStates.Visible : ViewStates.Gone;
        permissionStatus!.Text = $"通知：{(Countdown.CanNotify(this) ? "已允许" : "未允许，锁屏可能没有到时通知")}　精确提醒：{(Countdown.CanScheduleExact(this) ? "已允许" : "未允许，后台提醒可能延迟")}";
        overlayButton!.Text = FloatingPetService.Active ? "关闭悬浮桌宠" : "开启悬浮桌宠";
        overlayStatus!.Text = FloatingPetService.Active ? "已开启，切到其他应用时显示" : Settings.CanDrawOverlays(this) ? "已授权，尚未开启" : "需要授予在其他应用上层显示权限";
    }

    private void ToastText(string text) => Toast.MakeText(this, text, ToastLength.Short)!.Show();

    private void BuildChat()
    {
        var pose = PetCatalog.Current(this);
        var session = ChatSessions.For(this, pose);
        conversation = session;
        var top = Row(); top.AddView(Label($"与{pose.Character}聊天", 20), Weighted());
        top.AddView(Button("换角色", () => PickPose(PetCatalog.All(this))));
        body!.AddView(top);
        body.AddView(Button("模型连接与人设", () => ConfigureChat(pose)));
        var transcript = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var messages = new ScrollView(this) { FillViewport = true };
        messages.AddView(transcript); body.AddView(messages, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(320)));
        var status = Label("", 14, Muted); body.AddView(status);
        var input = Field("想和她说点什么？", session.Draft, InputTypes.ClassText | InputTypes.TextFlagMultiLine, 2);
        input.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(4000) });
        input.TextChanged += (_, _) => session.SetDraft(input.Text ?? "");
        body.AddView(input);
        var send = Button("发送", () => { if (session.Busy) session.Cancel(); else _ = session.SendAsync(); });
        body.AddView(send);
        JsonArray? rendered = null;
        chatChanged = () =>
        {
            if (!ReferenceEquals(rendered, session.History))
            {
                rendered = session.History;
                transcript.RemoveAllViews();
                foreach (var turn in rendered.TakeLast(40).OfType<JsonObject>())
                {
                    AppendMessage(transcript, "你", turn["user"]?.GetValue<string>() ?? "");
                    AppendMessage(transcript, pose.Character, turn["assistant"]?.GetValue<string>() ?? "");
                }
                if (rendered.Count == 0) transcript.AddView(Label("还没有聊天记录。", 14, Muted));
                messages.Post(() => messages.FullScroll(FocusSearchDirection.Down));
            }
            if (input.Text != session.Draft) input.Text = session.Draft;
            if (input.Enabled == session.Busy) input.Enabled = !session.Busy;
            status.Text = session.Status;
            send.Text = session.Busy ? "取消生成" : "发送";
        };
        session.Changed += chatChanged;
        chatChanged();
    }

    private void DetachChat()
    {
        if (conversation is not null && chatChanged is not null) conversation.Changed -= chatChanged;
        conversation = null;
        chatChanged = null;
    }

    private void AppendMessage(LinearLayout transcript, string speaker, string text)
    {
        var name = Label(speaker, 13, Color.ParseColor("#FFB4CC"));
        transcript.AddView(name);
        var message = Label(text, 16); message.SetPadding(Dp(12), Dp(9), Dp(12), Dp(9));
        message.SetBackgroundColor(Panel); message.SetTextIsSelectable(true); transcript.AddView(message);
    }

    private void ConfigureChat(PetPose pose)
    {
        var fields = new LinearLayout(this) { Orientation = Orientation.Vertical };
        fields.SetPadding(Dp(18), Dp(10), Dp(18), Dp(10));
        var url = Field("HTTPS 接口，例如 https://服务地址/v1", chat!.Service, InputTypes.ClassText | InputTypes.TextVariationUri);
        var model = Field("模型名称", chat.Model, InputTypes.ClassText);
        var key = Field(chat.HasKey ? "已保存，留空保留现有 Key" : "API Key", "", InputTypes.ClassText | InputTypes.TextVariationPassword);
        var persona = Field("角色人设", chat.Persona(pose.CharacterId), InputTypes.ClassText | InputTypes.TextFlagMultiLine, 4);
        fields.AddView(Label("模型接口（全局）", 14, Muted)); fields.AddView(url); fields.AddView(model); fields.AddView(key);
        fields.AddView(Label($"{pose.Character}的人设", 14, Muted)); fields.AddView(persona);
        var scroll = new ScrollView(this); scroll.AddView(fields);
        var dialog = new AlertDialog.Builder(this).SetTitle("聊天设置")!.SetView(scroll)!.SetPositiveButton("保存", (_, _) => { })!
            .SetNegativeButton("取消", (_, _) => { })!.SetNeutralButton("删除 Key", (_, _) => { chat.ClearKey(); ToastText("已删除 API Key"); })!.Create()!;
        dialog.Show();
        dialog.GetButton((int)DialogButtonType.Positive)!.Click += (_, _) =>
        {
            try { chat.SaveSettings(pose.CharacterId, url.Text ?? "", model.Text ?? "", persona.Text ?? "", key.Text); dialog.Dismiss(); ToastText("设置已保存"); }
            catch (Exception ex) { ToastText(ex is InvalidOperationException ? ex.Message : "设置保存失败，请检查输入。"); }
        };
    }

}
