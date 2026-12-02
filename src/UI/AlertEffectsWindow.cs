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
    private double nextOrbitPhase;
    private bool fanOnRight;
    private const double OrbitSpeed = 1.05;
    private Rect anchor = Rect.Empty;
    private bool stopped;

    private sealed class Particle
    {
        internal FrameworkElement Visual;
        internal RotateTransform Rotation;
        internal TranslateTransform Translation;
        internal double Born, Lifetime, X, Y, Vx, Vy, Spin, Floor, Phase;
    }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);

    internal AlertEffectsWindow(Window pet, Func<Rect> petBounds, PetAlertEffect effect, Func<double> petScale = null, PetOutline outline = null)
    {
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
        Width = pet.Width + 280 * scale;
        Height = pet.Height + 200 * scale;
        // Keep the effect on the monitor that currently contains the pet.
        var display = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(pet).Handle).WorkingArea;
        var source = PresentationSource.FromVisual(pet);
        Matrix fromDevice = source == null ? Matrix.Identity : source.CompositionTarget.TransformFromDevice;
        Point topLeft = fromDevice.Transform(new Point(display.Left, display.Top));
        Point bottomRight = fromDevice.Transform(new Point(display.Right, display.Bottom));
        Width = Math.Min(Width, bottomRight.X - topLeft.X);
        Height = Math.Min(Height, bottomRight.Y - topLeft.Y);
        Left = Math.Max(topLeft.X, Math.Min(pet.Left - 140 * scale, bottomRight.X - Width));
        Top = Math.Max(topLeft.Y, Math.Min(pet.Top - 100 * scale, bottomRight.Y - Height));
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
                particle.Floor += anchor.Y - previous.Y;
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
            nextEmission = now + (effect.motion == "cards" ? 2.8 : effect.motion == "fan" ? 1.25 : 0.38);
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
            double x = p.X + p.Vx * age;
            double y = p.Y + p.Vy * age;
            if (effect.motion == "rabbits")
            {
                y = p.Y + 150 * age * age;
                double landing = Math.Sqrt(Math.Max(0, (p.Floor - p.Y) / 150));
                if (age >= landing)
                {
                    double afterLanding = age - landing;
                    y = p.Floor - Math.Abs(Math.Sin(afterLanding * 9)) * 14 * Math.Exp(-afterLanding * 4);
                    x = p.X + p.Vx * landing;
                }
            }
            else if (effect.motion == "cards") { if (outline == null) y += 28 * age * age; }
            else if (effect.motion == "orbit")
            {
                double angle = p.Phase + age * OrbitSpeed;
                double left = Math.Max(0, anchor.Left - 32), right = Math.Min(canvas.Width, anchor.Right + 32) - p.Visual.Width;
                double top = Math.Max(0, anchor.Top - 20), bottom = Math.Min(canvas.Height, anchor.Bottom + 20) - p.Visual.Height;
                x = left + (right - left) * (1 + Math.Cos(angle)) / 2;
                y = top + (bottom - top) * (1 + Math.Sin(angle)) / 2;
            }
            else if (effect.motion == "fan")
            {
                double t = age / p.Lifetime;
                double spread = 1 - (1 - t) * (1 - t);
                x = p.X + p.Vx * spread;
                y = p.Y + p.Vy * spread + 16 * t * t;
            }
            else x += (effect.motion == "rise" ? 11 : 23) * Math.Sin(p.Phase + age * 2.4);
            // Render transforms do not invalidate the canvas layout on every animation frame.
            bool outwardCards = effect.motion == "cards" && outline != null;
            // Outward cards leave the visible area naturally instead of piling up at its edges.
            p.Translation.X = outwardCards ? x : Math.Max(0, Math.Min(canvas.Width - p.Visual.Width, x));
            p.Translation.Y = outwardCards ? y : Math.Max(0, Math.Min(canvas.Height - p.Visual.Height, y));
            p.Rotation.Angle = p.Spin * age + (effect.motion == "fall" ? 25 * Math.Sin(p.Phase + age * 3) : 0);
            p.Visual.Opacity = Math.Min(1, age * 7) * Math.Min(1, (p.Lifetime - age) * 2);
        }
    }

    private void Emit(double now)
    {
        int count = effect.motion == "cards" ? (outline == null ? 12 : 18) : 1;
        if (effect.motion == "fan")
        {
            count = 5;
            fanOnRight = !fanOnRight;
            // Send the whole fan towards the open side when the pet touches a screen edge.
            if (anchor.Left < 45) fanOnRight = true;
            else if (canvas.Width - anchor.Right < 45) fanOnRight = false;
        }
        double offset = random.NextDouble();
        for (int index = 0; index < count && particles.Count < 40; index++)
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
            var particle = new Particle
            {
                Visual = visual,
                Rotation = rotation,
                Translation = translation,
                Born = now,
                Lifetime = effect.motion == "rabbits" ? 4.2 : (effect.motion == "cards" ? 2.4 : 3.6),
                X = anchor.X + anchor.Width / 2 - visual.Width / 2,
                Y = anchor.Y + anchor.Height * 0.45,
                Spin = random.Next(-110, 111),
                Phase = random.NextDouble() * Math.PI * 2
            };
            if (effect.motion == "cards")
            {
                if (outline != null)
                {
                    Vector outward;
                    Point edge = outline.Sample((index + offset) / count, out outward);
                    particle.X = anchor.X + edge.X * anchor.Width + outward.X * 18 - visual.Width / 2;
                    particle.Y = anchor.Y + edge.Y * anchor.Height + outward.Y * 18 - visual.Height / 2;
                    double speed = 45 + random.NextDouble() * 15;
                    particle.Vx = outward.X * speed;
                    particle.Vy = outward.Y * speed;
                }
                else
                {
                    double angle = index * Math.PI * 2 / count;
                    particle.Vx = Math.Cos(angle) * 88;
                    particle.Vy = Math.Sin(angle) * 88 - 25;
                }
            }
            else if (effect.motion == "rabbits")
            {
                particle.X = anchor.X + random.NextDouble() * Math.Max(1, anchor.Width - 44);
                particle.Y = Math.Max(0, anchor.Y - 72);
                particle.Floor = Math.Min(canvas.Height - 52, anchor.Bottom - 46);
                particle.Vx = random.Next(-12, 13);
                particle.Spin = random.Next(-8, 9);
            }
            else if (effect.motion == "fan")
            {
                double direction = fanOnRight ? 1 : -1;
                double angle = (index - (count - 1) / 2.0) * .51;
                particle.X = anchor.X + anchor.Width * (fanOnRight ? .76 : .24) - visual.Width / 2;
                particle.Y = anchor.Y + anchor.Height * (.38 + .10 * offset);
                particle.Vx = direction * Math.Cos(angle) * 93;
                particle.Vy = Math.Sin(angle) * 86 - 16;
                particle.Spin = direction * random.Next(-12, 18);
                particle.Lifetime = 1.85;
            }
            else if (effect.motion == "orbit")
            {
                // Distribute incoming motifs around one moving ellipse without stacking them.
                particle.Phase = nextOrbitPhase + now * OrbitSpeed;
                nextOrbitPhase = (nextOrbitPhase + Math.PI * (3 - Math.Sqrt(5))) % (2 * Math.PI);
                particle.Spin = random.Next(-12, 13);
            }
            else
            {
                bool rising = effect.motion == "rise";
                double side = random.Next(2) == 0 ? 0.10 : 0.90;
                particle.X = anchor.X + side * anchor.Width - visual.Width / 2 + random.Next(-14, 15);
                particle.Y = anchor.Y + anchor.Height * (rising ? 0.72 + offset * 0.20 : 0.03 + offset * 0.20);
                particle.Vy = anchor.Height * (rising ? -0.20 : 0.22);
                particle.Spin = rising ? random.Next(-8, 9) : random.Next(-26, 27);
            }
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
