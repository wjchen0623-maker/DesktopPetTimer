using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal static class ChatUi
{
    internal static void Resources(Window window, bool includeBase)
    {
        if (includeBase) window.Resources.MergedDictionaries.Add(AppResources.Theme("DialogTheme.xaml"));
        window.Resources.MergedDictionaries.Add(AppResources.Theme("ChatTheme.xaml"));
        window.SetResourceReference(Window.IconProperty, "CharacterPortrait");
        window.FontFamily = new FontFamily("Microsoft YaHei UI");
        window.FontSize = 14;
        window.Foreground = (Brush)window.FindResource("Ink");
        window.ShowInTaskbar = false;
    }

    internal static ComboBox CharacterPicker(IList<ChatCharacter> characters, string currentId)
    {
        var picker = new ComboBox { DisplayMemberPath = "Name", SelectedValuePath = "Id",
            ItemsSource = characters, SelectedValue = currentId };
        System.Windows.Automation.AutomationProperties.SetName(picker, "聊天角色");
        return picker;
    }

    internal static TextBox Input(string text, bool multiline, double height)
    {
        var box = new TextBox
        {
            Text = text ?? "", Height = height, MaxLength = 4000, AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        box.SetResourceReference(FrameworkElement.StyleProperty, "ChatTextBox");
        return box;
    }

    internal static TextBox ReplyText(string text, double maxHeight)
    {
        var box = Input(text, true, double.NaN);
        box.MaxHeight = maxHeight;
        box.IsReadOnly = true;
        box.Background = Brushes.Transparent;
        box.BorderThickness = new Thickness(0);
        box.Padding = new Thickness(0, 3, 0, 3);
        return box;
    }

    internal static Button Button(string label, Action action, bool primary = false)
    {
        var button = new Button { Content = label, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
        if (primary) button.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        button.Click += delegate { action(); };
        return button;
    }

    internal static FrameworkElement Sticker(ChatStickerLibrary library, string id, double size)
    {
        var item = library.Find(id);
        var source = library.Image(id);
        if (source == null) return Hint(item == null ? "表情不可用" : item.Name + " · 图片不可用");
        var image = new Image { Source = source, Width = size, Height = size, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left, ToolTip = item.Name };
        System.Windows.Automation.AutomationProperties.SetName(image, item.Name);
        return image;
    }

    internal static TextBlock Hint(string text)
    {
        var hint = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 6) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return hint;
    }

    internal static TextBlock TopicAttribution(ChatTopicReference material)
    {
        var hint = Hint("素材来源 · " + material.Source + " · " + material.Title);
        if (!string.IsNullOrWhiteSpace(material.Url)) hint.ToolTip = material.Url;
        return hint;
    }

    internal static void Copy(string text)
    {
        try { Clipboard.SetText(text ?? ""); }
        catch (System.Runtime.InteropServices.COMException) { }
    }
}
