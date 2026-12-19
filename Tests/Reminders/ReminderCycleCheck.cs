using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class ReminderCycleCheck
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;
    private static readonly DateTime First = new DateTime(2027,1,31,23,45,0);

    [STAThread]
    private static void Main()
    {
        Calendar();
        Console.WriteLine("ReminderCycleCheck passed");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static ReminderEvent Sample(int unit = 1, int every = 1, int total = 0)
    {
        return new ReminderEvent {
            Id = Guid.NewGuid().ToString("N"), Title = "夜间观测", Level = ReminderLevel.AtTime,
            LocalStart = First, LocalEnd = First.AddHours(1), LocalRemindAt = First.AddMinutes(20),
            Recurrence = ReminderRecurrence.Start(First,unit,every,total),
            Important = true, AllowModelGreeting = true
        };
    }

    private static void Calendar()
    {
        var evt = Sample(3,1,3);
        evt.Muted = evt.UpcomingMentioned = true;
        evt.Status = ReminderStatus.Done;
        evt.PendingCard = ReminderOccurrenceKind.Ask;
        evt.LastFiredUtcTicks = evt.LastAskUtcTicks = evt.SnoozeUntilUtcTicks = First.Ticks;
        var feb = evt.Recurrence.Next(evt);
        var mar = feb.Recurrence.Next(feb);
        Require(feb.LocalStart == First.AddDays(28) && mar.LocalStart == First.AddMonths(2) &&
            feb.LocalRemindAt == new DateTime(2027,3,1,0,5,0) && feb.LocalEnd == feb.LocalStart.AddHours(1),
            "short month and overnight");
        Require(mar.Recurrence.Next(mar) == null && mar.Recurrence.Number == 3 && feb.Id != evt.Id &&
            feb.Id == evt.Recurrence.Next(evt).Id && feb.Recurrence.Key == evt.Recurrence.Key, "stable finite series");
        Require(feb.Important && feb.AllowModelGreeting && !feb.UpcomingMentioned && !feb.Muted &&
            feb.Status == ReminderStatus.Pending && feb.PendingCard == null && feb.LastFiredUtcTicks == 0 &&
            feb.LastAskUtcTicks == 0 && feb.SnoozeUntilUtcTicks == 0, "clean progress");
        Require(evt.Recurrence.NextDate(First.AddYears(1)).Value.Day == 29 &&
            Sample(1,2).Recurrence.NextDate(First) == First.AddDays(2) &&
            Sample(2,2).Recurrence.NextDate(First.AddMonths(11)) == First.AddMonths(11).AddDays(14), "intervals");
        var record = ReminderStore.ReminderRecord.FromEvent(feb);
        Require(record.ToEvent().Recurrence.Next(feb).Id == mar.Id &&
            ReminderStore.LevelDetail(feb).Contains("每月"), "record and mirror");
        var clone = feb.Clone();
        clone.Recurrence.Closed = true;
        Require(!clone.Recurrence.HasNext && feb.Recurrence.HasNext, "independent clone");
        record.Recurrence.Every = 0;
        Require(record.ToEvent() == null && Sample(1,366).Validate(First.AddDays(-1)) != null &&
            Sample(3).Recurrence.NextDate(DateTime.MaxValue) == null, "invalid rule");
        record.Recurrence = null;
        Require(record.ToEvent().Recurrence == null, "legacy event");
    }
}
