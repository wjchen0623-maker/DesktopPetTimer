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
        field.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None || field.IsReadOnly || (e.Key != Key.Up && e.Key != Key.Down)) return;
            int value, min = minimum(), max = maximum();
            int.TryParse(field.Text, out value);
            value = Math.Max(0, Math.Min(max, value));
            value = Math.Max(min, Math.Min(max, value + (e.Key == Key.Up ? 1 : -1)));
            field.Text = value.ToString(CultureInfo.InvariantCulture);
            field.SelectAll();
            if (changed != null) changed();
            e.Handled = true;
        };
    }
}
