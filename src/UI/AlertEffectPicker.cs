using System;
using System.Windows;
using System.Windows.Controls;

internal sealed class AlertEffectPicker : ComboBox
{
    private bool reflecting;

    internal AlertEffectPicker(Action<PetAlertEffect> change)
    {
        SetResourceReference(StyleProperty, typeof(ComboBox));
        SelectionChanged += delegate
        {
            var effect = SelectedItem as PetAlertEffect;
            if (!reflecting && effect != null && change != null) change(effect);
        };
    }

    internal void ShowSelection(PetCharacterPack role, PetAlertEffect selected)
    {
        reflecting = true;
        try
        {
            System.Windows.Automation.AutomationProperties.SetName(this, "到时特效 · " + role.name);
            ItemsSource = role.AlertEffects;
            SelectedItem = selected ?? role.AlertEffects[0];
        }
        finally { reflecting = false; }
    }

    internal DockPanel WithPreview(Action preview)
    {
        var row = new DockPanel { ToolTip = "到时自动置顶。点击桌宠可结束提醒并恢复原来的层级。" };
        if (preview != null)
        {
            var button = new Button { Content = "预览 5 秒", MinWidth = 88, FontSize = 13, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(8, 0, 0, 0) };
            button.Click += delegate { preview(); };
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
        }
        row.Children.Add(this);
        return row;
    }
}
