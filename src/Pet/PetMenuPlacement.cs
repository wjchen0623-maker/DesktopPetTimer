using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Forms = System.Windows.Forms;

internal static class PetMenuPlacement
{
    internal static ContextMenu Create(Window pet, UIElement sprite)
    {
        // The context menu service reads these owner properties on an actual mouse or keyboard invocation.
        ContextMenuService.SetPlacementTarget(sprite, pet);
        ContextMenuService.SetPlacement(sprite, PlacementMode.Custom);
        var menu = new ContextMenu { PlacementTarget = pet, Placement = PlacementMode.Custom };
        menu.CustomPopupPlacementCallback = (size, targetSize, offset) =>
            Place(pet, (FrameworkElement)menu.PlacementTarget, size, true);
        // The shared tray menu opens at the pointer. Restore the pet anchor for the next right-click.
        menu.Closed += delegate { menu.Placement = PlacementMode.Custom; };
        return menu;
    }

    internal static MenuItem Group(Window pet, string header, string hint = null)
    {
        var item = new MenuItem { Header = header, ToolTip = hint, StaysOpenOnClick = true };
        item.Loaded += delegate
        {
            var popup = item.Template.FindName("PART_Popup", item) as Popup;
            if (popup == null || popup.CustomPopupPlacementCallback != null) return;
            popup.CustomPopupPlacementCallback = (size, targetSize, offset) =>
                Place(pet, (FrameworkElement)popup.PlacementTarget, size, false);
            popup.Placement = PlacementMode.Custom;
        };
        return item;
    }

    private static CustomPopupPlacement[] Place(Window pet, FrameworkElement target, Size size, bool mainMenu)
    {
        // WPF supplies popup size and consumes the relative offset in screen pixels.
        // Use the whole pet window so a moving sprite stays inside the protected area.
        Point origin = target.PointToScreen(new Point());
        var row = new Rect(origin, target.PointToScreen(new Point(target.ActualWidth, target.ActualHeight)));
        var body = new Rect(pet.PointToScreen(new Point()), pet.PointToScreen(new Point(pet.ActualWidth, pet.ActualHeight)));
        double gap = 12 * body.Width / pet.ActualWidth;
        body.Inflate(gap, gap);
        var screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)(row.Left + row.Width / 2),
            (int)(row.Top + row.Height / 2))).WorkingArea;
        var work = new Rect(screen.X, screen.Y, screen.Width, screen.Height);
        Rect anchor = mainMenu ? body : row;
        bool preferRight = work.Right - body.Right >= body.Left - work.Left;
        if (!mainMenu && row.Right <= body.Left) preferRight = false;
        if (!mainMenu && row.Left >= body.Right) preferRight = true;
        double y = mainMenu ? anchor.Top + (anchor.Height - size.Height) / 2 : anchor.Top;
        var left = new Point(anchor.Left - size.Width, y);
        var right = new Point(anchor.Right, y);
        double alignedX = mainMenu ? anchor.Left + (anchor.Width - size.Width) / 2 :
            (preferRight ? anchor.Left : anchor.Right - size.Width);
        var candidates = new[] { preferRight ? right : left, preferRight ? left : right,
            new Point(alignedX, anchor.Top - size.Height), new Point(alignedX, anchor.Bottom) };

        Point best = new Point();
        double leastPetCover = double.PositiveInfinity, leastRowCover = double.PositiveInfinity;
        foreach (Point candidate in candidates)
        {
            var position = new Point(Math.Max(work.Left, Math.Min(candidate.X, work.Right - size.Width)),
                Math.Max(work.Top, Math.Min(candidate.Y, work.Bottom - size.Height)));
            var panel = new Rect(position, size);
            double petCover = Overlap(panel, body);
            double rowCover = mainMenu ? 0 : Overlap(panel, row);
            if (petCover < leastPetCover || (petCover == leastPetCover && rowCover < leastRowCover))
            {
                best = position;
                leastPetCover = petCover;
                leastRowCover = rowCover;
                if (petCover == 0 && rowCover == 0) break;
            }
        }
        return new[] { new CustomPopupPlacement(new Point(best.X - origin.X, best.Y - origin.Y), PopupPrimaryAxis.None) };
    }

    private static double Overlap(Rect first, Rect second)
    {
        Rect overlap = Rect.Intersect(first, second);
        return overlap.IsEmpty ? 0 : overlap.Width * overlap.Height;
    }
}
