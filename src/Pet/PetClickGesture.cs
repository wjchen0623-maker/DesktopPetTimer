using System;
using System.Windows;
using Forms = System.Windows.Forms;

// A pending second click outlives the short delay used to show timer settings.
internal sealed class PetClickGesture
{
    private bool pending;
    private int timestamp;
    private Point position;

    internal bool IsContinuation(int nextTimestamp, Point nextPosition)
    {
        var size = Forms.SystemInformation.DoubleClickSize;
        return pending && unchecked((uint)(nextTimestamp - timestamp)) <= (uint)Forms.SystemInformation.DoubleClickTime &&
            Math.Abs(nextPosition.X - position.X) <= size.Width / 2.0 &&
            Math.Abs(nextPosition.Y - position.Y) <= size.Height / 2.0;
    }

    internal bool Begin(int nextTimestamp, Point nextPosition)
    {
        bool second = IsContinuation(nextTimestamp, nextPosition);
        pending = !second;
        timestamp = nextTimestamp;
        position = nextPosition;
        return second;
    }

    internal void Cancel() { pending = false; }
}
