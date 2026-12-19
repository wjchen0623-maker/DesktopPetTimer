using System;
using System.Windows;

internal static class PetDialogPlacement
{
    internal static void Place(Window dialog, PetChatAnchor anchor, Point? follow = null)
    {
        if (!dialog.IsLoaded) dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        Rect work = anchor.WorkArea;
        Rect room = work;
        room.Inflate(-8, -8);
        double width = Math.Min(dialog.Width, room.Width);
        double x = LeftNearPet(anchor.Body, room, width);
        if (dialog is ReminderDialog || dialog is AppearanceDialog)
        {
            // Keep a clickable strip of the timer exposed, in either opening order.
            // Derive both slots from the pet so activating a sibling never moves it.
            const double exposed = 48;
            double timerWidth = Math.Min(TimerDialog.PreferredWidth, room.Width);
            double timerX = LeftNearPet(anchor.Body, room, timerWidth);
            double leftEnd = timerX + timerWidth - exposed, rightStart = timerX + exposed;
            if (x + width > leftEnd && x < rightStart)
            {
                double leftSpace = leftEnd - room.Left, rightSpace = room.Right - rightStart;
                bool useLeft = x + width - leftEnd <= rightStart - x;
                if (leftSpace < width || rightSpace < width) useLeft = leftSpace >= rightSpace;
                width = Math.Min(width, useLeft ? leftSpace : rightSpace);
                x = useLeft ? leftEnd - width : rightStart;
            }
        }
        dialog.MaxWidth = width;
        dialog.MaxHeight = Math.Max(100, work.Height - 24);
        double height = double.IsNaN(dialog.Height) ? dialog.ActualHeight : dialog.Height;
        height = Math.Min(height, dialog.MaxHeight);
        if (height <= 0)
        {
            var content = (FrameworkElement)dialog.Content;
            content.Measure(new Size(width, dialog.MaxHeight));
            height = content.DesiredSize.Height;
        }
        if (follow.HasValue && !double.IsNaN(follow.Value.X))
            x = Math.Max(room.Left, Math.Min(follow.Value.X, room.Right - width));
        double targetY = follow.HasValue ? follow.Value.Y : anchor.Head.Y - 40;
        double y = Math.Max(room.Top, Math.Min(targetY, room.Bottom - height));
        if (double.IsNaN(dialog.Left) || Math.Abs(dialog.Left - x) > .5) dialog.Left = x;
        if (double.IsNaN(dialog.Top) || Math.Abs(dialog.Top - y) > .5) dialog.Top = y;
    }

    private static double LeftNearPet(Rect body, Rect room, double width)
    {
        double beside = body.Right + 12;
        if (beside + width > room.Right) beside = body.Left - width - 12;
        return Math.Max(room.Left, Math.Min(beside, room.Right - width));
    }
}
