using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Cached alpha outline, sampled by arc length so the feet get emissions too.
// Coordinates are normalized to the artwork; no image scanning during animation.
internal sealed class PetOutline
{
    private readonly Point[] points;
    private readonly double[] distances;
    private readonly double width, height, length;

    internal PetOutline(BitmapSource image, bool requireOpaque = false)
    {
        var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight, stride = w * 4;
        var pixels = new byte[stride * h];
        bitmap.CopyPixels(pixels, stride, 0);
        // Ignore translucent decoration, but retain the art in a translucent custom pack.
        points = Envelope(pixels, w, h, 224, 4);
        if (points.Length < 3)
        {
            if (requireOpaque && points.Length == 0) throw new ArgumentException("立绘没有可用的透明轮廓。", "image");
            points = Envelope(pixels, w, h, 1, 1);
        }
        if (points.Length < 3)
            points = new[] { new Point(0, 0), new Point(0, h), new Point(w, h), new Point(w, 0) };
        distances = new double[points.Length + 1];
        for (int i = 0; i < points.Length; i++)
            distances[i + 1] = distances[i] + (points[(i + 1) % points.Length] - points[i]).Length;
        length = distances[points.Length];
        width = w; height = h;
    }

    private static Point[] Envelope(byte[] pixels, int w, int h, byte alpha, int step)
    {
        var left = new List<Point>();
        var right = new List<Point>();
        for (int y = 0; y < h; y += step)
        {
            int first = -1, last = -1;
            for (int x = 0; x < w; x++)
            {
                if (pixels[(y * w + x) * 4 + 3] < alpha) continue;
                if (first < 0) first = x;
                last = x;
            }
            if (first < 0) continue;
            AddEdge(left, new Point(first, y), -1);
            AddEdge(right, new Point(last, y), 1);
        }
        if (left.Count < 2) return new Point[0];
        // Join the two sides into a convex silhouette. Its normals cannot point back
        // through a neighbouring sleeve, wing or leg when the pose has a deep notch.
        for (int i = right.Count - 1; i >= 0; i--)
            if (right[i] != left[left.Count - 1] && right[i] != left[0]) left.Add(right[i]);
        return left.ToArray();
    }

    private static void AddEdge(List<Point> chain, Point next, int turn)
    {
        while (chain.Count >= 2)
        {
            int last = chain.Count - 1;
            if (turn * Vector.CrossProduct(chain[last] - chain[last - 1], next - chain[last]) > 0) break;
            chain.RemoveAt(last);
        }
        chain.Add(next);
    }

    internal Point Sample(double fraction, out Vector outward)
    {
        double distance = (fraction - Math.Floor(fraction)) * length;
        Point point = At(distance);
        // A wider tangent avoids noisy normals at individual hair pixels.
        double span = Math.Min(18, length / 8);
        Vector tangent = At(distance + span) - At(distance - span);
        outward = new Vector(-tangent.Y, tangent.X);
        if (outward.LengthSquared < 0.001) outward = new Vector(point.X - width / 2, point.Y - height / 2);
        outward.Normalize();
        return new Point(point.X / width, point.Y / height);
    }

    private Point At(double distance)
    {
        distance = (distance % length + length) % length;
        int index = Array.BinarySearch(distances, distance);
        if (index < 0) index = ~index - 1;
        index = Math.Min(index, points.Length - 1);
        double segment = distances[index + 1] - distances[index];
        return points[index] + (points[(index + 1) % points.Length] - points[index]) *
            (segment <= 0 ? 0 : (distance - distances[index]) / segment);
    }
}
