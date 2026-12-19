using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

// 兼容 pet.json 的单句配置。Reminders.json 与旧接口共用校验及渲染规则。
internal sealed class ReminderVoice
{
    public string reminder { get; set; }
    public string advance { get; set; }
    public string starting { get; set; }
    public string ongoing { get; set; }
    public string ended { get; set; }
    public string ask { get; set; }
    public string beforeStart { get; set; }
    public string snooze { get; set; }
    public string upcoming { get; set; }
    public string followUp { get; set; }
    public Dictionary<string, string[]> variants { get; set; }

    internal static readonly string[] Scenes = { "reminder", "advance", "starting", "ongoing", "ended",
        "ask", "beforeStart", "snooze", "upcoming", "followUp" };
    private static readonly Regex Tokens = new Regex(@"{(title|start|end)}", RegexOptions.CultureInvariant);

    internal void Validate()
    {
        foreach (string line in new[] { reminder, advance, starting, ongoing, ended, ask, beforeStart, snooze, upcoming, followUp })
            if (line != null) ValidateLine(line);
        if (variants == null) return;
        foreach (var pair in variants)
        {
            PetPackAssets.Require(Scenes.Contains(pair.Key), "未知日程台词场景：" + pair.Key);
            var lines = pair.Value;
            PetPackAssets.Require(lines != null && lines.Length >= 1 && lines.Length <= 12, "每组日程台词须提供 1 至 12 句。");
            foreach (string line in lines) ValidateLine(line);
            PetPackAssets.Require(lines.Select(line => line.Trim()).Distinct(StringComparer.Ordinal).Count() == lines.Length,
                "同一场景的候选台词不能重复：" + pair.Key);
        }
    }

    private static void ValidateLine(string line)
    {
        PetPackAssets.Require(line != null && line.Length <= 120 && line.Contains("{title}") &&
            Tokens.Replace(line, "").IndexOfAny(new[] { '{', '}', '\r', '\n' }) < 0,
            "日程台词限 120 字，须含 {title}，还可使用 {start}、{end}。");
    }

    internal static string Scene(ReminderOccurrence item)
    {
        if (item.Kind == ReminderOccurrenceKind.Snooze) return "snooze";
        if (item.AsksPreparation) return "beforeStart";
        if (item.Kind == ReminderOccurrenceKind.Ask && item.Event.AskTiming != ReminderAskTiming.BeforeStart) return "ask";
        return PhaseKey(item.Phase);
    }

    private static string PhaseKey(ReminderPhase phase)
    {
        return phase == ReminderPhase.Advance ? "advance" : phase == ReminderPhase.Starting ? "starting" :
            phase == ReminderPhase.Ongoing ? "ongoing" : "ended";
    }

    private string Line(string scene, string id, long ticks, ReminderLinePicker picker)
    {
        string[] lines;
        if (variants != null && variants.TryGetValue(scene, out lines))
            return picker == null ? lines[0] : picker.Pick(this, scene, id, ticks, lines);
        switch (scene)
        {
            case "advance": return advance;
            case "starting": return starting;
            case "ongoing": return ongoing;
            case "ended": return ended;
            case "ask": return ask;
            case "beforeStart": return beforeStart;
            case "snooze": return snooze;
            case "upcoming": return upcoming;
            case "followUp": return followUp;
            default: return reminder;
        }
    }

    private string MessageKey(ReminderOccurrence item)
    {
        string scene = Scene(item);
        if (Line(scene, null, 0, null) != null || scene == "ask" || scene == "beforeStart") return scene;
        return scene == "snooze" ? PhaseKey(item.Phase) : "reminder";
    }

    internal bool HasAlternatives(ReminderOccurrence item, ReminderChatHint hint)
    {
        string key = hint == null ? MessageKey(item) : hint.Historical ? "followUp" : "upcoming";
        string[] lines;
        return variants != null && variants.TryGetValue(key, out lines) && lines.Length > 1;
    }

    internal string Message(ReminderOccurrence item, ReminderLinePicker picker = null)
    {
        var evt = item.Event;
        string template = Line(MessageKey(item), evt.Id, item.Due.UtcTicks, picker);
        return Format(template, evt.Title, evt.LocalStart, evt.LocalEnd) ?? item.Message;
    }

    internal string Greeting(ReminderChatHint hint, ReminderLinePicker picker = null)
    {
        string line = Line(hint.Historical ? "followUp" : "upcoming", hint.EventId, hint.LocalStart.Ticks, picker);
        return Format(line, hint.Title, hint.LocalStart, hint.LocalEnd) ?? hint.Greeting;
    }

    private static string Format(string template, string title, DateTime start, DateTime end)
    {
        if (template == null) return null;
        return Tokens.Replace(template, delegate(Match token) {
            if (token.Value == "{title}") return title;
            return (token.Value == "{start}" ? start : end).ToString("M/d HH:mm", CultureInfo.CurrentCulture);
        });
    }
}
