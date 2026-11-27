using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed class AppearanceDialog : Window
{
    private readonly ComboBox style;
    private readonly ComboBox expression;
    private readonly Image preview;
    private readonly Grid screen;
    private readonly TextBlock digits;
    private readonly Action<PetAppearance> apply;

    internal AppearanceDialog(PetAppearance current, Action<PetAppearance> apply)
    {
        this.apply = apply;
        Title = "形象与表情";
        Width = 400;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var form = new StackPanel { Margin = new Thickness(22, 18, 22, 22) };
        DialogTheme.Apply(this, form);
        form.Children.Add(new TextBlock { Text = "人物风格" });
        style = new ComboBox { ItemsSource = new[] { "立绘", "Q 版" }, SelectedItem = current.Style, Margin = new Thickness(0, 5, 0, 12) };
        form.Children.Add(style);
        form.Children.Add(new TextBlock { Text = "表情与姿势" });
        expression = new ComboBox { DisplayMemberPath = "DisplayLabel", Margin = new Thickness(0, 5, 0, 8) };
        form.Children.Add(expression);

        var art = new Canvas { Width = 280, Height = 310 };
        preview = new Image { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
        art.Children.Add(preview);
        screen = new Grid();
        digits = new TextBlock
        {
            Text = "03:00:00",
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.Aquamarine,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        screen.Children.Add(digits);
        art.Children.Add(screen);
        form.Children.Add(new Border
        {
            Child = art,
            Background = (Brush)FindResource("Surface"),
            BorderBrush = (Brush)FindResource("Outline"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(0, 4, 0, 4)
        });
        form.Children.Add(new TextBlock
        {
            Text = "选择后立即切换，当前倒计时会继续。",
            FontSize = 12,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 6, 0, 12)
        });
        var done = new Button { Content = "完成", IsCancel = true };
        done.SetResourceReference(StyleProperty, "PrimaryButton");
        form.Children.Add(done);
        Populate(current.Label);
        expression.SelectionChanged += delegate { ApplySelection(); };
        style.SelectionChanged += delegate
        {
            var selected = expression.SelectedItem as PetAppearance;
            Populate(selected == null ? null : selected.Label);
        };
        ShowPreview(current);
    }

    private void Populate(string label)
    {
        var options = PetAppearance.All.Where(item => item.Style == (string)style.SelectedItem).ToArray();
        expression.ItemsSource = options;
        expression.SelectedItem = options.FirstOrDefault(item => item.Label == label) ?? options[0];
    }

    private void ApplySelection()
    {
        var selected = expression.SelectedItem as PetAppearance;
        if (selected == null) return;
        ShowPreview(selected);
        apply(selected);
    }

    private void ShowPreview(PetAppearance selected)
    {
        selected.Arrange(preview, screen, digits, 260, 290, 10);
    }
}
