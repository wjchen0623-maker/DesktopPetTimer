using System;
using System.Windows;

internal sealed class PetChatAnchor
{
    internal Rect Body, WorkArea;
    internal Point Head;
    internal bool Topmost;
}

internal enum ChatBubbleKind { Input, Thinking, Reply, Error, Opening }

internal static class ChatPlacement
{
    internal static Point Position(PetChatAnchor anchor, Size size, ChatBubbleKind kind)
    {
        Rect work = anchor.WorkArea;
        double x, y;
        if (kind == ChatBubbleKind.Thinking || kind == ChatBubbleKind.Error)
        {
            return ThinkingPosition(anchor, size);
        }
        else
        {
            x = anchor.Body.Right + 8;
            if (x + size.Width > work.Right - 8) x = anchor.Body.Left - size.Width - 8;
            y = anchor.Head.Y + (kind == ChatBubbleKind.Input ? 24 : -35);
        }
        return new Point(Math.Max(work.Left + 8, Math.Min(x, work.Right - size.Width - 8)),
            Math.Max(work.Top + 8, Math.Min(y, work.Bottom - size.Height - 8)));
    }

    private static Point ThinkingPosition(PetChatAnchor anchor, Size size)
    {
        Rect body = anchor.Body, work = anchor.WorkArea;
        // Head is a face anchor, not the top of the hair. Protect the whole upper
        // body width, including hair/accessories and the larger chibi head.
        var protectedArea = new Rect(body.Left - 8, body.Top - 8, body.Width + 16,
            Math.Max(0, anchor.Head.Y - body.Top) + body.Height * .22 + 16);
        double center = anchor.Head.X - size.Width / 2, upper = body.Top - size.Height - 12;
        var left = new Point(body.Left - size.Width - 16, body.Top - size.Height * .55);
        var right = new Point(body.Right + 16, left.Y);
        bool rightHasRoom = work.Right - body.Right >= body.Left - work.Left;
        var candidates = new[] { new Point(center, upper), rightHasRoom ? right : left, rightHasRoom ? left : right,
            new Point(center, protectedArea.Bottom + 12) };
        foreach (Point candidate in candidates)
        {
            var position = new Point(Math.Max(work.Left + 8, Math.Min(candidate.X, work.Right - size.Width - 8)),
                Math.Max(work.Top + 8, Math.Min(candidate.Y, work.Bottom - size.Height - 8)));
            if (!new Rect(position, size).IntersectsWith(protectedArea)) return position;
        }
        // An exceptionally small work area cannot contain both at this size.
        // Keep the cloud above the head rather than clamp it down over the face.
        return new Point(Math.Max(work.Left + 8, Math.Min(center, work.Right - size.Width - 8)), upper);
    }
}
