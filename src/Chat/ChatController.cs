using System;
using System.Windows;

internal sealed class ChatController : IDisposable
{
    private readonly Window pet;
    private readonly Func<PetChatAnchor> anchor;
    private readonly IChatModelClient client;
    private readonly ChatSession session;
    private ChatBubbleWindow bubble;
    private ChatWindow full;
    private ChatSettingsWindow settings;
    private bool visible, useFull, alertActive, disposed;
    private bool composingBeforeAlert;

    internal ChatController(Window pet, Func<PetChatAnchor> anchor, string folder)
        : this(pet, anchor, new ChatSession(new ChatStorage(folder), new ChatModelClient()), new ChatModelClient()) { }

    internal ChatController(Window pet, Func<PetChatAnchor> anchor, ChatSession session, IChatModelClient settingsClient)
    {
        this.pet = pet; this.anchor = anchor; this.session = session; this.client = settingsClient;
        useFull = session.Settings.FullWindow;
        session.Changed += OnChanged;
        pet.Closing += OnPetClosing;
        pet.LocationChanged += OnMoved;
        pet.SizeChanged += OnSized;
    }

    internal void Open()
    {
        if (disposed) return;
        visible = true;
        useFull = session.Settings.FullWindow;
        Present(true, true);
    }

    internal void OpenSettings()
    {
        if (settings != null)
        {
            if (!settings.IsVisible) settings.Show();
            settings.Activate(); return;
        }
        settings = new ChatSettingsWindow(session.Settings, client, delegate(ChatSettings value)
        {
            session.SaveSettings(value);
            useFull = value.FullWindow;
        });
        settings.Owner = full != null && full.IsVisible ? (Window)full : pet;
        settings.Topmost = anchor().Topmost;
        settings.Closed += delegate
        {
            settings = null;
            if (visible && !alertActive) Present(false, true);
        };
        settings.Show();
        settings.Activate();
    }

    private void OnChanged(object sender, EventArgs e)
    {
        if (disposed) return;
        if (visible && !alertActive) Present(false, false);
    }

    private void Present(bool focus, bool compose)
    {
        if (disposed || alertActive || !visible) return;
        if (useFull)
        {
            if (bubble != null && bubble.IsVisible) bubble.Conceal();
            if (full == null)
            {
                full = new ChatWindow(session, OpenSettings, SwitchToBubble) { Owner = pet, Topmost = anchor().Topmost };
                full.Closed += delegate { full = null; if (useFull) visible = false; };
                full.Show();
            }
            else if (!full.IsVisible) full.Show();
            if (focus) full.FocusInput();
            return;
        }
        if (full != null) { var previous = full; full = null; previous.Close(); }
        if (bubble == null)
        {
            bubble = new ChatBubbleWindow(pet, session, anchor, Dismiss, OpenSettings, SwitchToFull);
            bubble.Closed += delegate { bubble = null; visible = false; };
        }
        ChatBubbleKind kind = session.Busy ? ChatBubbleKind.Thinking : compose ? ChatBubbleKind.Input :
            session.State == ChatState.Replied ? ChatBubbleKind.Reply : session.State == ChatState.Error ? ChatBubbleKind.Error : ChatBubbleKind.Input;
        bubble.Display(kind, focus);
    }

    private void SwitchToFull() { useFull = true; visible = true; Present(true, false); }
    private void SwitchToBubble() { useFull = false; visible = true; Present(true, true); }
    private void Dismiss()
    {
        visible = false;
        if (bubble != null) bubble.Conceal();
        if (full != null && full.IsVisible) full.Hide();
        session.SaveDraft();
    }

    internal void Conceal()
    {
        if (disposed) return;
        Dismiss();
        // A deliberate switch to timer settings also tucks away model settings;
        // keep the instance so unsubmitted edits survive reopening that page.
        if (settings != null && settings.IsVisible) settings.Hide();
    }

    internal void SetAlertActive(bool active)
    {
        if (active && !alertActive) composingBeforeAlert = bubble != null && bubble.IsVisible && bubble.Kind == ChatBubbleKind.Input;
        alertActive = active;
        if (active)
        {
            if (bubble != null && bubble.IsVisible) bubble.Conceal();
            if (full != null && full.IsVisible) full.Hide();
        }
        else if (visible)
        {
            Present(false, composingBeforeAlert);
            // Show() restores the chat after the pet has already returned to its
            // normal layer. Reapply native ordering without activating the chat.
            OwnedWindowLayers.SyncChildren(pet, anchor().Topmost);
        }
    }

    private void OnMoved(object sender, EventArgs e) { RefreshPlacement(); }
    private void OnSized(object sender, SizeChangedEventArgs e) { RefreshPlacement(); }
    private void OnPetClosing(object sender, System.ComponentModel.CancelEventArgs e) { Dispose(); }
    internal void RefreshPlacement()
    {
        if (disposed) return;
        if (bubble != null && bubble.IsVisible) bubble.Reposition();
        if (full != null) full.Topmost = anchor().Topmost;
        if (settings != null) settings.Topmost = anchor().Topmost;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        session.Changed -= OnChanged;
        pet.Closing -= OnPetClosing;
        pet.LocationChanged -= OnMoved;
        pet.SizeChanged -= OnSized;
        if (settings != null) settings.Close();
        if (bubble != null) bubble.Close();
        if (full != null) full.Close();
        session.Dispose();
        client.Dispose();
    }
}
