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
        var entry = PetMenuPlacement.Group(this, "开发预览", "可连续点选预览");
        var thought = PetMenuPlacement.Group(this, "思考框");
        entry.Items.Add(thought);
        AddThoughtStyleChoices(thought, menu);
        thought.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        thought.Items.Add(PreviewCommand("等待较久", delegate { OpenThoughtPreview(ThoughtPreviewState.Slow); }));
        thought.Items.Add(PreviewCommand("连接失败", delegate { OpenThoughtPreview(ThoughtPreviewState.ConnectionFailure); }));
        thought.Items.Add(PreviewCommand("回复超时", delegate { OpenThoughtPreview(ThoughtPreviewState.Timeout); }));
        entry.Items.Add(PreviewCommand("日程提醒", OpenReminderPreview));
        actionsItem = PetMenuPlacement.Group(this, "角色动作", "只显示适配当前立绘的动作");
        entry.Items.Add(actionsItem);
        entryItem = PreviewCommand("角色入场", PreviewEntrance);
        entry.Items.Add(entryItem);
        entry.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        entry.Items.Add(PreviewCommand("关闭预览", CloseDevelopmentPreview));
        menu.Items.Add(entry);
        menu.Opened += delegate { entry.IsEnabled = !alerting && !previewing && !reminderShowing; };
    }

    private static MenuItem PreviewCommand(string label, Action run)
    {
        var item = new MenuItem { Header = label, StaysOpenOnClick = true };
        item.Click += delegate(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            run();
        };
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
        parent.Items.Add(PreviewCommand("随机样式", delegate { OpenThoughtPreview(ThoughtPreviewState.Thinking); }));
        parent.Items.Add(new Separator { Style = (Style)menu.FindResource("PetMenuSeparator") });
        // Read the production catalog, so new outlines/captions automatically
        // become individually selectable without maintaining a second list.
        for (int shape = 0; shape < ThoughtBubbleView.ShapeCount; shape++)
        {
            int selectedShape = shape;
            var group = PetMenuPlacement.Group(this, "轮廓 " + (shape + 1));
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
