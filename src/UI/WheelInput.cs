using System;

internal static class WheelInput
{
    // Windows can deliver fractional notches or several notches in a single event.
    internal static int Steps(int delta, ref int remainder)
    {
        if (Math.Sign(remainder) != Math.Sign(delta)) remainder = 0;
        remainder += delta;
        int steps = remainder / 120;
        remainder %= 120;
        return steps;
    }
}
