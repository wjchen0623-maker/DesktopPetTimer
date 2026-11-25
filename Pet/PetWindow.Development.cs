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
        var trayEntry = new Forms.ToolStripMenuItem("开发预览（临时）");
        trayEntry.DropDown.Renderer = trayMenu.Renderer;
        trayEntry.DropDown.BackColor = trayMenu.BackColor;
        trayEntry.DropDown.Font = trayMenu.Font;
        string[] labels = { "思考框 · 随机样式", "思考框 · 等待较久", "思考框 · 连接失败", "思考框 · 回复超时" };
        for (int i = 0; i < labels.Length; i++)
        {
            var state = (ThoughtPreviewState)i;
            var item = new MenuItem { Header = labels[i] };
            item.Click += delegate { OpenThoughtPreview(state); };
            entry.Items.Add(item);
            trayEntry.DropDownItems.Add(labels[i], null, delegate { OpenThoughtPreview(state); });
        }
        entry.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        var close = new MenuItem { Header = "关闭预览" };
        close.Click += delegate { CloseThoughtPreview(); };
        entry.Items.Add(close);
        trayEntry.DropDownItems.Add(new Forms.ToolStripSeparator());
        trayEntry.DropDownItems.Add("关闭预览", null, delegate { CloseThoughtPreview(); });
        menu.Items.Insert(3, entry); trayMenu.Items.Insert(3, trayEntry);
        menu.Opened += delegate { entry.IsEnabled = !alerting && !previewing; };
        trayMenu.Opening += delegate { trayEntry.Enabled = !alerting && !previewing; };
    }

    private void OpenThoughtPreview(ThoughtPreviewState state)
    {
        if (!DevelopmentPreviewEnabled || alerting || previewing) return;
        CancelClickGesture(); CancelIdleAnimation();
        if (thoughtPreview == null)
        {
            var window = new ThoughtPreviewWindow(this, ChatAnchor);
            thoughtPreview = window;
            window.Closed += delegate { if (thoughtPreview == window) thoughtPreview = null; };
        }
        thoughtPreview.Display(state);
    }

    private void CloseThoughtPreview()
    {
        if (thoughtPreview == null) return;
        var window = thoughtPreview; thoughtPreview = null; window.Close();
    }
}
