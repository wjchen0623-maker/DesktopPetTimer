using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

internal sealed class AppearanceDialog : Window
{
    private readonly ComboBox style;
    private readonly ComboBox character;
    private readonly ObservableCollection<PetCharacterPack> roles = new ObservableCollection<PetCharacterPack>();
    private readonly PickerOrder roleOrder;
    internal event Action RoleOrderChanged;
    private readonly ComboBox expression;
    private readonly ObservableCollection<PetAppearance> poses = new ObservableCollection<PetAppearance>();
    private PickerOrder poseOrder;
    private readonly Image preview;
    private readonly Grid screen;
    private readonly TextBlock digits;
    private readonly Action<PetAppearance> apply;
    private readonly PetCharacterLibrary library;
    private readonly Func<PetCharacterPack, PetAppearance> rememberedLook;
    private readonly TextBlock packageStatus;
    private readonly StackPanel playback = new StackPanel();
    private readonly StackPanel looks = new StackPanel();
    private readonly RadioButton playbackTab = new RadioButton { Content = "动作与特效" };
    private Slider sizeSlider;
    private AlertEffectPicker effects;
    private bool populating;
    private IEnumerable<PetAppearance> Looks { get { return library == null ? PetAppearance.All : library.Appearances; } }

    internal AppearanceDialog(PetAppearance current, Action<PetAppearance> apply, PetCharacterLibrary library = null,
        bool startup = false, Func<bool,bool> setStartup = null, Func<PetCharacterPack, PetAppearance> rememberedLook = null,
        PickerOrder roleOrder = null)
    {
        this.apply = apply;
        this.rememberedLook = rememberedLook ?? (pack => pack.Appearances[0]);
        this.library = library;
        this.roleOrder = roleOrder;
        Title = "角色小屋";
        Width = 400;
        Height = 600;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        // Keep navigation and Done visible when the page needs to scroll.
        var shell = new DockPanel { Margin = new Thickness(16, 12, 16, 12) };
        DialogTheme.Apply(this, shell, true, false);
        var form = new StackPanel();
        DockPanel.SetDock(form, Dock.Top);
        shell.Children.Add(form);
        var row = new DockPanel { Margin = new Thickness(0,0,0,10) };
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
        character = new ComboBox { DisplayMemberPath = "name", ItemsSource = roles };
        if (roleOrder != null)
        {
            character.ItemContainerStyle = (Style)FindResource("RolePickerRow");
            character.DropDownOpened += delegate { roleOrder.Restore(roles, r => r.id); };
            new RolePickerDrag(character, delegate(int from, int to)
            {
                if (roleOrder.Move(roles, r => r.id, from, to, this) && RoleOrderChanged != null) RoleOrderChanged();
            });
        }
        row.Children.Add(character);
        form.Children.Add(row);
        System.Windows.Automation.AutomationProperties.SetName(character, "角色");
        var looksTab = new RadioButton { Content = "形象与大小", Margin = new Thickness(0, 0, 8, 0), IsChecked = true };
        var tabs = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var tab in new[] { looksTab, playbackTab })
        {
            tab.SetResourceReference(StyleProperty, "SettingsDefaultToggle");
            tab.FontSize = 14;
            tab.MinWidth = 0;
            tabs.Children.Add(tab);
        }
        form.Children.Add(tabs);
        var done = new Button { Content = "完成", Margin = new Thickness(0, 10, 0, 0) };
        done.Click += delegate { Close(); };
        done.SetResourceReference(StyleProperty, "PrimaryButton");
        DockPanel.SetDock(done, Dock.Bottom);
        shell.Children.Add(done);
        var pages = new StackPanel();
        var scroll = new ScrollViewer { Content = pages, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        shell.Children.Add(scroll);
        packageStatus = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 6) };
        pages.Children.Add(packageStatus);
        if (library != null && library.Issues.Any()) Status("有角色包未加载：" + string.Join("；",library.Issues));
        pages.Children.Add(looks);
        pages.Children.Add(playback);
        playback.Visibility = Visibility.Collapsed;
        playbackTab.Visibility = Visibility.Collapsed;
        playbackTab.Checked += delegate { ShowPage(true, scroll); };
        looksTab.Checked += delegate { ShowPage(false, scroll); };

        style = new ComboBox();
        expression = new ComboBox { DisplayMemberPath = "DisplayLabel", ItemsSource = poses };
        if (roleOrder != null)
        {
            expression.ToolTip = "按住姿势上下拖动排序。每个角色的不同风格分别记忆。";
            new RolePickerDrag(expression, delegate(int from, int to)
            {
                if (poseOrder != null) poseOrder.Move(poses, p => p.Id, from, to, this);
            });
        }
        AddSelector("人物风格", style);
        AddSelector("表情姿势", expression);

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
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        screen.Children.Add(digits);
        art.Children.Add(screen);
        var portrait = new Viewbox { Child = art, Height = 188, Stretch = Stretch.Uniform };
        // Give up preview space before scrolling the size controls on a short screen.
        scroll.SizeChanged += delegate { portrait.Height = Math.Max(96, Math.Min(188, scroll.ActualHeight - 182)); };
        looks.Children.Add(new Border
        {
            Child = portrait,
            Background = (Brush)FindResource("Surface"),
            BorderBrush = (Brush)FindResource("Outline"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(0, 4, 0, 4)
        });
        character.ToolTip = "单击切换角色，按住上下拖动排序。顺序与头像侧栏共用。";
        if (setStartup != null)
        {
            var entry = new CheckBox { Content = "启动入场 · 全局", ToolTip = "启动桌宠时播放当前角色的入场动作", IsChecked = startup, Margin = new Thickness(0,0,0,12) };
            entry.Click += delegate
            {
                bool requested = entry.IsChecked == true;
                if (!setStartup(requested)) { entry.IsChecked = !requested; Status("入场设置未能保存。"); }
            };
            playback.Children.Add(entry);
        }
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
            var old = expression.SelectedItem as PetAppearance;
            PetAppearance next;
            populating = true;
            try
            {
                LoadPoses((PetCharacterPack)character.SelectedItem, (string)style.SelectedItem);
                next = poses.FirstOrDefault(a => old != null && a.Label == old.Label) ?? poses.First();
                expression.SelectedItem = next;
            }
            finally { populating = false; }
            ApplySelection();
        };
        ShowPreview(current);
    }

    private void AddSelector(string label, ComboBox selector)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        System.Windows.Automation.AutomationProperties.SetName(selector, label);
        row.Children.Add(selector);
        looks.Children.Add(row);
    }

    private void ShowPage(bool showPlayback, ScrollViewer scroll)
    {
        looks.Visibility = showPlayback ? Visibility.Collapsed : Visibility.Visible;
        playback.Visibility = showPlayback ? Visibility.Visible : Visibility.Collapsed;
        scroll.ScrollToTop();
    }

    internal void ShowScalePercent(int percent)
    {
        if (sizeSlider != null && sizeSlider.Value != percent) sizeSlider.Value = percent;
    }

    internal void AddScaleSettings(int scalePercent, Action<int> changeScale, bool wheelScalingEnabled, Action<bool> changeWheelScaling)
    {
        var sizeHeading = new DockPanel { Margin = new Thickness(0, 12, 0, 2) };
        var sizeLabel = new TextBlock
        {
            Text = PetScale.Normalize(scalePercent) + "%",
            Foreground = (Brush)FindResource("Accent"),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        DockPanel.SetDock(sizeLabel, Dock.Right);
        sizeHeading.Children.Add(sizeLabel);
        if (changeWheelScaling != null)
        {
            var wheelToggle = new ToggleButton
            {
                Content = "滚轮调节",
                IsChecked = wheelScalingEnabled,
                ToolTip = "控制人物身上的滚轮缩放。下方滑块始终支持滚轮。"
            };
            wheelToggle.SetResourceReference(StyleProperty, "WheelScaleToggle");
            System.Windows.Automation.AutomationProperties.SetName(wheelToggle, "滚轮调节人物大小");
            wheelToggle.Click += delegate { changeWheelScaling(wheelToggle.IsChecked == true); };
            DockPanel.SetDock(wheelToggle, Dock.Right);
            sizeHeading.Children.Add(wheelToggle);
        }
        sizeHeading.Children.Add(new TextBlock { Text = "人物大小 · 全局", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        looks.Children.Add(sizeHeading);
        sizeSlider = new Slider
        {
            Minimum = PetScale.Minimum, Maximum = PetScale.Maximum,
            TickFrequency = PetScale.Step, SmallChange = PetScale.Step, LargeChange = PetScale.Step,
            IsSnapToTickEnabled = true, IsMoveToPointEnabled = true,
            TickPlacement = TickPlacement.BottomRight,
            Value = PetScale.Normalize(scalePercent),
            ToolTip = "拖动或在滑块上滚动鼠标，每档 10%，范围 20%–240%。"
        };
        System.Windows.Automation.AutomationProperties.SetName(sizeSlider, "人物大小百分比");
        // The explicit control works even when wheel resizing on the pet is off.
        int remainder = 0;
        sizeSlider.Background = Brushes.Transparent;
        sizeSlider.MouseLeave += delegate { remainder = 0; };
        sizeSlider.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            int change = PetScale.WheelChange(e.Delta, ref remainder);
            if (change != 0) sizeSlider.Value = PetScale.Normalize(sizeSlider.Value + change);
        };
        sizeSlider.ValueChanged += delegate
        {
            int percent = PetScale.Normalize(sizeSlider.Value);
            sizeLabel.Text = percent + "%";
            changeScale(percent);
        };
        looks.Children.Add(sizeSlider);
    }

    internal void AddPlaybackSettings(IdleAnimationSettingsPanel animation, PetCharacterPack role,
        PetAlertEffect selected, Action<PetAlertEffect> changeEffect, Action previewEffect)
    {
        playbackTab.Visibility = Visibility.Visible;
        playback.Children.Add(new TextBlock { Text = "到时特效 · 当前角色", Margin = new Thickness(0, 2, 0, 4) });
        effects = new AlertEffectPicker(changeEffect);
        effects.ShowSelection(role, selected);
        var row = effects.WithPreview(previewEffect);
        row.Margin = new Thickness(0, 0, 0, 10);
        playback.Children.Add(row);
        var line = new Border { Height = 1, Margin = new Thickness(0, 4, 0, 0) };
        line.SetResourceReference(Border.BackgroundProperty, "Outline");
        playback.Children.Add(line);
        playback.Children.Add(animation);
    }

    internal void ShowAlertEffects(PetCharacterPack role, PetAlertEffect selected)
    {
        if (effects != null) effects.ShowSelection(role, selected);
    }

    private void LoadPoses(PetCharacterPack pack, string selectedStyle)
    {
        if (poses.Count != 0 && poses[0].Character == pack && poses[0].Style == selectedStyle) return;
        poses.Clear();
        foreach (var pose in pack.Appearances.Where(p => p.Style == selectedStyle)) poses.Add(pose);
        if (roleOrder == null) return;
        poseOrder = roleOrder.ForPoses(pack);
        poseOrder.Restore(poses, p => p.Id);
        expression.ItemContainerStyle = poses.Count > 1 ? (Style)FindResource("RolePickerRow") : null;
    }

    private void Populate(PetAppearance look)
    {
        populating = true;
        try
        {
            if (roles.Count == 0 || !roles.Contains(look.Character))
            {
                roles.Clear();
                foreach (var pack in Looks.Select(a => a.Character).Distinct()) roles.Add(pack);
                if (roleOrder != null) roleOrder.Restore(roles, r => r.id);
            }
            character.SelectedItem = look.Character;
            style.ItemsSource = look.Character.Appearances.Select(a => a.Style).Distinct().ToArray();
            style.SelectedItem = look.Style;
            LoadPoses(look.Character, look.Style);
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
