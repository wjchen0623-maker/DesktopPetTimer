using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

// A small vector-only thought cloud. Text/outline change once per request, not
// on timer ticks or placement updates; controls remain ordinary keyboard buttons.
internal sealed class ThoughtBubbleView : Viewbox
{
    internal const double NaturalWidth = 216;
    internal const double NaturalHeight = 160;
    private static readonly Random random = new Random();
    internal static readonly ReadOnlyCollection<string> Captions = Array.AsReadOnly(new[] { "思考ing", "头脑风暴", "灵感加载中", "让我想想…", "小脑袋转转", "`(*>﹏<*)′" });
    private static readonly Geometry[] clouds = {
        Shape("M42,102 C23,106 9,93 14,79 C2,64 10,47 25,44 C20,26 37,16 53,22 C60,6 80,3 95,15 C109,3 132,7 141,20 C164,11 186,22 185,39 C205,40 215,60 202,74 C214,93 195,109 177,102 C160,116 139,111 131,104 C115,115 97,111 90,105 C73,116 53,114 42,102 Z"),
        Shape("M36,99 C17,102 6,86 16,73 C2,56 16,37 34,38 C32,18 53,12 68,22 C77,5 103,4 115,18 C132,5 155,13 160,27 C180,18 199,33 194,49 C214,55 214,78 199,85 C202,104 181,113 165,102 C150,115 127,112 118,104 C101,116 80,112 72,104 C59,113 42,112 36,99 Z"),
        Shape("M39,102 C18,104 8,91 15,77 C2,63 11,45 29,43 C24,25 45,13 61,24 C70,6 92,5 108,18 C126,4 149,12 155,26 C177,16 197,29 193,48 C212,50 217,74 201,84 C202,104 182,112 166,102 C151,117 130,111 119,105 C101,117 80,113 70,104 C56,115 43,111 39,102 Z")
    };
    private readonly Path cloud;
    private readonly Grid textArea;
    private readonly TextBlock caption, dots, hint;
    private readonly Button retry;
    private readonly Ellipse near, far;
    private int lastCaption = -1, lastShape = -1, dotCount;
    private bool failed;
    internal string Caption { get { return caption.Text; } }
    internal int ShapeIndex { get { return lastShape; } }
    internal static int ShapeCount { get { return clouds.Length; } }

