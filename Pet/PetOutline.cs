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

    internal PetOutline(BitmapSource image)
    {
        var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight, stride = w * 4;
        var pixels = new byte[stride * h];
        bitmap.CopyPixels(pixels, stride, 0);
        var left = new List<Point>();
        var right = new List<Point>();
        // Ignore the translucent glow surrounding the original artwork.
        for (int y = 0; y < h; y += 4)
        {
            int first = -1, last = -1;
            for (int x = 0; x < w; x++)
                if (pixels[y * stride + x * 4 + 3] >= 224)
                { if (first < 0) first = x; last = x; }
            if (first >= 0) { left.Add(new Point(first, y)); right.Add(new Point(last, y)); }
        }
        if (left.Count < 2) throw new ArgumentException("立绘没有可用的透明轮廓。", "image");
        right.Reverse();
        left.AddRange(right);
        points = left.ToArray();
        distances = new double[points.Length + 1];
        for (int i = 0; i < points.Length; i++)
            distances[i + 1] = distances[i] + (points[(i + 1) % points.Length] - points[i]).Length;
        length = distances[points.Length];
        width = w; height = h;
    }

    internal Point Sample(double fraction, out Vector outward)
    {
        double distance = (fraction - Math.Floor(fraction)) * length;
        Point point = At(distance);
        // A wider tangent avoids noisy normals at individual hair pixels.
        Vector tangent = At(distance + 18) - At(distance - 18);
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
