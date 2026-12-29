using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

// A small 2D mesh over the original texture. Drawing objects and source triangles
// are reused; only affine transforms change while playing. No per-frame bitmaps.
internal sealed class PetPoseRenderer
{
    private const int Columns = 12, Rows = 20;
    private readonly DrawingGroup back = new DrawingGroup(), front = new DrawingGroup();
    private readonly ImageDrawing backImage = new ImageDrawing(), frontImage = new ImageDrawing();
    private readonly DrawingImage drawing;
    private readonly ImageBrush previousBrush;
    private readonly Point[] points;
    private readonly Point[] moved, previous;
    private readonly int[] indices;
    private readonly Matrix[] inverses;
    private readonly MatrixTransform[] backTransforms, frontTransforms;
    internal bool IsVisible { get; private set; }
    private PetLayeredDrawing layers;

    internal PetPoseRenderer()
    {
        var bounds = new Rect(0, 0, 1024, 1536);
        backImage.Rect = frontImage.Rect = bounds;
        points = new Point[(Columns + 1) * (Rows + 1)];
        moved = new Point[points.Length]; previous = new Point[points.Length];
        indices = new int[Columns * Rows * 6];
        int n = 0;
        for (int y = 0; y <= Rows; y++) for (int x = 0; x <= Columns; x++)
        {
            int a = y * (Columns + 1) + x;
            points[a] = new Point(x * 1024.0 / Columns, y * 1536.0 / Rows);
            if (x == Columns || y == Rows) continue;
            int b = a + 1, c = a + Columns + 1, d = c + 1;
            indices[n++] = a; indices[n++] = b; indices[n++] = c;
            indices[n++] = b; indices[n++] = d; indices[n++] = c;
        }
        int count = indices.Length / 3;
        inverses = new Matrix[count]; backTransforms = new MatrixTransform[count]; frontTransforms = new MatrixTransform[count];
        for (int i = 0; i < count; i++)
        {
            Point a = points[indices[i * 3]], b = points[indices[i * 3 + 1]], c = points[indices[i * 3 + 2]];
            Matrix inverse = Basis(a, b, c); inverse.Invert(); inverses[i] = inverse;
            var geometry = new StreamGeometry();
            using (var context = geometry.Open()) { context.BeginFigure(a, true, true); context.LineTo(b, true, false); context.LineTo(c, true, false); }
            geometry.Freeze();
            backTransforms[i] = AddTriangle(back, backImage, geometry);
            frontTransforms[i] = AddTriangle(front, frontImage, geometry);
        }
        drawing = new DrawingImage(Bounded(front, bounds));
        previousBrush = new ImageBrush(new DrawingImage(Bounded(back, bounds))) { Stretch = Stretch.Fill };
    }

    private static DrawingGroup Bounded(DrawingGroup content, Rect bounds)
    {
        var root = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
        root.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(bounds)));
        root.Children.Add(content); return root;
    }

    private static MatrixTransform AddTriangle(DrawingGroup parent, ImageDrawing image, Geometry clip)
    {
        var transform = new MatrixTransform();
        var triangle = new DrawingGroup { ClipGeometry = clip, Transform = transform };
        RenderOptions.SetEdgeMode(triangle, EdgeMode.Aliased);
        triangle.Children.Add(image); parent.Children.Add(triangle); return transform;
    }
    private static Matrix Basis(Point a, Point b, Point c)
    { return new Matrix(b.X - a.X, b.Y - a.Y, c.X - a.X, c.Y - a.Y, a.X, a.Y); }

    internal void Show(PetAnimationFrame frame, Image sprite, PetCrossFadeEffect transition)
    {
        if (frame.Layers != null)
        {
            if (layers == null || layers.Rig != frame.Layers) layers = new PetLayeredDrawing(frame.Layers);
            layers.Show(frame.LayerTime, sprite, transition);
            IsVisible = true;
            return;
        }
        bool hasPrevious = frame.PreviousImage != null && frame.PreviousImage != frame.Image;
        bool showPrevious = hasPrevious && frame.Blend <= 0;
        bool blending = hasPrevious && frame.Blend > 0 && frame.Blend < 1;
        frontImage.ImageSource = showPrevious ? frame.PreviousImage : frame.Image;
        backImage.ImageSource = blending ? frame.PreviousImage : null;
        if (blending) { transition.Previous = previousBrush; transition.Amount = frame.Blend; }
        else transition.Reset();
        MapPoints(frame, showPrevious, moved);
        if (blending) MapPoints(frame, true, previous);
        for (int i = 0; i < inverses.Length; i++)
        {
            if (blending) backTransforms[i].Matrix = TriangleMatrix(previous, i);
            frontTransforms[i].Matrix = TriangleMatrix(moved, i);
        }
        sprite.Source = drawing; IsVisible = true;
    }
    private Matrix TriangleMatrix(Point[] moved, int i)
    {
        return Matrix.Multiply(inverses[i], Basis(moved[indices[i * 3]], moved[indices[i * 3 + 1]], moved[indices[i * 3 + 2]]));
    }
    private void MapPoints(PetAnimationFrame frame, bool usePrevious, Point[] moved)
    {
        bool isRest = frame.ImageIsRest != usePrevious;
        double weight = usePrevious ? frame.PoseProgress : 1 - frame.PoseProgress;
        for (int i = 0; i < points.Length; i++)
        {
            Point p = new Point(points[i].X / 1024, points[i].Y / 1536);
            if (frame.Alignment != null) p = frame.Alignment.Map(p, isRest, weight);
            p = frame.Motion.Map(p);
            moved[i] = new Point(p.X * 1024, p.Y * 1536);
        }
    }
    internal void ReleaseLayers() { layers = null; }

    internal void Hide()
    {
        IsVisible = false; backImage.ImageSource = frontImage.ImageSource = null;
    }
}
