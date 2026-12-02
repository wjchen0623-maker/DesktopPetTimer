using System;
using System.Windows;
using System.Windows.Controls;

internal sealed partial class PetWindow
{
    // One switch removes these temporary entry points when integration ends.
    private static readonly bool DevelopmentPreviewEnabled = true;
    private ThoughtPreviewWindow thoughtPreview;

    private void AddDevelopmentPreviewMenu(ContextMenu menu)
    {
        if (!DevelopmentPreviewEnabled) return;
        var entry = new MenuItem { Header = "开发预览（临时）", ToolTip = "可连续点选预览" };
        string[] labels = { "思考框 · 随机样式", "思考框 · 等待较久", "思考框 · 连接失败", "思考框 · 回复超时" };
        var styles = new MenuItem { Header = labels[0] };
        entry.Items.Add(styles);
        AddThoughtStyleChoices(styles, menu);
        for (int i = 1; i < labels.Length; i++)
        {
            var state = (ThoughtPreviewState)i;
            entry.Items.Add(PreviewCommand(labels[i], delegate { OpenThoughtPreview(state); }));
        }
        entry.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        entry.Items.Add(PreviewCommand("提醒表现预览", OpenReminderPreview));
        actionsItem = new MenuItem { Header = "动作预览", ToolTip = "只显示适配当前立绘的动作" };
        entry.Items.Add(actionsItem);
        entryItem = PreviewCommand("预览角色入场", PreviewEntrance);
        entry.Items.Add(entryItem);
        entry.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        entry.Items.Add(PreviewCommand("关闭预览", CloseDevelopmentPreview));
        menu.Items.Add(entry);
        menu.Opened += delegate { entry.IsEnabled = !alerting && !previewing && !reminderShowing; };
    }

    private static MenuItem PreviewCommand(string label, Action run)
    {
        var item = new MenuItem { Header = label, StaysOpenOnClick = true };
        item.Click += delegate { run(); };
        return item;
    }

    private void CloseDevelopmentPreview()
    {
        CloseThoughtPreview();
        CloseReminderPreview();
        if (previewingMotion) CancelIdleAnimation();
    }

    private void AddThoughtStyleChoices(MenuItem parent, ContextMenu menu)
    {
        parent.Items.Add(PreviewCommand("随机换一款", delegate { OpenThoughtPreview(ThoughtPreviewState.Thinking); }));
        parent.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        // Read the production catalog, so new outlines/captions automatically
        // become individually selectable without maintaining a second list.
        for (int shape = 0; shape < ThoughtBubbleView.ShapeCount; shape++)
        {
            int selectedShape = shape;
            var group = new MenuItem { Header = "云朵 " + (shape + 1) };
            for (int caption = 0; caption < ThoughtBubbleView.Captions.Count; caption++)
            {
                int selectedCaption = caption;
                group.Items.Add(PreviewCommand(ThoughtBubbleView.Captions[caption],
                    delegate { OpenThoughtPreview(ThoughtPreviewState.Thinking, selectedShape, selectedCaption); }));
            }
            parent.Items.Add(group);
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
