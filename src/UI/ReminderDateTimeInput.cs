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
        Background = CharacterTheme.Current.Brush("Inset");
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
            NumberInputKeys.Step(box, amount => Adjust(index, amount));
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

    internal static void Connect(ReminderDateTimeInput[] fields, params TextBox[] offsets)
    {
        NumberInputKeys.Connect(fields.SelectMany(field => field.parts).Concat(offsets).ToArray());
    }

    private void Adjust(int index, int amount)
    {
        if (date)
        {
            int year, month, day;
            int.TryParse(parts[0].Text, out year);
            int.TryParse(parts[1].Text, out month);
            int.TryParse(parts[2].Text, out day);
            if (index == 0)
            {
                year = Math.Max(1, Math.Min(9999, (year == 0 ? DateTime.Today.Year : year) + amount));
                parts[0].Text = year.ToString("0000", CultureInfo.InvariantCulture);
            }
            if (index == 1)
            {
                month = Math.Max(1, Math.Min(12, month + amount));
                parts[1].Text = month.ToString("00", CultureInfo.InvariantCulture);
            }
            int last = year >= 1 && year <= 9999 && month >= 1 && month <= 12 ? DateTime.DaysInMonth(year, month) : 31;
            if (index == 2 || day > last)
            {
                day = Math.Max(1, Math.Min(last, day + (index == 2 ? amount : 0)));
                parts[2].Text = day.ToString("00", CultureInfo.InvariantCulture);
            }
            return;
        }

        int current;
        int.TryParse(parts[index].Text, out current);
        int range = index == 0 ? 24 : 60;
        current = (Math.Min(current, range - 1) + amount % range + range) % range;
        parts[index].Text = current.ToString("00", CultureInfo.InvariantCulture);
        if (parts[1 - index].Text.Length == 0) parts[1 - index].Text = "00";
    }
}