    internal ThoughtBubbleView(Action retryRequest, Action dismiss, string retryHint = "重新发送这条消息")
    {
        Stretch = Stretch.Uniform; StretchDirection = StretchDirection.DownOnly;
        var ornament = new Canvas { Width = NaturalWidth, Height = NaturalHeight };
        var canvas = new Canvas { Width = NaturalWidth, Height = 144 };
        Child = ornament;
        Brush edge = new SolidColorBrush(Color.FromRgb(215, 111, 147));
        Brush fill = new LinearGradientBrush(Color.FromRgb(54, 33, 48), Color.FromRgb(29, 21, 31), 90);
        // Ears sit behind the cloud; the extra top inset keeps all three cloud
        // variants, their decoration and the close target inside the window.
        // Broad, tangent-continuous curves soften both outer tips and inner ears.
        AddEar(ornament, "M51,44 C48,32 46,20 48,11 C49,6.5 52,6.5 56,8.5 C66,13.5 74,24 78,36 Z",
            "M55,34 C53,27 52,20 53,16 C53.5,13.5 55,13.5 57,14.5 C63,18 68,24 71,31 Z", fill, edge);
        AddEar(ornament, "M165,44 C168,32 170,20 168,11 C167,6.5 164,6.5 160,8.5 C150,13.5 142,24 138,36 Z",
            "M161,34 C163,27 164,20 163,16 C162.5,13.5 161,13.5 159,14.5 C153,18 148,24 145,31 Z", fill, edge);
        var star = new Path { Data = Shape("M58,16 L59.8,19.4 L63.5,20 L60.8,22.6 L61.4,26.3 L58,24.5 L54.6,26.3 L55.2,22.6 L52.5,20 L56.2,19.4 Z"),
            Fill = new SolidColorBrush(Color.FromRgb(230, 153, 179)), IsHitTestVisible = false };
        ornament.Children.Add(star);
        ornament.Children.Add(canvas); Canvas.SetTop(canvas, 16);
        cloud = new Path { Data = clouds[0], Fill = fill, Stroke = edge, StrokeThickness = 1.4,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 7, ShadowDepth = 1, Opacity = .28 } };
        canvas.Children.Add(cloud);
        near = new Ellipse { Width = 15, Height = 10, Fill = fill, Stroke = edge, StrokeThickness = 1.2, IsHitTestVisible = false };
        far = new Ellipse { Width = 7, Height = 5, Fill = fill, Stroke = edge, StrokeThickness = 1, IsHitTestVisible = false };
        canvas.Children.Add(near); canvas.Children.Add(far);
        Canvas.SetTop(near, 119); Canvas.SetTop(far, 135);
        caption = new TextBlock { Width = 164, Height = 26, FontSize = 16, FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(251, 229, 239)) };
        dots = new TextBlock { Text = "· · ·", Width = 136, Height = 24, FontSize = 19, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(230, 153, 179)), IsHitTestVisible = false };
        // Center the caption and dots together inside the cloud body, excluding
        // the ears and trailing bubbles. Footer states reserve their bottom row.
        textArea = new Grid { Width = 164 };
        var textGroup = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textGroup.Children.Add(caption); textGroup.Children.Add(dots); textArea.Children.Add(textGroup);
        Canvas.SetLeft(textArea, 26); canvas.Children.Add(textArea); ArrangeText(false);
        hint = new TextBlock { Width = 152, Height = 20, FontSize = 10.5, TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Color.FromRgb(230, 184, 204)) };
        Canvas.SetLeft(hint, 32); Canvas.SetTop(hint, 80); canvas.Children.Add(hint);
        retry = AddButton(canvas, "重试", retryHint, 145, 43, 77, retryRequest);
        retry.Visibility = Visibility.Collapsed;
        var close = AddButton(ornament, "×", "收起气泡", 146, 24, 9, dismiss);
        close.SetResourceReference(FrameworkElement.StyleProperty, "ThoughtEarClose");
        PointTail(NaturalWidth / 2);
    }

    internal void BeginThought(int shapeIndex = -1, int captionIndex = -1)
    {
        if (shapeIndex < -1 || shapeIndex >= ShapeCount) throw new ArgumentOutOfRangeException("shapeIndex");
        if (captionIndex < -1 || captionIndex >= Captions.Count) throw new ArgumentOutOfRangeException("captionIndex");
        failed = false; ToolTip = null;
        ArrangeText(false);
        hint.Text = ""; hint.Width = 152; Canvas.SetLeft(hint, 32);
        retry.Visibility = Visibility.Collapsed;
        caption.FontSize = 16; dots.FontSize = 19;
        System.Windows.Automation.AutomationProperties.SetHelpText(this, "");
        lastCaption = captionIndex < 0 ? Next(Captions.Count, lastCaption) : captionIndex;
        lastShape = shapeIndex < 0 ? Next(ShapeCount, lastShape) : shapeIndex;
        caption.Text = Captions[lastCaption]; cloud.Data = clouds[lastShape];
        System.Windows.Automation.AutomationProperties.SetName(this, "正在思考：" + caption.Text);
        dotCount = 0; dots.Text = "· · ·";
    }
    internal void Tick(double elapsedSeconds)
    {
        if (failed) return;
        if (elapsedSeconds >= 20)
        {
            ArrangeText(true);
            caption.Text = "这次有点慢…"; dots.FontSize = 15; dots.Text = "(>﹏<)";
            hint.Text = "还在等待模型回复";
        }
        else dots.Text = new string('·', 1 + dotCount++ % 3);
    }
    internal void ShowFailure(string summary, string details)
    {
        failed = true;
        ArrangeText(true);
        caption.FontSize = 15; caption.Text = "呃呃呃~宕机了";
        dots.FontSize = 17; dots.Text = "(×﹏×)";
        hint.Text = summary; hint.Width = 109; Canvas.SetLeft(hint, 26);
        retry.Visibility = Visibility.Visible;
        ToolTip = details;
        System.Windows.Automation.AutomationProperties.SetName(this, caption.Text + " " + dots.Text + " " + summary);
        System.Windows.Automation.AutomationProperties.SetHelpText(this, details ?? "");
    }
    private void ArrangeText(bool footer)
    {
        textArea.Height = footer ? 68 : 92;
        Canvas.SetTop(textArea, footer ? 18 : 14);
    }
    internal void PointTail(double headX)
    {
        double x = headX < 54 ? 41 : headX > 162 ? 166 : 102;
        Canvas.SetLeft(near, x);
        Canvas.SetLeft(far, x + (headX < 54 ? -11 : headX > 162 ? 18 : 9));
    }
    private static int Next(int count, int previous)
    {
        int next = random.Next(previous < 0 ? count : count - 1);
        return previous >= 0 && next >= previous ? next + 1 : next;
    }
    private static Geometry Shape(string data) { Geometry value = Geometry.Parse(data); value.Freeze(); return value; }
    private static void AddEar(Canvas canvas, string outline, string inner, Brush fill, Brush edge)
    {
        canvas.Children.Add(new Path { Data = Shape(outline), Fill = fill, Stroke = edge, StrokeThickness = 1.4, IsHitTestVisible = false });
        canvas.Children.Add(new Path { Data = Shape(inner), Fill = edge, Opacity = .25, IsHitTestVisible = false });
    }
    private static Button AddButton(Canvas canvas, string text, string hint, double left, double width, double top, Action action)
    {
        var button = ChatUi.Button(text, action);
        button.Width = width; button.Height = 24; button.Padding = new Thickness(0); button.Margin = new Thickness(0);
        button.FontSize = 11; button.ToolTip = hint;
        button.SetResourceReference(FrameworkElement.StyleProperty, "ThoughtButton");
        System.Windows.Automation.AutomationProperties.SetName(button, hint);
        Canvas.SetLeft(button, left); Canvas.SetTop(button, top); canvas.Children.Add(button);
        return button;
    }
}
