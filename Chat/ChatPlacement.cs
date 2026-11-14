using System;
using System.Windows;

internal sealed class PetChatAnchor
{
    internal Rect Body, WorkArea;
    internal Point Head;
    internal bool Topmost;
}

internal enum ChatBubbleKind { Input, Thinking, Reply, Error }

internal static class ChatPlacement
{
    internal static Point Position(PetChatAnchor anchor, Size size, ChatBubbleKind kind)
    {
        Rect work = anchor.WorkArea;
        double x, y;
        if (kind == ChatBubbleKind.Thinking)
        {
            x = anchor.Head.X - size.Width / 2;
            y = anchor.Head.Y - size.Height - 20;
            if (y < work.Top + 8) y = anchor.Head.Y + 24;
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
}
