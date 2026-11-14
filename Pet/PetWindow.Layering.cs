using System;
using System.Runtime.InteropServices;

internal sealed partial class PetWindow
{
    private void SetLayer(bool onTop)
    {
        alwaysOnTop = onTop;
        ApplyLayer();
        UpdateLayerChecks();
        SavePreferences();
    }

    private void UpdateLayerChecks()
    {
        topItem.IsChecked = trayTop.Checked = alwaysOnTop;
        bottomItem.IsChecked = trayBottom.Checked = !alwaysOnTop;
    }

    private void ApplyLayer()
    {
        bool raised = alwaysOnTop || alerting || previewing;
        Topmost = raised;
        if (source != null)
        {
            // Keep the position and size, and avoid taking keyboard focus.
            SetWindowPos(source.Handle, new IntPtr(raised ? -1 : 1), 0, 0, 0, 0, 0x13);
        }
        if (chat != null) chat.RefreshPlacement();
    }

    private IntPtr KeepAtBottom(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WindowPosChanging = 0x0046;
        const uint NoZOrder = 0x0004;
        if (!alwaysOnTop && !alerting && !previewing && message == WindowPosChanging)
        {
            var position = (WindowPosition)Marshal.PtrToStructure(lParam, typeof(WindowPosition));
            if ((position.Flags & NoZOrder) == 0)
            {
                position.InsertAfter = new IntPtr(1); // HWND_BOTTOM
                Marshal.StructureToPtr(position, lParam, false);
            }
        }
        return IntPtr.Zero;
    }

}
