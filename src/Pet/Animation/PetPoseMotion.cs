using System;
using System.Windows;

// Authored joint motions in original-art pixels, shared by artwork and anchors.
internal sealed class PetPoseMotion
{
    internal double X, Y, Foot, Wave, Hair, Emphasis;
    internal static readonly PetPoseMotion Rest = new PetPoseMotion();
    internal static PetPoseMotion Tangent(PetPoseMotion a, PetPoseMotion b, PetPoseMotion c, int before, int after)
    {
        return new PetPoseMotion {
            X = Slope(a.X, b.X, c.X, before, after), Y = Slope(a.Y, b.Y, c.Y, before, after),
            Foot = Slope(a.Foot, b.Foot, c.Foot, before, after), Wave = Slope(a.Wave, b.Wave, c.Wave, before, after),
            Hair = Slope(a.Hair, b.Hair, c.Hair, before, after), Emphasis = Slope(a.Emphasis, b.Emphasis, c.Emphasis, before, after)
        };
    }

    // A shared, limited tangent carries motion through a key without overshoot.
    private static double Slope(double a, double b, double c, int before, int after)
    {
        double incoming = (b - a) / before, outgoing = (c - b) / after;
        return incoming * outgoing <= 0 ? 0 : 2 * incoming * outgoing / (incoming + outgoing);
    }

    internal static PetPoseMotion Interpolate(PetPoseMotion a, PetPoseMotion b, PetPoseMotion inSlope,
        PetPoseMotion outSlope, int duration, double phase)
    {
        double blend = Smooth(phase);
        double start = phase * (1 - phase) * (1 - phase) * duration;
        double end = -phase * phase * (1 - phase) * duration;
        return new PetPoseMotion {
            X = Lerp(a.X, b.X, blend) + start * inSlope.X + end * outSlope.X,
            Y = Lerp(a.Y, b.Y, blend) + start * inSlope.Y + end * outSlope.Y,
            Foot = Lerp(a.Foot, b.Foot, blend) + start * inSlope.Foot + end * outSlope.Foot,
            Wave = Lerp(a.Wave, b.Wave, blend) + start * inSlope.Wave + end * outSlope.Wave,
            Hair = Lerp(a.Hair, b.Hair, blend) + start * inSlope.Hair + end * outSlope.Hair,
            Emphasis = Lerp(a.Emphasis, b.Emphasis, blend) + start * inSlope.Emphasis + end * outSlope.Emphasis
        };
    }
    internal Point Map(Point normalized)
    {
        double x = normalized.X * 1024, y = normalized.Y * 1536;
        double upper = 1 - Smooth((y - 780) / 650);
        double dx = X * upper, dy = Y * upper;
        double hair = Smooth((Math.Abs(x - 512) - 220) / 180) * Smooth((y - 200) / 180) * (1 - Smooth((y - 800) / 230));
        dx += Hair * hair;
        double leg = (1 - Smooth((x - 450) / 70)) * Smooth((y - 800) / 330);
        dy -= Foot * leg; dx += Foot * .12 * leg;
        if (Wave != 0)
        {
            double weight = (1 - Smooth((x - 350) / 90)) * (1 - Smooth((y - 340) / 80));
            double angle = Wave * Math.PI / 180 * weight;
            double px = x - 310, py = y - 355;
            dx += px * (Math.Cos(angle) - 1) - py * Math.Sin(angle);
            dy += px * Math.Sin(angle) + py * (Math.Cos(angle) - 1);
        }
        if (Emphasis != 0)
        {
            double ax = (x - 355) / 85, ay = (y - 330) / 110, bx = (x - 670) / 75, by = (y - 370) / 95;
            dy -= Emphasis * (Math.Exp(-ax * ax - ay * ay) + Math.Exp(-bx * bx - by * by));
        }
        return new Point((x + dx) / 1024, (y + dy) / 1536);
    }
    internal Rect Map(Rect rect) { return new Rect(Map(rect.TopLeft), Map(rect.BottomRight)); }
    internal static double Smooth(double t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }
    internal static double Lerp(double a, double b, double t) { return a + (b - a) * t; }
}
