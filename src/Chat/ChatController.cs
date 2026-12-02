using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

internal enum ProactiveAvailability { Ready, Busy, IdleAnimation }

internal sealed class ChatController : IDisposable
{
    private readonly Window pet;
    private readonly Func<PetChatAnchor> anchor;
    private readonly IChatModelClient client;
    private readonly ChatSession session;
    private readonly Func<ProactiveAvailability> getAvailability;
    private readonly Func<ReminderChatHint> hintProvider;
    private readonly Func<IList<ChatCharacter>> characters;
    private readonly Action<string> selectCharacter;
    private readonly HashSet<string> offeredHints = new HashSet<string>();
    private readonly DispatcherTimer proactiveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
    private ChatBubbleWindow bubble;
    private ChatWindow full;
    private ChatSettingsWindow settings;
    private bool visible, useFull, alertActive, disposed;
    private bool composingBeforeAlert;
    private DateTimeOffset nextOpening;
    private CancellationTokenSource openingRequest;
    private string opening, previousTopic;
    private int proactiveMinutes;
    internal bool BackupBusy { get { return session.BackupBusy; } }
    internal bool IsPreparingOpening { get { return openingRequest != null; } }

    internal ChatController(Window pet, Func<PetChatAnchor> anchor, ChatSession session, IChatModelClient settingsClient,
        Func<ProactiveAvailability> getAvailability = null, Func<ReminderChatHint> hintProvider = null,
        Func<IList<ChatCharacter>> characters = null, Action<string> selectCharacter = null)
    {
        this.pet = pet; this.anchor = anchor; this.session = session; this.client = settingsClient;
        this.getAvailability = getAvailability ?? delegate { return ProactiveAvailability.Busy; };
        this.hintProvider = hintProvider;
        this.characters = characters;
        this.selectCharacter = selectCharacter;
        useFull = session.Settings.FullWindow;
        session.Changed += OnChanged;
        pet.Closing += OnPetClosing;
        pet.LocationChanged += OnMoved;
        pet.SizeChanged += OnSized;
        proactiveTimer.Tick += async delegate { await CheckProactiveAsync(); };
        SyncProactiveTimer();
    }

    internal void Open()
    {
        if (disposed || session.BackupBusy) return;
        PauseProactive();
        visible = true;
        useFull = session.Settings.FullWindow;
        Present(true, true);
    }

    internal void OpenSettings()
    {
        if (disposed || session.BackupBusy) return;
        PauseProactive();
        if (settings != null)
        {
            if (!settings.IsVisible) settings.Show();
            settings.Activate(); return;
        }
        settings = new ChatSettingsWindow(session.Settings, session.Character, session.DefaultPersona, client, delegate(ChatSettings value, string persona)
        {
            session.SaveSettings(value, persona);
            useFull = value.FullWindow;
        });
        settings.Owner = full != null && full.IsVisible ? (Window)full : pet;
        settings.Topmost = anchor().Topmost;
        settings.Closed += delegate
        {
            settings = null;
            if (visible && !alertActive) Present(false, true);
        };
        PetDialogPlacement.Place(settings, anchor());
        settings.Show();
        settings.Activate();
    }

