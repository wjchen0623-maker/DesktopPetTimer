using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

internal static class DialogTheme
{
    internal static void Apply(Window window, UIElement body, bool compact = false)
    {
        window.Resources.MergedDictionaries.Add(AppResources.Theme("DialogTheme.xaml"));
        window.WindowStyle = WindowStyle.None;
        window.AllowsTransparency = true;
        window.Background = Brushes.Transparent;
        window.Foreground = (Brush)window.FindResource("Ink");
        window.FontFamily = new FontFamily("Microsoft YaHei UI");
        window.FontSize = 14;
        window.MaxHeight = SystemParameters.WorkArea.Height - 24;

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var header = new Border
        {
            Background = (Brush)window.FindResource("Plaid"),
            CornerRadius = new CornerRadius(12, 12, 0, 0),
            Padding = compact ? new Thickness(14, 8, 10, 8) : new Thickness(20, 15, 16, 15),
            BorderBrush = (Brush)window.FindResource("Outline"),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        var heading = new DockPanel();
        var close = new Button { Content = "×", IsCancel = true, Width = 30, Height = 30, FontSize = 20, Padding = new Thickness(0) };
        System.Windows.Automation.AutomationProperties.SetName(close, "关闭");
        close.Click += delegate { window.Close(); };
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        var icon = new Image { Source = AppResources.Image("AppIcon.ico"), Width = compact ? 28 : 34, Height = compact ? 28 : 34, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        heading.Children.Add(icon);
        heading.Children.Add(new TextBlock { Text = window.Title, FontSize = compact ? 16 : 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        header.Child = heading;
        header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };
        layout.Children.Add(header);
        var scroll = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        window.Content = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(23, 19, 25)),
            BorderBrush = (Brush)window.FindResource("Outline"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(8),
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.4 },
            Child = layout
        };
    }
}
