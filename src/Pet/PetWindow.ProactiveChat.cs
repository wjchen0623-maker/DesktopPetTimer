using System.IO;
using System.Windows;

internal sealed partial class PetWindow
{
    private string ChatFolder { get { return Path.Combine(Path.GetDirectoryName(preferencesPath), "Chat"); } }

    private void RestoreProactiveChat()
    {
        try { if (new ChatStorage(ChatFolder).HasProactiveConsent()) EnsureChatController(); }
        catch (ChatException) { }
        catch (IOException) { }
        catch (System.UnauthorizedAccessException) { }
    }

    private void EnsureChatController()
    {
        if (chat != null) return;
        chat = new ChatController(this, ChatAnchor, ChatFolder, CanOfferProactiveChat, ReminderHint);
        if (alerting) chat.SetAlertActive(true);
    }

    private bool CanOfferProactiveChat()
    {
        if (!IsVisible || !IsEnabled || WindowState == WindowState.Minimized || deadline.HasValue || alerting || previewing ||
            reminderShowing || idleFrame != null || pressPoint.HasValue || singleClick.IsEnabled || sprite.ContextMenu.IsOpen || tray.ContextMenuStrip.Visible) return false;
        foreach (Window window in OwnedWindows) if (window.IsVisible) return false;
        return true;
    }
}
