using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

internal sealed partial class PetWindow
{
    private DispatcherOperation layerRestore;
    private bool AlertRaised { get { return alerting || previewing || reminderShowing || reminderPreviewing; } }

    // Lingering changes only the window layer. It must never restart effects or consume the next click.
    private bool AlertLayerRaised { get { return AlertRaised || holdingAfterAlert; } }
    private bool TemporarilyRaised { get { return AlertLayerRaised || AgentLayerRaised; } }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    private void OnLayerSwitchChanged(object sender, RoutedEventArgs e)
    {
        if (alwaysOnTop != layerSwitch.IsChecked) SetLayer(layerSwitch.IsChecked);
    }

    private void SetLayer(bool onTop)
    {
        CancelAlertHold();
        alwaysOnTop = onTop;
        ApplyLayer(true);
        layerSwitch.IsChecked = onTop;
        if (settingsDialog != null) settingsDialog.ShowLayer(alwaysOnTop);
        SavePreferences();
    }

    private void ApplyLayer(bool force = false)
    {
        // Closing an owned dialog can run after Windows has detached the pet's
        // visual tree. There are no screen coordinates to update at that point.
        if (source != null && (source.IsDisposed || PresentationSource.FromVisual(sprite) == null)) return;
        bool raised = alwaysOnTop || TemporarilyRaised;
        bool changed = Topmost != raised || (source != null && ((GetWindowLong(source.Handle, -20) & 8) != 0) != raised);
        if (Topmost != raised) Topmost = raised;
        if (source != null)
        {
            // Keep geometry/focus and avoid reordering WPF's hidden taskbar owner.
            // Closing ordinary settings must not reorder an unchanged layered window.
            bool nativeTopmost = (GetWindowLong(source.Handle, -20) & 8) != 0;
            if (force || nativeTopmost != raised)
                SetWindowPos(source.Handle, new IntPtr(raised ? -1 : 1), 0, 0, 0, 0, 0x213);
        }
        if (chat != null) chat.RefreshPlacement();
        if (actionCue != null) actionCue.SyncLayer();
        if (agentCue != null)
        {
            if (AlertLayerRaised) ClearAgentCue();
            else agentCue.SyncLayer();
        }
        if (thoughtPreview != null) thoughtPreview.RefreshPlacement();
        if (reminderBubble != null) reminderBubble.SyncLayer(raised);
        if (reminderBadge != null && reminderBadge.Topmost != raised) reminderBadge.Topmost = raised;
        if (reminderPreview != null) reminderPreview.SyncLayer(raised);
        // Include timer/appearance dialogs and nested chat settings. Only actual
        // layer transitions force a group reorder; ordinary timer starts do not.
        if (force || changed) OwnedWindowLayers.SyncChildren(this, raised);
    }

    private void RestoreForAlert()
    {
        if (!IsVisible) Show();
        // WPF IsVisible/WindowState can remain unchanged when Windows hides the HWND.
        // Explicitly restore native visibility without taking the user's keyboard focus.
        if (source != null && (!IsWindowVisible(source.Handle) || IsIconic(source.Handle)))
            ShowWindow(source.Handle, 4); // SW_SHOWNOACTIVATE
        WindowState = WindowState.Normal;
        Rect work = ChatAnchor().WorkArea;
        Left = Math.Max(work.Left, Math.Min(Left, work.Right - Width));
        Top = Math.Max(work.Top, Math.Min(Top, work.Bottom - Height));
        ApplyLayer(true);
        InvalidateVisual();
    }

    private IntPtr EnforceLayer(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WindowPosChanging = 0x0046;
        const int WindowPosChanged = 0x0047;
        const uint NoZOrder = 0x0004;
        if (message == WindowPosChanging && !TemporarilyRaised)
        {
            var position = (WindowPosition)Marshal.PtrToStructure(lParam, typeof(WindowPosition));
            if ((position.Flags & NoZOrder) == 0)
            {
                // Showing an owned popup can move its already correctly placed
                // owner behind that popup. Keep the character's HWND stationary.
                bool ownedPopup = false;
                foreach (Window owned in OwnedWindows)
                    if (new WindowInteropHelper(owned).Handle == position.InsertAfter) { ownedPopup = true; break; }
                if (ownedPopup && ((GetWindowLong(window, -20) & 8) != 0) == alwaysOnTop)
                    position.Flags |= NoZOrder;
                else if (!alwaysOnTop) position.InsertAfter = new IntPtr(1); // HWND_BOTTOM
                Marshal.StructureToPtr(position, lParam, false);
            }
        }
        if (message == WindowPosChanged && TemporarilyRaised && layerRestore == null)
        {
            // Let native owner/owned-window ordering finish before repairing the pair.
            // Do not poll or rewrite an in-progress topmost reorder: that can split it.
            layerRestore = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                try
                {
                    if (TemporarilyRaised && source != null && !source.IsDisposed &&
                        (!IsWindowVisible(source.Handle) || IsIconic(source.Handle) || (GetWindowLong(source.Handle, -20) & 8) == 0))
                        RestoreForAlert();
                }
                finally { layerRestore = null; }
            }));
        }
        return IntPtr.Zero;
    }

}
