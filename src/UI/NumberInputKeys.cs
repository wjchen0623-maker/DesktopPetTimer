using System;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;

// Define the order per form so arrows never enter text fields or another tab.
internal static class NumberInputKeys
{
    internal static void Connect(params TextBox[] fields)
    {
        KeyEventHandler move = delegate(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None || (e.Key != Key.Left && e.Key != Key.Right)) return;
            e.Handled = true;
            int step = e.Key == Key.Right ? 1 : -1;
            for (int i = Array.IndexOf(fields, (TextBox)sender) + step; i >= 0 && i < fields.Length; i += step)
            {
                var target = fields[i];
                if (!target.IsVisible || !target.IsEnabled || target.IsReadOnly || !target.Focusable) continue;
                if (target.Focus())
                {
                    target.SelectAll();
                    target.BringIntoView();
                    return;
                }
            }
        };
        foreach (var field in fields) field.PreviewKeyDown += move;
    }

    internal static void Step(TextBox field, int minimum, int maximum, Action changed = null)
    {
        Step(field, () => minimum, () => maximum, changed);
    }

    internal static void Step(TextBox field, Func<int> minimum, Func<int> maximum, Action changed = null)
    {
        Step(field, amount =>
        {
            int value, min = minimum(), max = maximum();
            int.TryParse(field.Text, out value);
            value = Math.Max(0, Math.Min(max, value));
            value = Math.Max(min, Math.Min(max, value + amount));
            field.Text = value.ToString(CultureInfo.InvariantCulture);
            if (changed != null) changed();
        });
    }

    internal static void Step(TextBox field, Action<int> adjust)
    {
        int remainder = 0;
        field.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None || field.IsReadOnly || (e.Key != Key.Up && e.Key != Key.Down)) return;
            remainder = 0;
            adjust(e.Key == Key.Up ? 1 : -1);
            field.SelectAll();
            e.Handled = true;
        };
        field.MouseLeave += delegate { remainder = 0; };
        field.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
        {
            if (field.IsReadOnly || !field.IsEnabled || Keyboard.Modifiers != ModifierKeys.None) return;
            // Consume partial turns and boundary hits too, before the surrounding page can scroll.
            e.Handled = true;
            int amount = WheelInput.Steps(e.Delta, ref remainder);
            if (amount == 0) return;
            adjust(amount);
            if (field.IsKeyboardFocused) field.SelectAll();
        };
    }
}
