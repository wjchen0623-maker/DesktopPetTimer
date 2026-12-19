using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

internal static class DialogTheme
{
    internal static Image Portrait(int size)
    {
        var icon = new Image { Width = size, Height = size, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        icon.SetResourceReference(Image.SourceProperty, "CharacterPortrait");
        icon.SetResourceReference(FrameworkElement.ToolTipProperty, "CharacterName");
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        return icon;
    }

    internal static bool Message(Window owner, string title, string text, string confirm = null)
    {
        var window = new Window { Title = title, Owner = owner, Width = 356, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var body = new StackPanel { Margin = new Thickness(16) };
        Apply(window, body, true);
        body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0,14,0,0) };
        body.Children.Add(row);
        if (confirm != null)
        {
            var cancel = new Button { Content = "取消", IsDefault = true, Margin = new Thickness(0,0,8,0) };
            cancel.Click += delegate { window.DialogResult = false; };
            row.Children.Add(cancel);
            window.ContentRendered += delegate { cancel.Focus(); };
        }
        var ok = new Button { Content = confirm ?? "知道了", IsDefault = confirm == null };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        ok.Click += delegate { window.DialogResult = true; };
        row.Children.Add(ok);
        return window.ShowDialog() == true;
    }

    internal static void Apply(Window window, UIElement body, bool compact = false, bool scrollBody = true)
    {
        window.Resources.MergedDictionaries.Add(AppResources.Theme("DialogTheme.xaml"));
        window.SetResourceReference(Window.IconProperty, "CharacterPortrait");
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
            CornerRadius = new CornerRadius(12, 12, 0, 0),
            Padding = compact ? new Thickness(14, 8, 10, 8) : new Thickness(20, 15, 16, 15),
            BorderBrush = (Brush)window.FindResource("Outline"),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        header.SetResourceReference(Border.BackgroundProperty, "CharacterHeader");
        var heading = new DockPanel();
        var close = new Button { Content = "×", IsCancel = true, Width = 30, Height = 30, FontSize = 20, Padding = new Thickness(0) };
        System.Windows.Automation.AutomationProperties.SetName(close, "关闭");
        close.Click += delegate { window.Close(); };
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        // Only the main, modeless dialogs can change role. Modal editors belong to their original session.
        if (window is TimerDialog || window is AppearanceDialog || window is ReminderDialog ||
            window is ChatSettingsWindow || window is ChatWindow)
        {
            var avatar = new Button { Style = (Style)window.FindResource("RoleAvatarButton") };
            if (compact) avatar.Width = avatar.Height = 34;
            header.Padding = compact ? new Thickness(10, 6, 10, 6) : new Thickness(16, 13, 16, 13);
            avatar.Click += delegate
            {
                Window owner = window.Owner;
                while (owner != null && !(owner is PetWindow)) owner = owner.Owner;
                if (owner != null) ((PetWindow)owner).ToggleDialogRoles(window, avatar);
            };
            heading.Children.Add(avatar);
        }
        else heading.Children.Add(Portrait(compact ? 28 : 34));
        var title = new TextBlock { FontSize = compact ? 16 : 18, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Title") { Source = window });
        heading.Children.Add(title);
        header.Child = heading;
        header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };
        layout.Children.Add(header);
        if (scrollBody) body = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(body, 1);
        layout.Children.Add(body);
        window.Content = new Border
        {
            Background = (Brush)window.FindResource("WindowFill"),
            BorderBrush = (Brush)window.FindResource("Outline"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(8),
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.4 },
            Child = layout
        };
    }
}
