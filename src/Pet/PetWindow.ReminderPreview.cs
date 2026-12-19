using System;
using System.Windows.Threading;

internal sealed partial class PetWindow
{
    private static readonly string[] PreviewScenes = {
        "提前提醒", "到点提醒", "进行中", "错过补发", "准备询问",
        "完成询问", "稍后提醒", "重要日程", "临近邀约", "昨日回访"
    };
    private int reminderPreviewIndex;
    private ReminderChatHint previewHint;

    // 示例与真实日程只共享渲染逻辑，不检查实际日程、申请模型额度或消费提醒点。
    private void OpenReminderPreview()
    {
        if (alerting || previewing || reminderShowing) return;
        if (reminderPreviewing) { CloseReminderPreview(); return; }
        CloseThoughtPreview();
        CancelIdleAnimation();
        CancelClickGesture();
        CloseReminderBadge();
        reminderPreviewing = true;
        reminderPreviewIndex = 0;
        BuildReminderSample();
        RestoreForAlert();
        StartVisuals();
        var bubble = new ReminderBubbleWindow("", "", "", CloseReminderPreview, CloseReminderPreview,
            CloseReminderPreview, null, ChangeReminderSample) { Owner = this, Topmost = true };
        bubble.Closed += delegate { if (reminderPreview == bubble) { reminderPreview = null; CloseReminderPreview(); } };
        bubble.SizeChanged += delegate { PositionBubbleWindow(bubble); };
        reminderPreview = bubble;
        RefreshPreviewText();
        PositionBubbleWindow(bubble);
        bubble.Show();
        PositionBubbleWindow(bubble);
        ApplyLayer(true);
    }

    private void ChangeReminderSample(int delta)
    {
        if (!reminderPreviewing || reminderPreview == null) return;
        reminderPreviewIndex = (reminderPreviewIndex + PreviewScenes.Length + delta) % PreviewScenes.Length;
        BuildReminderSample();
        RefreshReminderEffect();
        RefreshPreviewText();
    }

    private void BuildReminderSample()
    {
        int scene = reminderPreviewIndex;
        DateTimeOffset now = DateTimeOffset.Now;
        int minutes = scene == 1 ? 0 : scene == 2 ? -20 : scene == 3 || scene == 5 ? -80 :
            scene == 9 ? -1440 : scene == 8 ? 10 : 30;
        var start = now.LocalDateTime.AddMinutes(minutes);
        var sample = new ReminderEvent { Title = "整理实验记录", LocalStart = start, LocalEnd = start.AddHours(1),
            Level = scene == 4 || scene == 5 ? ReminderLevel.RepeatWithAsk : ReminderLevel.Repeat,
            AskTiming = scene == 4 ? ReminderAskTiming.BeforeStart : ReminderAskTiming.AtEnd, Important = scene == 7 };
        var kind = scene == 4 || scene == 5 ? ReminderOccurrenceKind.Ask :
            scene == 6 ? ReminderOccurrenceKind.Snooze : ReminderOccurrenceKind.Reminder;
        previewOccurrence = ReminderSchedule.Build(sample, kind, now, 0, 0, now, TimeZoneInfo.Local);
        previewHint = scene < 8 ? null : new ReminderChatHint {
            EventId = sample.Id, Title = sample.Title, LocalStart = start, LocalEnd = sample.LocalEnd, Historical = scene == 9,
            Greeting = scene == 9 ? "昨天的「整理实验记录」进展如何？" :
                start.ToString("M/d HH:mm") + " 有「整理实验记录」，准备得怎么样了？" };
    }

    private void RefreshPreviewText()
    {
        var voice = appearance.Character.Reminders.voice;
        string line = previewHint == null ? ReminderMessage(previewOccurrence) :
            voice == null ? previewHint.Greeting : voice.Greeting(previewHint, previewLines);
        string label = "预览 " + (reminderPreviewIndex + 1) + "/" + PreviewScenes.Length + " · " + PreviewScenes[reminderPreviewIndex];
        string detail = previewHint != null ? "本地聊天示例 · 不会发送" :
            previewOccurrence.Event.RangeText() + "  ·  " + ResolveVisualEffect().label;
        reminderPreview.SetText(label, line, detail);
        reminderPreview.SetPreviewOptions(previewOccurrence.Event.Important,
            voice != null && voice.HasAlternatives(previewOccurrence, previewHint));
    }

    private void CloseReminderPreview()
    {
        if (!reminderPreviewing && reminderPreview == null) return;
        ReminderBubbleWindow bubble = reminderPreview;
        reminderPreview = null;
        previewOccurrence = null;
        previewHint = null;
        reminderPreviewing = false;
        if (bubble != null) bubble.Close();
        StopReminderVisuals();
        ApplyLayer();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(CheckReminders));
    }
}
