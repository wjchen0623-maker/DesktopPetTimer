using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

// Coordinates and pivots use the illustrator's 1024 × 1536 canvas, including
// the transparent margins. Each layer is decoded once at native resolution.
internal sealed class PetLayeredMotion
{
    public sealed class Layer
    {
        public string name { get; set; }
        public string file { get; set; }
        public int[] box { get; set; }
        public int[] pivot { get; set; }
        public double axis { get; set; }
        public double[][] keys { get; set; }
    }
    public string rest { get; set; }
    public int duration { get; set; }
    public double[][] contact { get; set; }
    public int[] head { get; set; }
    public Layer[] layers { get; set; }
    private Layer headLayer;
    internal PetPackAssets Assets { get; private set; }

    internal static PetLayeredMotion Load(PetPackAssets assets,string resource,string standing)
    {
        var rig = assets.Json<PetLayeredMotion>(resource);
        PetPackAssets.Require(rig.rest == standing && rig.duration > 0 && rig.duration <= 60000 &&
            rig.layers != null && rig.layers.Length > 0 && rig.layers.Length <= 64,"分层动作的站姿、时长或图层数量无效：" + resource);
        CheckKeys(rig.contact,2,rig.duration);
        PetPackAssets.Require(rig.contact.All(k => k[1]>=0 && k[1]<=1),"站姿混合权重应在 0–1 之间。");
        foreach (var layer in rig.layers)
        {
            PetPackAssets.Require(layer != null && layer.pivot != null && layer.pivot.Length == 2 &&
                layer.box != null && layer.box.Length == 4 && Math.Abs(layer.axis)<=3600,"无效图层：" + resource);
            var b = layer.box;
            PetPackAssets.Require(b[0]>=0 && b[1]>=0 && b[2]<=1024 && b[3]<=1536 && b[0]<b[2] && b[1]<b[3],"图层超出画布：" + layer.file);
            assets.CheckImage(layer.file,b[2]-b[0],b[3]-b[1]);
            CheckKeys(layer.keys,7,rig.duration);
            PetPackAssets.Require(layer.keys.All(k => k[4]>0 && k[5]>0 && k[6]>=0 && k[6]<=1),"图层的缩放或透明度无效：" + layer.file);
        }
        PetPackAssets.Require(rig.head == null || rig.head.Length == 2,"无效的头部锚点。");
        rig.headLayer = rig.layers.FirstOrDefault(layer => layer.name == "head");
        rig.Assets = assets;
        return rig;
    }
    internal static void CheckKeys(double[][] keys,int columns,int duration)
    {
        PetPackAssets.Require(keys != null && keys.Length > 0 && keys.Length <= 4096,"关键帧数量无效。");
        double previous = -1;
        foreach (var key in keys)
        {
            PetPackAssets.Require(key != null && key.Length == columns && key.All(v => Math.Abs(v)<=100000) &&
                key[0] > previous && key[0] <= duration && key[0] == Math.Floor(key[0]),"关键帧时间或数值无效。");
            previous = key[0];
        }
        PetPackAssets.Require(keys[0][0] == 0,"关键帧需要从 0 毫秒开始。");
    }
    internal Point HeadAt(Point fallback, long time)
    {
        if (headLayer == null || head == null) return fallback;
        Point p = Transform(headLayer, time).Transform(new Point(head[0], head[1]));
        return new Point(p.X / 1024, p.Y / 1536);
    }
    // Shared limited tangents keep the joint moving through intermediate keys.
    internal static double Value(double[][] keys, long time, int column)
    {
        int end = 0;
        while (end < keys.Length && keys[end][0] <= time) end++;
        if (end == 0) return keys[0][column];
        if (end == keys.Length) return keys[end - 1][column];
        double[] a = keys[end - 1], b = keys[end];
        double t = (time - a[0]) / (b[0] - a[0]);
        double m0 = end > 1 ? Tangent(keys[end-2],a,b,column) : 0;
        double m1 = end + 1 < keys.Length ? Tangent(a,b,keys[end+1],column) : 0;
        return a[column] + (b[column]-a[column])*PetPoseMotion.Smooth(t) +
            (b[0]-a[0])*t*(1-t)*((1-t)*m0 - t*m1);
    }
    private static double Tangent(double[] a, double[] b, double[] c, int i)
    {
        double l = (b[i]-a[i])/(b[0]-a[0]), r = (c[i]-b[i])/(c[0]-b[0]);
        return l*r <= 0 ? 0 : 2*l*r/(l+r);
    }
    internal static Matrix Transform(Layer layer, long time)
    {
        var matrix = Matrix.Identity;
        matrix.Translate(-layer.pivot[0], -layer.pivot[1]);
        matrix.Rotate(-layer.axis);
        matrix.Scale(Value(layer.keys,time,4), Value(layer.keys,time,5));
        matrix.Rotate(layer.axis + Value(layer.keys,time,3));
        matrix.Translate(Value(layer.keys,time,1), Value(layer.keys,time,2));
        return matrix;
    }
}

internal sealed class PetLayeredDrawing
{
    internal readonly PetLayeredMotion Rig;
    private readonly DrawingGroup[] groups;
    private readonly MatrixTransform[] transforms;
    private readonly DrawingImage drawing;
    private readonly ImageBrush standing;

    internal PetLayeredDrawing(PetLayeredMotion rig)
    {
        Rig = rig;
        groups = new DrawingGroup[rig.layers.Length];
        transforms = new MatrixTransform[groups.Length];
        var bounds = new RectangleGeometry(new Rect(0,0,1024,1536));
        var root = new DrawingGroup { ClipGeometry = bounds };
        root.Children.Add(new GeometryDrawing(Brushes.Transparent, null, bounds));
        for (int i = 0; i < groups.Length; i++)
        {
            var layer = rig.layers[i]; var box = layer.box;
            var destination = new Rect(box[0],box[1],box[2]-box[0],box[3]-box[1]);
            transforms[i] = new MatrixTransform();
            groups[i] = new DrawingGroup { Transform = transforms[i] };
            groups[i].Children.Add(new ImageDrawing(rig.Assets.Image(layer.file), destination));
            root.Children.Add(groups[i]);
        }
        drawing = new DrawingImage(root);
        standing = new ImageBrush(rig.Assets.Image(rig.rest)) { Stretch = Stretch.Fill };
        standing.Freeze();
    }
    internal void Show(long time, Image sprite, PetCrossFadeEffect transition)
    {
        for (int i = 0; i < groups.Length; i++)
        {
            var layer = Rig.layers[i];
            transforms[i].Matrix = PetLayeredMotion.Transform(layer,time);
            groups[i].Opacity = PetLayeredMotion.Value(layer.keys,time,6);
        }
        double amount = PetLayeredMotion.Value(Rig.contact,time,1);
        if (amount < 1) { transition.Previous = standing; transition.Amount = amount; }
        else transition.Reset();
        sprite.Source = drawing;
    }
}
