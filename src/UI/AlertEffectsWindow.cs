using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal sealed class AlertEffectsWindow : Window
{
    private readonly Canvas canvas = new Canvas { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly ScaleTransform scaleTransform = new ScaleTransform(1, 1);
    private readonly List<Particle> particles = new List<Particle>();
    private readonly DispatcherTimer timer = new DispatcherTimer();
    private readonly Stopwatch clock = new Stopwatch();
    private readonly Random random = new Random();
    private readonly Window pet;
    private readonly Func<Rect> petBounds;
    private readonly Func<double> petScale;
    private readonly PetAlertEffect effect;
    private readonly PetOutline outline;
    private readonly BitmapSource rabbit;
    private double nextEmission;
    private const int BurstCount = 18;
    // Covers standoff + maximum travel + half the diagonal of the largest 56-DIP motif.
    private const double EffectMargin = 204;
    private Rect anchor = Rect.Empty;
    private bool stopped;

    private sealed class Particle
    {
        internal FrameworkElement Visual;
        internal RotateTransform Rotation;
        internal TranslateTransform Translation;
        internal double Born, Lifetime, X, Y, Vx, Vy, Spin;
    }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);

    internal AlertEffectsWindow(Window pet, Func<Rect> petBounds, PetAlertEffect effect, Func<double> petScale, PetOutline outline)
    {
        if (outline == null) throw new ArgumentNullException("outline");
        this.pet = pet;
        this.petBounds = petBounds;
        this.petScale = petScale;
        this.effect = effect;
        this.outline = outline;
        Owner = pet;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        Focusable = false;
        Content = canvas;
        canvas.RenderTransform = scaleTransform;
        if (effect.motion == "rabbits") rabbit = AppResources.Image(effect.image, 256);
        SourceInitialized += delegate
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            // The decoration neither takes focus nor intercepts mouse input.
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20 | 0x80 | 0x08000000);
        };
        pet.LocationChanged += FollowPet;
        pet.SizeChanged += FollowPetSize;
        UpdateBounds();
        timer.Interval = TimeSpan.FromMilliseconds(33);
        timer.Tick += Tick;
        Loaded += delegate { clock.Start(); timer.Start(); Tick(null, EventArgs.Empty); };
        Closed += delegate
        {
            stopped = true;
            timer.Stop();
            clock.Stop();
            pet.LocationChanged -= FollowPet;
            pet.SizeChanged -= FollowPetSize;
            particles.Clear();
            canvas.Children.Clear();
        };
    }

    private void FollowPet(object sender, EventArgs e) { UpdateBounds(); }
    private void FollowPetSize(object sender, SizeChangedEventArgs e) { UpdateBounds(); }

    private void UpdateBounds()
    {
        Rect body = petBounds();
        double scale = petScale == null ? 1 : petScale();
        scaleTransform.ScaleX = scaleTransform.ScaleY = scale;
        Width = pet.Width + 2 * EffectMargin * scale;
        Height = pet.Height + 2 * EffectMargin * scale;
        // Keep the effect on the monitor that currently contains the pet.
        var display = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(pet).Handle).WorkingArea;
        var source = PresentationSource.FromVisual(pet);
        Matrix fromDevice = source == null ? Matrix.Identity : source.CompositionTarget.TransformFromDevice;
        Point topLeft = fromDevice.Transform(new Point(display.Left, display.Top));
        Point bottomRight = fromDevice.Transform(new Point(display.Right, display.Bottom));
        Width = Math.Min(Width, bottomRight.X - topLeft.X);
        Height = Math.Min(Height, bottomRight.Y - topLeft.Y);
        Left = Math.Max(topLeft.X, Math.Min(pet.Left - EffectMargin * scale, bottomRight.X - Width));
        Top = Math.Max(topLeft.Y, Math.Min(pet.Top - EffectMargin * scale, bottomRight.Y - Height));
        // Animate in 100% coordinates, then scale the entire effect, including its travel distance.
        canvas.Width = Width / scale;
        canvas.Height = Height / scale;
        Rect previous = anchor;
        anchor = new Rect((pet.Left - Left) / scale + body.X, (pet.Top - Top) / scale + body.Y, body.Width, body.Height);
        if (!previous.IsEmpty)
        {
            foreach (Particle particle in particles)
            {
                particle.X += anchor.X - previous.X;
                particle.Y += anchor.Y - previous.Y;
            }
        }
    }

    private void Tick(object sender, EventArgs args)
    {
        if (stopped) return;
        double now = clock.Elapsed.TotalSeconds;
        if (now >= nextEmission)
        {
            Emit(now);
            nextEmission = now + 2.8;
        }
        for (int i = particles.Count - 1; i >= 0; i--)
        {
            Particle p = particles[i];
            double age = now - p.Born;
            if (age >= p.Lifetime)
            {
                canvas.Children.Remove(p.Visual);
                particles.RemoveAt(i);
                continue;
            }
            // Clip at the monitor edge without changing the trajectory.
            p.Translation.X = p.X + p.Vx * age;
            p.Translation.Y = p.Y + p.Vy * age;
            p.Rotation.Angle = p.Spin * age;
            p.Visual.Opacity = Math.Min(1, age * 7) * Math.Min(1, (p.Lifetime - age) * 2);
        }
    }

    private void Emit(double now)
    {
        double offset = random.NextDouble();
        for (int index = 0; index < BurstCount; index++)
        {
            FrameworkElement visual;
            if (effect.motion == "cards") visual = MakeCard(index);
            else if (effect.motion == "rabbits")
                visual = new Image { Source = rabbit, Width = 44, Height = 52, Stretch = Stretch.Uniform };
            else
                visual = new Image { Source = effect.Sprite, Width = effect.size, Height = effect.size };

            var rotation = new RotateTransform();
            var translation = new TranslateTransform();
            var transforms = new TransformGroup();
            transforms.Children.Add(rotation);
            transforms.Children.Add(translation);
            visual.RenderTransform = transforms;
            Canvas.SetLeft(visual, 0);
            Canvas.SetTop(visual, 0);
            visual.RenderTransformOrigin = new Point(0.5, 0.5);
            visual.IsHitTestVisible = false;
            Vector outward;
            Point edge = outline.Sample((index + offset) / BurstCount, out outward);
            double speed = 45 + random.NextDouble() * 15;
            var particle = new Particle
            {
                Visual = visual,
                Rotation = rotation,
                Translation = translation,
                Born = now,
                Lifetime = 2.4,
                X = anchor.X + edge.X * anchor.Width + outward.X * 18 - visual.Width / 2,
                Y = anchor.Y + edge.Y * anchor.Height + outward.Y * 18 - visual.Height / 2,
                Vx = outward.X * speed,
                Vy = outward.Y * speed,
                Spin = random.Next(-110, 111)
            };
            particles.Add(particle);
            canvas.Children.Add(visual);
        }
    }

    private FrameworkElement MakeCard(int index)
    {
        var face = new StackPanel { Margin = new Thickness(3, 0, 3, 0) };
        Brush ink = index % 2 == 0 ? Brushes.Crimson : Brushes.Black;
        face.Children.Add(new TextBlock { Text = "A", FontSize = 10, Foreground = ink });
        face.Children.Add(new TextBlock { Text = effect.suits[index % effect.suits.Length], FontSize = 18, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center });
        return new Border
        {
            Width = 30,
            Height = 43,
            CornerRadius = new CornerRadius(3),
            Background = Brushes.FloralWhite,
            BorderBrush = Brushes.IndianRed,
            BorderThickness = new Thickness(1),
            Child = face
        };
    }
}
