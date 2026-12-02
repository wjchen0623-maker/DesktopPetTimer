using System;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

internal sealed partial class PetWindow
{
    // One switch removes these temporary entry points when integration ends.
    private static readonly bool DevelopmentPreviewEnabled = true;
    private ThoughtPreviewWindow thoughtPreview;

    private void AddDevelopmentPreviewMenus(ContextMenu menu, Forms.ContextMenuStrip trayMenu)
    {
        if (!DevelopmentPreviewEnabled) return;
        var entry = new MenuItem { Header = "开发预览（临时）", ToolTip = "无需对话，不调用 API，也不修改聊天记录" };
        var trayEntry = PreviewSubmenu("开发预览（临时）", trayMenu);
        string[] labels = { "思考框 · 随机样式", "思考框 · 等待较久", "思考框 · 连接失败", "思考框 · 回复超时" };
        for (int i = 0; i < labels.Length; i++)
        {
            var state = (ThoughtPreviewState)i;
            var item = new MenuItem { Header = labels[i] };
            var trayItem = PreviewSubmenu(labels[i], trayMenu);
            if (state == ThoughtPreviewState.Thinking) AddThoughtStyleChoices(item, trayItem, menu, trayMenu);
            else
            {
                item.Click += delegate { OpenThoughtPreview(state); };
                trayItem.Click += delegate { OpenThoughtPreview(state); };
            }
            entry.Items.Add(item);
            trayEntry.DropDownItems.Add(trayItem);
        }
        entry.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        var reminderPreview = new MenuItem { Header = "提醒表现预览", ToolTip = "用当前特效和气泡样式模拟一次提醒，不保存数据" };
        reminderPreview.Click += delegate { OpenReminderPreview(); };
        entry.Items.Add(reminderPreview);
        trayEntry.DropDownItems.Add("提醒表现预览", null, delegate { OpenReminderPreview(); });
        var close = new MenuItem { Header = "关闭预览" };
        close.Click += delegate { CloseThoughtPreview(); CloseReminderPreview(); };
        entry.Items.Add(close);
        trayEntry.DropDownItems.Add(new Forms.ToolStripSeparator());
        trayEntry.DropDownItems.Add("关闭预览", null, delegate { CloseThoughtPreview(); CloseReminderPreview(); });
        menu.Items.Insert(3, entry); trayMenu.Items.Insert(3, trayEntry);
        menu.Opened += delegate { entry.IsEnabled = !alerting && !previewing && !reminderShowing; };
        trayMenu.Opening += delegate { trayEntry.Enabled = !alerting && !previewing && !reminderShowing; };
    }

    private static Forms.ToolStripMenuItem PreviewSubmenu(string label, Forms.ContextMenuStrip theme)
    {
        var item = new Forms.ToolStripMenuItem(label);
        item.DropDown.Renderer = theme.Renderer; item.DropDown.BackColor = theme.BackColor; item.DropDown.Font = theme.Font;
        return item;
    }

    private void AddThoughtStyleChoices(MenuItem parent, Forms.ToolStripMenuItem trayParent, ContextMenu menu, Forms.ContextMenuStrip trayMenu)
    {
        var random = new MenuItem { Header = "随机换一款" };
        random.Click += delegate(object sender, RoutedEventArgs e) { OpenThoughtPreview(ThoughtPreviewState.Thinking); e.Handled = true; };
        parent.Items.Add(random);
        parent.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        trayParent.DropDownItems.Add("随机换一款", null, delegate { OpenThoughtPreview(ThoughtPreviewState.Thinking); });
        trayParent.DropDownItems.Add(new Forms.ToolStripSeparator());
        // Read the production catalog, so new outlines/captions automatically
        // become individually selectable without maintaining a second list.
        for (int shape = 0; shape < ThoughtBubbleView.ShapeCount; shape++)
        {
            int selectedShape = shape;
            var group = new MenuItem { Header = "云朵 " + (shape + 1) };
            var trayGroup = PreviewSubmenu("云朵 " + (shape + 1), trayMenu);
            for (int caption = 0; caption < ThoughtBubbleView.Captions.Count; caption++)
            {
                int selectedCaption = caption;
                var choice = new MenuItem { Header = ThoughtBubbleView.Captions[caption] };
                choice.Click += delegate(object sender, RoutedEventArgs e)
                { OpenThoughtPreview(ThoughtPreviewState.Thinking, selectedShape, selectedCaption); e.Handled = true; };
                group.Items.Add(choice);
                trayGroup.DropDownItems.Add(ThoughtBubbleView.Captions[caption], null,
                    delegate { OpenThoughtPreview(ThoughtPreviewState.Thinking, selectedShape, selectedCaption); });
            }
            parent.Items.Add(group); trayParent.DropDownItems.Add(trayGroup);
        }
    }

    private void OpenThoughtPreview(ThoughtPreviewState state, int shapeIndex = -1, int captionIndex = -1)
    {
        if (!DevelopmentPreviewEnabled || alerting || previewing || reminderShowing) return;
        CloseReminderPreview();
        CancelClickGesture(); CancelIdleAnimation();
        if (thoughtPreview == null)
        {
            var window = new ThoughtPreviewWindow(this, ChatAnchor);
            thoughtPreview = window;
            window.Closed += delegate { if (thoughtPreview == window) thoughtPreview = null; };
        }
        thoughtPreview.Display(state, shapeIndex, captionIndex);
    }

    private void CloseThoughtPreview()
    {
        if (thoughtPreview == null) return;
        var window = thoughtPreview; thoughtPreview = null; window.Close();
    }
}