    private void OnChanged(object sender, EventArgs e)
    {
        if (disposed) return;
        SyncProactiveTimer();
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
                full = new ChatWindow(session, OpenSettings, SwitchToBubble, characters == null ? null : characters(), selectCharacter)
                    { Owner = pet, Topmost = anchor().Topmost };
                full.Closed += delegate { full = null; if (useFull) visible = false; };
                PetDialogPlacement.Place(full, anchor());
                full.Show();
            }
            else if (!full.IsVisible) full.Show();
            if (focus) full.FocusInput();
            return;
        }
        if (full != null) { var previous = full; full = null; previous.Close(); }
        EnsureBubble();
        ChatBubbleKind kind = session.Busy ? ChatBubbleKind.Thinking : compose ? ChatBubbleKind.Input :
            session.State == ChatState.Replied ? ChatBubbleKind.Reply : session.State == ChatState.Error ? ChatBubbleKind.Error : ChatBubbleKind.Input;
        bubble.Display(kind, focus);
    }

    private void EnsureBubble()
    {
        if (bubble != null) return;
        bubble = new ChatBubbleWindow(pet, session, anchor, Dismiss, OpenSettings, SwitchToFull);
        bubble.Closed += delegate
        {
            bubble = null;
            visible = false;
            if (opening != null) { opening = null; DeferOpening(2); }
        };
    }

    private void SyncProactiveTimer()
    {
        var config = session.Settings.Proactive;
        if (!config.Enabled)
        {
            if (proactiveTimer.IsEnabled) { PauseProactive(); proactiveTimer.Stop(); }
            return;
        }
        if (!proactiveTimer.IsEnabled || proactiveMinutes != config.IntervalMinutes)
        {
            proactiveMinutes = config.IntervalMinutes;
            DeferOpening();
            proactiveTimer.Start();
        }
    }

    private void DeferOpening(int intervals = 1)
    {
        nextOpening = session.Now.AddMinutes(session.Settings.Proactive.IntervalMinutes * intervals);
    }

    private ProactiveAvailability GetOpeningAvailability()
    {
        if (disposed || !session.Settings.Proactive.Enabled || visible || alertActive || session.Busy || session.BackupBusy ||
            (settings != null && settings.IsVisible) || session.HasDraft) return ProactiveAvailability.Busy;
        return getAvailability();
    }

    internal async Task CheckProactiveAsync()
    {
        if (!proactiveTimer.IsEnabled || disposed || openingRequest != null || opening != null) return;
        var availability = GetOpeningAvailability();
        if (availability == ProactiveAvailability.Busy) DeferOpening();
        // Automatic animations may run more often than the chat interval. Wait for the next tick without restarting it.
        if (availability != ProactiveAvailability.Ready) return;
        var config = session.Settings.Proactive;
        if (session.Now < nextOpening || config.IsQuiet(session.Now.ToLocalTime().Hour)) return;
        DeferOpening();
        // 临近日程优先用本地固定句式开口：不申请模型请求、不占每日额度。
        ReminderChatHint hint = session.Settings.ReminderTopics && hintProvider != null ? hintProvider() : null;
        if (hint != null && offeredHints.Add(hint.EventId))
        {
            opening = hint.Greeting;
            EnsureBubble();
            bubble.DisplayOpening(opening, AcceptOpening);
            OwnedWindowLayers.SyncChildren(pet, anchor().Topmost);
            return;
        }
        var topic = ChatTopic.Next(config, previousTopic);
        if (topic == null) return;
        using (var request = new CancellationTokenSource())
        {
            openingRequest = request;
            try
            {
                var text = await session.GenerateOpeningAsync(topic, request.Token);
                if (text == null || request.IsCancellationRequested || GetOpeningAvailability() != ProactiveAvailability.Ready ||
                    !session.Settings.Proactive.Includes(topic.Id) || session.Settings.Proactive.IsQuiet(session.Now.ToLocalTime().Hour)) return;
                previousTopic = topic.Id;
                opening = text;
                EnsureBubble();
                bubble.DisplayOpening(text, AcceptOpening);
                OwnedWindowLayers.SyncChildren(pet, anchor().Topmost);
            }
            finally { openingRequest = null; }
        }
    }

    private void AcceptOpening()
    {
        var text = opening;
        if (text == null || !session.Settings.Proactive.Enabled) return;
        CloseOpening();
        session.AcceptOpening(text);
        Open();
    }

    private void CloseOpening()
    {
        if (opening == null) return;
        opening = null;
        if (bubble != null && bubble.IsVisible) bubble.Conceal();
    }

    private void PauseProactive()
    {
        if (proactiveTimer.IsEnabled) DeferOpening();
        if (openingRequest != null) openingRequest.Cancel();
        CloseOpening();
    }

    private void SwitchToFull() { useFull = true; visible = true; Present(true, false); }
    internal void OpenConversationList()
    {
        if (disposed || session.BackupBusy) return;
        PauseProactive();
        SwitchToFull();
    }
    private void SwitchToBubble() { useFull = false; visible = true; Present(true, true); }
    private void Dismiss()
    {
        if (opening != null) { CloseOpening(); DeferOpening(2); return; }
        visible = false;
        if (proactiveTimer.IsEnabled) DeferOpening();
        if (bubble != null) bubble.Conceal();
        if (full != null && full.IsVisible) full.Hide();
        session.SaveDraft();
    }

    internal void Conceal()
    {
        if (disposed) return;
        PauseProactive();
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
            PauseProactive();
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
        PauseProactive();
        proactiveTimer.Stop();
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
