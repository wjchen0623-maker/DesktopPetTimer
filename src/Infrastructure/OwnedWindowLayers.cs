using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

// Clearing Topmost only moves a popup into the ordinary window band; it does not
// put it behind other applications. Move the owned tree explicitly with the pet.
internal static class OwnedWindowLayers
{
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr window);

    internal static void ActivateOwned(Window window)
    {
        if (!window.IsVisible || !window.IsEnabled || window.Activate() || window.IsActive) return;
        // Windows may deny SetForegroundWindow. A user-requested sibling can
        // still become the active window of this UI thread on its own desktop.
        SetActiveWindow(new WindowInteropHelper(window).Handle);
    }

    internal static void SyncChildren(Window owner, bool raised)
    {
        // Topmost changes on a nested dialog may reorder its parent. Finish all
        // band changes first, then place parents before their children.
        foreach (Window child in owner.OwnedWindows) SetBand(child, raised);
        foreach (Window child in owner.OwnedWindows) Place(child, raised);
    }

    private static void SetBand(Window window, bool raised)
    {
        if (window.Topmost != raised) window.Topmost = raised;
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero && ((GetWindowLong(handle, -20) & 8) != 0) != raised)
            SetWindowPos(handle, new IntPtr(raised ? -1 : -2), 0, 0, 0, 0, 0x213);
        foreach (Window child in window.OwnedWindows) SetBand(child, raised);
    }

    private static void Place(Window window, bool raised)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        // No activation, show/hide, geometry change or owner reordering. Insert
        // immediately ABOVE the owner; HWND_BOTTOM can put a popup below it when
        // SWP_NOOWNERZORDER deliberately prevents Windows from moving the owner.
        if (handle != IntPtr.Zero)
        {
            IntPtr owner = window.Owner == null ? IntPtr.Zero : new WindowInteropHelper(window.Owner).Handle;
            if (owner != IntPtr.Zero)
            {
                IntPtr previous = GetWindow(owner, 3); // GW_HWNDPREV
                if (previous != handle)
                {
                    // Inserting after a window in a different band can change
                    // WS_EX_TOPMOST again. Use the matching band's top instead.
                    if (previous == IntPtr.Zero || ((GetWindowLong(previous, -20) & 8) != 0) != raised)
                        previous = new IntPtr(raised ? -1 : 0);
                    SetWindowPos(handle, previous, 0, 0, 0, 0, 0x213);
                }
            }
        }
        foreach (Window child in window.OwnedWindows) Place(child, raised);
    }
}
