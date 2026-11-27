using System;
using System.Windows;

// Authored joint motions in original-art pixels, shared by artwork and anchors.
internal sealed class PetPoseMotion
{
    internal double X, Y, Foot, Wave, Hair, Emphasis;
    internal static readonly PetPoseMotion Rest = new PetPoseMotion();
    internal static PetPoseMotion Mix(PetPoseMotion a, PetPoseMotion b, double t)
    {
        return new PetPoseMotion { X = Lerp(a.X, b.X, t), Y = Lerp(a.Y, b.Y, t),
            Foot = Lerp(a.Foot, b.Foot, t), Wave = Lerp(a.Wave, b.Wave, t),
            Hair = Lerp(a.Hair, b.Hair, t), Emphasis = Lerp(a.Emphasis, b.Emphasis, t) };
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
