using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

internal static class PetMenuTheme
{
    internal static void Apply(ContextMenu menu)
    {
        menu.Resources.MergedDictionaries.Add(AppResources.Theme("DialogTheme.xaml"));
        menu.SetResourceReference(FrameworkElement.StyleProperty, "PetContextMenu");
    }

    internal static void Apply(Forms.ContextMenuStrip menu)
    {
        menu.Renderer = new Forms.ToolStripProfessionalRenderer(new Palette());
        menu.BackColor = Color.FromArgb(28, 20, 30);
        menu.ForeColor = Color.FromArgb(246, 236, 240);
        menu.Font = new Font("Microsoft YaHei UI", 10);
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = true;
        var heading = new Forms.ToolStripLabel("火花 · 甜梦电波")
        {
            ForeColor = Color.FromArgb(238, 120, 150),
            Padding = new Forms.Padding(6, 7, 6, 7)
        };
        menu.Items.Add(heading);
        menu.Items.Add(new Forms.ToolStripSeparator());
    }

    private sealed class Palette : Forms.ProfessionalColorTable
    {
        internal Palette() { UseSystemColors = false; }
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(28, 20, 30); } }
        public override Color ImageMarginGradientBegin { get { return ToolStripDropDownBackground; } }
        public override Color ImageMarginGradientMiddle { get { return ToolStripDropDownBackground; } }
        public override Color ImageMarginGradientEnd { get { return ToolStripDropDownBackground; } }
        public override Color MenuItemSelected { get { return Color.FromArgb(73, 48, 62); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(218, 82, 116); } }
        public override Color MenuBorder { get { return Color.FromArgb(81, 64, 75); } }
        public override Color CheckBackground { get { return Color.FromArgb(97, 44, 64); } }
        public override Color CheckSelectedBackground { get { return MenuItemSelected; } }
        public override Color CheckPressedBackground { get { return MenuItemSelected; } }
        public override Color SeparatorDark { get { return MenuBorder; } }
        public override Color SeparatorLight { get { return ToolStripDropDownBackground; } }
    }
}
