using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

internal sealed partial class PetWindow
{
    private Window dialogRoles;

    internal void ToggleDialogRoles(Window dialog, Button avatar)
    {
        if (dialogRoles != null)
        {
            bool same = dialogRoles.Owner == dialog;
            dialogRoles.Close();
            if (same) return;
        }

        // An owned panel follows the normal window layer and leaves the dialog's layout untouched.
        var side = new Window
        {
            Owner = dialog, Topmost = dialog.Topmost, WindowStyle = WindowStyle.None,
            AllowsTransparency = true, Background = Brushes.Transparent, ShowActivated = false,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height,
            Width = ChatRoleSidebar.PreferredWidth
        };
        ChatUi.Resources(side, true);
        var sidebar = new ChatRoleSidebar(avatar, AvailableChatCharacters(), appearance.Character.id,
            new ChatRoleOrder(new ChatStorage(ChatFolder)), delegate(ChatCharacter choice)
            {
                side.Close();
                if (choice.Id == appearance.Character.id) return;
                if (chat != null && chat.BackupBusy)
                {
                    DialogTheme.Message(dialog, "切换角色", "请等当前备份或同步结束后再切换角色。");
                    return;
                }
                ApplyRoomAppearance(RememberedLook(choice.Pack));
                if (dialog.IsVisible) dialog.Activate();
            });
        side.Content = sidebar;
        sidebar.Visibility = Visibility.Visible;
        dialogRoles = side;
        EventHandler move = delegate { PlaceDialogRoles(dialog, side, sidebar); };
        SizeChangedEventHandler resize = delegate { move(null, null); };
        DependencyPropertyChangedEventHandler hide = delegate { if (!dialog.IsVisible && dialogRoles == side) side.Close(); };
        KeyEventHandler escape = delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (!sidebar.CancelDrag()) side.Close();
        };
        dialog.LocationChanged += move;
        dialog.SizeChanged += resize;
        dialog.IsVisibleChanged += hide;
        dialog.PreviewKeyDown += escape;
        side.PreviewKeyDown += escape;
        side.Closed += delegate
        {
            dialog.LocationChanged -= move;
            dialog.SizeChanged -= resize;
            dialog.IsVisibleChanged -= hide;
            dialog.PreviewKeyDown -= escape;
            dialogRoles = null;
            avatar.Tag = null;
        };
        PlaceDialogRoles(dialog, side, sidebar);
        side.Show();
        sidebar.Roles.ScrollIntoView(sidebar.Roles.SelectedItem);
    }

    private void PlaceDialogRoles(Window dialog, Window side, ChatRoleSidebar sidebar)
    {
        var source = PresentationSource.FromVisual(dialog);
        if (source == null) return;
        var fromDevice = source.CompositionTarget.TransformFromDevice;
        var screen = Forms.Screen.FromHandle(new WindowInteropHelper(dialog).Handle).WorkingArea;
        var work = new Rect(fromDevice.Transform(new Point(screen.Left, screen.Top)),
            fromDevice.Transform(new Point(screen.Right, screen.Bottom)));
        double right = dialog.Left + dialog.ActualWidth;
        double leftSpace = dialog.Left - work.Left, rightSpace = work.Right - right;
        bool left = leftSpace >= side.Width ? rightSpace < side.Width ||
            dialog.Left + dialog.ActualWidth / 2 < ChatAnchor().Head.X : leftSpace > rightSpace;
        double height = Math.Min(work.Height, dialog.ActualHeight);
        sidebar.Position(left, side.Width, height);
        side.Left = Math.Max(work.Left, Math.Min(left ? dialog.Left - side.Width : right, work.Right - side.Width));
        side.Top = Math.Max(work.Top, Math.Min(dialog.Top, work.Bottom - height));
    }
}
