using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed class AppearanceDialog : Window
{
    private readonly ComboBox style;
    private readonly ComboBox character;
    private readonly ComboBox expression;
    private readonly Image preview;
    private readonly Grid screen;
    private readonly TextBlock digits;
    private readonly Action<PetAppearance> apply;
    private readonly PetCharacterLibrary library;
    private readonly Func<PetCharacterPack, PetAppearance> rememberedLook;
    private readonly TextBlock packageStatus;
    private readonly StackPanel playback = new StackPanel();
    private readonly WrapPanel animationToggles = new WrapPanel { Margin = new Thickness(0, 3, 0, 5) };
    private readonly CheckBox randomActions = new CheckBox { Content = "空闲时随机动作 · 全局", Margin = new Thickness(0, 0, 0, 4) };
    private AlertEffectPicker effects;
    private bool populating;
    private IEnumerable<PetAppearance> Looks { get { return library == null ? PetAppearance.All : library.Appearances; } }

    internal AppearanceDialog(PetAppearance current, Action<PetAppearance> apply, PetCharacterLibrary library = null,
        bool startup = false, Func<bool,bool> setStartup = null, Func<PetCharacterPack, PetAppearance> rememberedLook = null)
    {
        this.apply = apply;
        this.rememberedLook = rememberedLook ?? (pack => pack.Appearances[0]);
        this.library = library;
        Title = "角色小屋";
        Width = 400;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var form = new StackPanel { Margin = new Thickness(22, 18, 22, 22) };
        DialogTheme.Apply(this,form);
        form.Children.Add(new TextBlock { Text = "角色" });
        var row = new DockPanel { Margin = new Thickness(0,5,0,10) };
        if (library != null)
        {
            var import = new Button { Content = "导入角色包…", Margin = new Thickness(8,0,0,0) };
            import.Click += delegate
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Filter = "桌宠角色包 (*.petpack)|*.petpack" };
                if (picker.ShowDialog(this) == true) ImportPack(picker.FileName);
            };
            DockPanel.SetDock(import,Dock.Right);
            row.Children.Add(import);
        }
        character = new ComboBox { DisplayMemberPath = "name" };
        row.Children.Add(character);
        form.Children.Add(row);
        form.Children.Add(new TextBlock { Text = "人物风格" });
        style = new ComboBox { Margin = new Thickness(0, 5, 0, 12) };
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
            Child = new Viewbox { Child = art, Height = 224, Stretch = Stretch.Uniform },
            Background = (Brush)FindResource("Surface"),
            BorderBrush = (Brush)FindResource("Outline"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(0, 4, 0, 4)
        });
        form.Children.Add(new TextBlock
        {
            Text = "每个角色单独记住立绘和姿势。切换时倒计时继续。",
            FontSize = 12,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 6, 0, 12)
        });
        packageStatus = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        if (library != null && library.Issues.Any()) Status("有角色包未加载：" + string.Join("；",library.Issues));
        form.Children.Add(packageStatus);
        if (setStartup != null)
        {
            var entry = new CheckBox { Content = "启动入场 · 全局", ToolTip = "启动桌宠时播放当前角色的入场动作", IsChecked = startup, Margin = new Thickness(0,0,14,4) };
            entry.Click += delegate
            {
                bool requested = entry.IsChecked == true;
                if (!setStartup(requested)) { entry.IsChecked = !requested; Status("入场设置未能保存。"); }
            };
            animationToggles.Children.Add(entry);
        }
        form.Children.Add(animationToggles);
        form.Children.Add(playback);
        var done = new Button { Content = "完成" };
        done.Click += delegate { Close(); };
        done.SetResourceReference(StyleProperty, "PrimaryButton");
        form.Children.Add(done);
        Populate(current);
        expression.SelectionChanged += delegate { ApplySelection(); };
        character.SelectionChanged += delegate
        {
            var pack = character.SelectedItem as PetCharacterPack;
            if (!populating && pack != null) Select(this.rememberedLook(pack));
        };
        style.SelectionChanged += delegate
        {
            if (populating || style.SelectedItem == null) return;
            var options = ((PetCharacterPack)character.SelectedItem).Appearances.Where(a => a.Style == (string)style.SelectedItem);
            var old = expression.SelectedItem as PetAppearance;
            Select(options.FirstOrDefault(a => old != null && a.Label == old.Label) ?? options.First());
        };
        ShowPreview(current);
    }

    internal void AddPlaybackSettings(bool enabled, Func<bool, bool> changeIdle, PetCharacterPack role,
        PetAlertEffect selected, Action<PetAlertEffect> changeEffect, Action previewEffect)
    {
        randomActions.IsChecked = enabled;
        randomActions.Click += delegate
        {
            bool requested = randomActions.IsChecked == true;
            if (!changeIdle(requested)) { randomActions.IsChecked = !requested; Status("随机动作设置未能保存。"); }
        };
        animationToggles.Children.Add(randomActions);
        playback.Children.Add(new TextBlock { Text = "到时特效 · 当前角色", Margin = new Thickness(0, 2, 0, 4) });
        effects = new AlertEffectPicker(changeEffect);
        effects.ShowSelection(role, selected);
        var row = effects.WithPreview(previewEffect);
        row.Margin = new Thickness(0, 0, 0, 10);
        playback.Children.Add(row);
    }

    internal void ShowIdleEnabled(bool enabled) { randomActions.IsChecked = enabled; }

    internal void ShowAlertEffects(PetCharacterPack role, PetAlertEffect selected)
    {
        if (effects != null) effects.ShowSelection(role, selected);
    }

    private void Populate(PetAppearance look)
    {
        populating = true;
        try
        {
            character.ItemsSource = Looks.Select(a => a.Character).Distinct().ToArray();
            character.SelectedItem = look.Character;
            style.ItemsSource = look.Character.Appearances.Select(a => a.Style).Distinct().ToArray();
            style.SelectedItem = look.Style;
            expression.ItemsSource = look.Character.Appearances.Where(a => a.Style == look.Style).ToArray();
            expression.SelectedItem = look;
        }
        finally { populating = false; }
    }
    internal void ReflectSelection(PetAppearance look, string notice = null)
    {
        if (expression.SelectedItem != look)
        {
            Populate(look);
            ShowPreview(look);
        }
        if (notice != null) Status(notice);
    }

    private void Select(PetAppearance look) { Populate(look); ApplySelection(); }
    private void Status(string text)
    {
        packageStatus.Text = text;
        packageStatus.Visibility = Visibility.Visible;
    }
    internal bool ImportPack(string path)
    {
        try
        {
            var old = expression.SelectedItem as PetAppearance;
            var pack = library.Import(path);
            Select(pack.Appearances.FirstOrDefault(p => old != null && p.Id == old.Id) ?? rememberedLook(pack));
            Status("已载入「" + pack.name + "」。");
            return true;
        }
        catch (Exception e)
        {
            if (!PetCharacterLibrary.IsPackError(e)) throw;
            Status("导入失败：" + e.Message);
            return false;
        }
    }

    private void ApplySelection()
    {
        var selected = expression.SelectedItem as PetAppearance;
        if (selected == null || populating) return;
        ShowPreview(selected);
        apply(selected);
    }

    private void ShowPreview(PetAppearance selected)
    {
        selected.Arrange(preview, screen, digits, 260, 290, 10);
    }
}
