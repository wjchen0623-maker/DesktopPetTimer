using System;
using System.Globalization;
using System.Text.RegularExpressions;

// pet.json 的可选文案。只渲染本地界面，时间、权限与进度均由日程系统决定。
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

    private static readonly Regex Tokens = new Regex(@"\{(title|start|end)\}", RegexOptions.CultureInvariant);

    internal void Validate()
    {
        foreach (string line in new[] { reminder, advance, starting, ongoing, ended, ask, beforeStart, snooze, upcoming, followUp })
        {
            if (line == null) continue;
            PetPackAssets.Require(line.Length <= 120 && line.Contains("{title}") &&
                Tokens.Replace(line, "").IndexOfAny(new[] { '{', '}', '\r', '\n' }) < 0,
                "日程台词限 120 字，须含 {title}，还可使用 {start}、{end}。");
        }
    }

    internal string Message(ReminderOccurrence item)
    {
        string template = item.Phase == ReminderPhase.Advance ? advance :
            item.Phase == ReminderPhase.Starting ? starting : item.Phase == ReminderPhase.Ongoing ? ongoing : ended;
        if (item.Kind == ReminderOccurrenceKind.Snooze) template = snooze ?? template;
        else if (item.AsksPreparation) template = beforeStart;
        else if (item.Kind == ReminderOccurrenceKind.Ask && item.Event.AskTiming != ReminderAskTiming.BeforeStart)
            template = ask;
        else template = template ?? reminder;
        return Format(template, item.Event.Title, item.Event.LocalStart, item.Event.LocalEnd) ?? item.Message;
    }

    internal string Greeting(ReminderChatHint hint)
    {
        return Format(hint.Historical ? followUp : upcoming, hint.Title, hint.LocalStart, hint.LocalEnd) ?? hint.Greeting;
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
