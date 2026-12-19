using System;

internal static class PetScale
{
    internal const int Minimum = 20;
    internal const int Maximum = 240;
    internal const int Step = 10;
    internal const double BaseWidth = 300;
    internal const double BaseHeight = 440;

    internal static int WheelChange(int delta, ref int remainder)
    {
        if (Math.Sign(remainder) != Math.Sign(delta)) remainder = 0;
        remainder += delta;
        int steps = remainder / 120;
        remainder %= 120;
        return steps * Step;
    }

    internal static int Normalize(double percent)
    {
        if (double.IsNaN(percent) || double.IsInfinity(percent)) return 100;
        percent = Math.Max(Minimum, Math.Min(Maximum, percent));
        return (int)Math.Round(percent / Step, MidpointRounding.AwayFromZero) * Step;
    }
}
