namespace DesktopPetTimer.Mobile;

internal readonly record struct CountdownState(long Generation, long Deadline, bool Alerting)
{
    internal bool Running => Deadline > 0;
    internal long Remaining(long now) => Math.Max(0, Deadline - now);

    internal CountdownState Start(long now, int seconds) => new(Generation + 1, now + seconds * 1000L, false);
    internal CountdownState Stop() => new(Generation + 1, 0, false);

    internal CountdownState Expire(long now, long? expectedGeneration = null) =>
        Running && Remaining(now) == 0 && (expectedGeneration is null || expectedGeneration == Generation)
            ? this with { Deadline = 0, Alerting = true } : this;

    internal CountdownState Acknowledge(long? expectedGeneration = null) =>
        Alerting && (expectedGeneration is null || expectedGeneration == Generation)
            ? this with { Alerting = false } : this;
}
