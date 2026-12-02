using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

// Short authored dialogue and manga marks, independent of the model/chat history.
// This decoration follows the pet's layer and never takes focus or mouse input.
internal sealed class PetActionCueWindow : Window
{
    private readonly Window pet;
    private readonly Func<PetChatAnchor> getAnchor;
    private readonly Func<double> getScale;
    private readonly Canvas canvas = new Canvas();
    private readonly Viewbox speech, anger;
    private readonly TextBlock words;
    private readonly Polygon tail;
    private readonly ScaleTransform pulse = new ScaleTransform(1, 1);
    private bool positioning, closed;
    internal bool HasCaption { get; private set; }
    internal bool HasAnger { get; private set; }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    internal PetActionCueWindow(Window pet, Func<PetChatAnchor> getAnchor, Func<double> getScale)
    {
        this.pet = pet; this.getAnchor = getAnchor; this.getScale = getScale;
        Owner = pet;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Focusable = false; IsHitTestVisible = false;
        Topmost = pet.Topmost;
        Content = canvas;
        var theme = CharacterTheme.Current;
        theme.Attach(Resources);
        Brush accent = theme.Brush("Accent");
        Brush surface = theme.Brush("BubbleFill");
        var panel = new StackPanel { Margin = new Thickness(14, 9, 14, 8) };
        var speaker = new TextBlock { FontSize = 12, Foreground = accent, Margin = new Thickness(0, 0, 0, 5) };
        speaker.SetResourceReference(TextBlock.TextProperty, "CharacterName");
        panel.Children.Add(speaker);
        words = new TextBlock { FontFamily = new FontFamily("Microsoft YaHei UI"), FontSize = 16,
            FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("Ink"), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(words);
        var bubble = new Grid { Width = 232, Height = 92 };
        tail = new Polygon { Fill = surface, Stroke = accent, StrokeThickness = 1.2 };
        bubble.Children.Add(tail);
        bubble.Children.Add(new Border { Height = 82, VerticalAlignment = VerticalAlignment.Top,
            Background = surface, BorderBrush = accent, BorderThickness = new Thickness(1.2), CornerRadius = new CornerRadius(15), Child = panel });
        speech = new Viewbox { Child = bubble, Stretch = Stretch.Fill };
        canvas.Children.Add(speech);
        var mark = new Path { Data = Geometry.Parse("M2,15 Q13,15 13,2 M27,2 Q27,15 38,15 M38,27 Q27,27 27,38 M13,38 Q13,27 2,27"),
            Stroke = theme.Brush("Error"), StrokeThickness = 3.4,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 40, Height = 40, RenderTransform = pulse, RenderTransformOrigin = new Point(.5, .5) };
        var markSpace = new Grid { Width = 48, Height = 48 };
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        markSpace.Children.Add(mark);
        anger = new Viewbox { Child = markSpace, Stretch = Stretch.Fill };
        canvas.Children.Add(anger);
        SourceInitialized += delegate
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20 | 0x80 | 0x08000000);
        };
        pet.LocationChanged += OnMoved;
        pet.SizeChanged += OnSized;
        Closed += delegate
        {
            closed = true;
            pet.LocationChanged -= OnMoved;
            pet.SizeChanged -= OnSized;
            StopPulse();
        };
    }

    internal void SetCue(string caption, bool showAnger)
    {
        HasCaption = !string.IsNullOrEmpty(caption);
        words.Text = caption ?? "";
        speech.Visibility = HasCaption ? Visibility.Visible : Visibility.Collapsed;
        if (HasAnger != showAnger)
        {
            HasAnger = showAnger;
            if (showAnger)
            {
                var animation = new DoubleAnimation(.92, 1.08, TimeSpan.FromMilliseconds(260))
                    { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                pulse.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
                pulse.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
            }
            else StopPulse();
        }
        anger.Visibility = HasAnger ? Visibility.Visible : Visibility.Collapsed;
        RefreshPlacement();
    }

    private void StopPulse()
    {
        pulse.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        pulse.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }

    private void OnMoved(object sender, EventArgs e) { RefreshPlacement(); }
    private void OnSized(object sender, SizeChangedEventArgs e) { RefreshPlacement(); }

    internal void RefreshPlacement()
    {
        if (closed || positioning || (!HasCaption && !HasAnger)) return;
        positioning = true;
        try
        {
            PetChatAnchor anchor = getAnchor();
            Rect work = anchor.WorkArea;
            double scale = getScale();
            // Keep short dialogue readable even at 20%; manga marks scale exactly with the pet.
            double textScale = Math.Max(.8, scale);
            double sw = Math.Min(232 * textScale, work.Width - 16), sh = 92 * textScale;
            double left = anchor.Body.Left - sw + anchor.Body.Width * .1;
            bool onLeft = left >= work.Left + 8;
            double sx = Clamp(onLeft ? left : anchor.Body.Right - anchor.Body.Width * .1, work.Left + 8, work.Right - sw - 8);
            double sy = Clamp(anchor.Head.Y - sh * .6, work.Top + 8, work.Bottom - sh - 8);
            tail.Points = onLeft ? new PointCollection { new Point(185, 79), new Point(201, 79), new Point(201, 91) } :
                new PointCollection { new Point(31, 79), new Point(47, 79), new Point(31, 91) };
            double size = 46 * scale;
            double ax = Clamp(anchor.Head.X + 35 * scale, work.Left + 4, work.Right - size - 4);
            double ay = Clamp(anchor.Head.Y - 68 * scale, work.Top + 4, work.Bottom - size - 4);
            Rect bounds = HasCaption ? new Rect(sx, sy, sw, sh) : new Rect(ax, ay, size, size);
            if (HasAnger) bounds.Union(new Rect(ax, ay, size, size));
            Width = bounds.Width; Height = bounds.Height; Left = bounds.Left; Top = bounds.Top;
            canvas.Width = Width; canvas.Height = Height;
            speech.Width = sw; speech.Height = sh;
            anger.Width = anger.Height = size;
            Canvas.SetLeft(speech, sx - bounds.Left); Canvas.SetTop(speech, sy - bounds.Top);
            Canvas.SetLeft(anger, ax - bounds.Left); Canvas.SetTop(anger, ay - bounds.Top);
        }
        finally { positioning = false; }
    }

    internal void SyncLayer()
    {
        if (closed) return;
        Topmost = pet.Topmost;
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) SetWindowPos(handle, new IntPtr(Topmost ? -1 : 1), 0, 0, 0, 0, 0x213);
    }

    private static double Clamp(double value, double min, double max) { return Math.Max(min, Math.Min(value, max)); }
}
