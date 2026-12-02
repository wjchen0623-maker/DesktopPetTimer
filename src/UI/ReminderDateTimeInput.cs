using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

// 分隔符由控件绘制。每个数字段仍是可聚焦、可选中和粘贴的原生文本框。
internal sealed class ReminderDateTimeInput : Border
{
    private readonly TextBox[] parts;
    private readonly bool date;
    private readonly string separator;
    private ReminderDateTimeInput previous, next;

    internal ReminderDateTimeInput(bool date, string label, double fontSize)
    {
        this.date = date;
        separator = date ? "-" : ":";
        string[] units = date ? new[] { "年", "月", "日" } : new[] { "时", "分" };
        parts = new TextBox[units.Length];
        Width = date ? 140 : 86;
        Height = 34;
        Margin = new Thickness(0, 0, 4, 0);
        HorizontalAlignment = HorizontalAlignment.Left;
        CornerRadius = new CornerRadius(9);
        BorderThickness = new Thickness(1);
        SetResourceReference(BorderBrushProperty, "Outline");
        Background = new SolidColorBrush(Color.FromRgb(16, 14, 18));
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        Child = row;
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) row.Children.Add(new TextBlock { Text = separator, VerticalAlignment = VerticalAlignment.Center,
                FontFamily = PetWindow.TimerFontFamily, FontSize = fontSize, FontWeight = FontWeights.Bold });
            int digits = date && i == 0 ? 4 : 2;
            var box = new TextBox { MaxLength = digits, Width = Math.Ceiling(digits * fontSize * .64) + 3,
                Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                FontFamily = PetWindow.TimerFontFamily, FontWeight = FontWeights.Bold, FontSize = fontSize,
                TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            box.SetResourceReference(Control.ForegroundProperty, "Ink");
            AutomationProperties.SetName(box, label + " · " + units[i]);
            int index = i;
            box.GotKeyboardFocus += delegate { box.SelectAll(); };
            box.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (!box.IsKeyboardFocused) { box.Focus(); e.Handled = true; }
            };
            box.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { OnKey(index, e); };
            box.PreviewTextInput += delegate(object sender, TextCompositionEventArgs e)
            {
                e.Handled = true;
                string value = e.Text.Normalize(NormalizationForm.FormKC);
                if ((value == separator || (date && (value == "/" || value == "."))) &&
                    box.SelectionLength != box.Text.Length && index + 1 < parts.Length)
                {
                    parts[index + 1].Focus();
                    return;
                }
                if (!Digits(value) || box.Text.Length - box.SelectionLength + value.Length > digits) return;
                int caret = box.SelectionStart + value.Length;
                box.SelectedText = value;
                box.Select(caret, 0);
                if (caret == digits && index + 1 < parts.Length) parts[index + 1].Focus();
            };
            DataObject.AddPastingHandler(box, delegate(object sender, DataObjectPastingEventArgs e)
            {
                string value = e.DataObject.GetData(DataFormats.UnicodeText) as string;
                e.CancelCommand();
                if (value == null) return;
                value = value.Trim().Normalize(NormalizationForm.FormKC);
                if (Digits(value) && value.Length <= digits) { box.Text = value; box.SelectAll(); return; }
                DateTime day;
                TimeSpan time;
                if (date && ReminderDialog.TryParseDate(value, out day)) Text = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!date && ReminderDialog.TryParseTime(value, out time)) Text = time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
            });
            parts[i] = box;
            row.Children.Add(box);
        }
        IsKeyboardFocusWithinChanged += delegate { SetResourceReference(BorderBrushProperty, IsKeyboardFocusWithin ? "Ink" : "Outline"); };
    }

    private static bool Digits(string value) { return value.Length > 0 && value.All(c => c >= '0' && c <= '9'); }

    internal string Text
    {
        get { return parts.All(box => box.Text.Length == 0) ? "" : string.Join(separator, parts.Select(box => box.Text)); }
        set
        {
            string[] values = (value ?? "").Normalize(NormalizationForm.FormKC).Split(separator[0]);
            for (int i = 0; i < parts.Length; i++) parts[i].Text = i < values.Length ? values[i] : "";
        }
    }

    internal void Follow(ReminderDateTimeInput field) { previous = field; field.next = this; }

    private void OnKey(int index, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        var box = parts[index];
        if (e.Key == Key.Left || e.Key == Key.Right)
        {
            int direction = e.Key == Key.Left ? -1 : 1;
            int target = index + direction;
            if (target >= 0 && target < parts.Length) parts[target].Focus();
            else
            {
                var field = direction < 0 ? previous : next;
                if (field != null && field.IsVisible) field.parts[direction < 0 ? field.parts.Length - 1 : 0].Focus();
            }
            e.Handled = true;
        }
        else if (!date && (e.Key == Key.Up || e.Key == Key.Down))
        {
            int current;
            int.TryParse(box.Text, out current);
            int range = index == 0 ? 24 : 60;
            current = (Math.Min(current, range - 1) + (e.Key == Key.Up ? 1 : range - 1)) % range;
            box.Text = current.ToString("00", CultureInfo.InvariantCulture);
            if (parts[1 - index].Text.Length == 0) parts[1 - index].Text = "00";
            box.SelectAll();
            e.Handled = true;
        }
    }
}
