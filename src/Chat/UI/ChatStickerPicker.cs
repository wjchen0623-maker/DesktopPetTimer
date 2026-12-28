using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

internal sealed class ChatStickerPicker : StackPanel
{
    private readonly ChatSession session;
    private readonly Button toggle, clear;
    private readonly StackPanel selected, palette;
    private readonly WrapPanel choices;
    private readonly StackPanel importForm;
    private readonly TextBox name, meaning;
    private readonly TextBlock feedback;
    private string conversationId, selectedId, importPath;

    internal ChatStickerPicker(ChatSession session, bool allowImport)
    {
        this.session = session;
        var header = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
        toggle = ChatUi.Button("表情", TogglePalette);
        DockPanel.SetDock(toggle, Dock.Left);
        header.Children.Add(toggle);
        clear = ChatUi.Button("移除表情", delegate { Pick(null); });
        DockPanel.SetDock(clear, Dock.Right);
        header.Children.Add(clear);
        selected = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(selected);
        Children.Add(header);

        palette = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        choices = new WrapPanel();
        palette.Children.Add(new ScrollViewer { Content = choices, MaxHeight = 145,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Children.Add(palette);

        if (allowImport)
        {
            var importButton = ChatUi.Button("导入图片", ChooseImage);
            importButton.ToolTip = "导入当前角色的聊天表情库";
            importButton.HorizontalAlignment = HorizontalAlignment.Left;
            palette.Children.Add(importButton);
            importForm = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
            name = AddField("名称", ChatStickerLibrary.NameLimit, 33);
            meaning = AddField("含义（会随表情交给模型）", ChatStickerLibrary.MeaningLimit, 45);
            var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            actions.Children.Add(ChatUi.Button("保存并选用", Import, true));
            actions.Children.Add(ChatUi.Button("取消导入", CloseImport));
            importForm.Children.Add(actions);
            feedback = ChatUi.Hint("");
            feedback.SetResourceReference(TextBlock.ForegroundProperty, "Error");
            importForm.Children.Add(feedback);
            palette.Children.Add(importForm);
        }
        Refresh();
    }

    internal void Refresh()
    {
        bool switched = conversationId != session.CurrentConversation.Id;
        if (switched)
        {
            conversationId = session.CurrentConversation.Id;
            ClosePalette();
        }
        if (!switched && selectedId == session.DraftStickerId) return;
        selectedId = session.DraftStickerId;
        selected.Children.Clear();
        clear.Visibility = selectedId == null ? Visibility.Collapsed : Visibility.Visible;
        if (selectedId != null)
        {
            selected.Children.Add(ChatUi.Sticker(session.Stickers, selectedId, 30));
            var sticker = session.Stickers.Find(selectedId);
            if (sticker != null) selected.Children.Add(new TextBlock { Text = sticker.Name, TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 130, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        }
    }

    private void TogglePalette()
    {
        if (palette.Visibility == Visibility.Visible) { ClosePalette(); return; }
        choices.Children.Clear();
        foreach (var sticker in session.Stickers.Entries)
        {
            var button = ChatUi.Button(sticker.Name, delegate { Pick(sticker.Id); });
            var item = new StackPanel { Width = 65 };
            var picture = ChatUi.Sticker(session.Stickers, sticker.Id, 40);
            picture.HorizontalAlignment = HorizontalAlignment.Center;
            item.Children.Add(picture);
            item.Children.Add(new TextBlock { Text = sticker.Name, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            button.Content = item;
            button.ToolTip = sticker.Meaning;
            button.Margin = new Thickness(0, 0, 6, 6);
            System.Windows.Automation.AutomationProperties.SetName(button, "选择表情 " + sticker.Name);
            choices.Children.Add(button);
        }
        palette.Visibility = Visibility.Visible;
        toggle.Content = "收起表情";
    }

    private void ClosePalette()
    {
        palette.Visibility = Visibility.Collapsed;
        toggle.Content = "表情";
        CloseImport();
    }

    private void Pick(string id)
    {
        session.DraftStickerId = id;
        session.SaveDraft();
        Refresh();
        ClosePalette();
    }

    private TextBox AddField(string label, int limit, int height)
    {
        importForm.Children.Add(ChatUi.Hint(label));
        var field = ChatUi.Input("", height > 33, height);
        field.MaxLength = limit;
        System.Windows.Automation.AutomationProperties.SetName(field, label);
        importForm.Children.Add(field);
        return field;
    }

    private void ChooseImage()
    {
        var picker = new OpenFileDialog { Title = "选择本地表情图片", Filter = "图片（PNG、JPEG）|*.png;*.jpg;*.jpeg", CheckFileExists = true };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        importPath = picker.FileName;
        string suggested = Path.GetFileNameWithoutExtension(importPath);
        name.Text = suggested.Substring(0, Math.Min(suggested.Length, ChatStickerLibrary.NameLimit));
        meaning.Clear();
        feedback.Text = "";
        importForm.Visibility = Visibility.Visible;
        meaning.Focus();
    }

    private void Import()
    {
        if (importPath == null) return;
        try { Pick(session.Stickers.Import(importPath, name.Text, meaning.Text).Id); }
        catch (ChatException e) { feedback.Text = e.Message; }
        catch (IOException) { feedback.Text = "图片暂时无法读取或保存。"; }
        catch (UnauthorizedAccessException) { feedback.Text = "图片或聊天目录无访问权限。"; }
    }

    private void CloseImport()
    {
        importPath = null;
        if (importForm != null) importForm.Visibility = Visibility.Collapsed;
    }
}
