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
    private readonly Func<bool, bool, ReminderChatHint> hintProvider;
    private readonly Func<ReminderChatHint, bool> claimHint, hintCurrent;
    private readonly Func<IList<ChatCharacter>> characters;
    private readonly Action<string> selectCharacter;
    private readonly Action openRoom;
    private ReminderChatHint openingHint, conversationHint;
    private ChatTurn reminderTurn;
    private string reminderConversation;
    internal Action<Window,ReminderChatHint> FollowReminder;
    internal ChatSession ReminderSession { get { return session; } }
    private ChatTopicReference openingMaterial;
    private string openingConversation;
    private readonly DispatcherTimer proactiveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer memoryTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer knowledgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
    private ChatBubbleWindow bubble;
    private ChatWindow full;
    private ChatSettingsWindow settings;
    private bool visible, useFull, alertActive, disposed;
    private bool composingBeforeAlert;
    private DateTimeOffset nextOpening;
    private CancellationTokenSource openingRequest;
    private string opening, previousTopic;
    private string openingOfferId;
    private int proactiveMinutes;
    private int modelConnectionVersion;
    private bool habitDeferred;
    internal bool? VisibleChatMode { get { return visible && !alertActive ? useFull : (bool?)null; } }
    internal bool BackupBusy { get { return session.BackupBusy; } }
    internal bool IsPreparingOpening { get { return openingRequest != null; } }

    internal ChatController(Window pet, Func<PetChatAnchor> anchor, ChatSession session, IChatModelClient settingsClient,
        Func<ProactiveAvailability> getAvailability = null, Func<bool, bool, ReminderChatHint> hintProvider = null,
        Func<IList<ChatCharacter>> characters = null, Action<string> selectCharacter = null,
        Func<ReminderChatHint, bool> claimHint = null, Func<ReminderChatHint, bool> hintCurrent = null, Action openRoom = null)
    {
        this.pet = pet; this.anchor = anchor; this.session = session; this.client = settingsClient;
        this.getAvailability = getAvailability ?? delegate { return ProactiveAvailability.Busy; };
        this.hintProvider = hintProvider;
        this.claimHint = claimHint;
        this.hintCurrent = hintCurrent;
        this.characters = characters;
        this.selectCharacter = selectCharacter;
        this.openRoom = openRoom;
        useFull = session.Settings.FullWindow;
        modelConnectionVersion = session.ModelConnectionVersion;
        session.Changed += OnChanged;
        pet.Closing += OnPetClosing;
        pet.LocationChanged += OnMoved;
        pet.SizeChanged += OnSized;
        proactiveTimer.Tick += async delegate { await CheckProactiveAsync(); };
        memoryTimer.Tick += async delegate { await CheckMemoryAnalysisAsync(); };
        knowledgeTimer.Tick += async delegate { await CheckKnowledgeSyncAsync(); };
        SyncProactiveTimer();
        SyncMemoryTimer();
        SyncKnowledgeTimer();
    }

    internal void Open()
    {
        if (disposed || session.BackupBusy && !session.CancelMemoryAnalysis()) return;
        PauseProactive();
        visible = true;
        useFull = session.Settings.FullWindow;
        Present(true, true);
    }

    internal void OpenSettings()
    {
        if (disposed || session.BackupBusy && !session.CancelMemoryAnalysis()) return;
        PauseProactive();
        if (settings != null)
        {
            if (!settings.IsVisible) settings.Show();
            settings.Activate(); return;
        }
        AttachSettings(new ChatSettingsWindow(session, client));
        PetDialogPlacement.Place(settings, anchor());
        settings.Show();
        settings.Activate();
    }

    // Keep the editor (including unsaved global fields) alive when a role switch replaces this controller.
    internal ChatSettingsWindow DetachSettings()
    {
        var editor = settings;
        if (editor == null) return null;
        settings = null;
        editor.Closed -= SettingsClosed;
        if (editor.Owner != pet) editor.Owner = pet;
        return editor;
    }

    internal void AttachSettings(ChatSettingsWindow editor)
    {
        settings = editor;
        editor.BindCharacter(session, client);
        editor.Owner = full != null && full.IsVisible ? (Window)full : pet;
        editor.Topmost = anchor().Topmost;
        editor.Closed += SettingsClosed;
    }

    private void SettingsClosed(object sender, EventArgs e)
    {
        if (settings.Saved) useFull = session.Settings.FullWindow;
        settings = null;
        if (visible && !alertActive && !disposed) Present(false, true);
    }

    private void OnChanged(object sender, EventArgs e)
    {
        if (disposed) return;
        if (modelConnectionVersion != session.ModelConnectionVersion)
        {
            modelConnectionVersion = session.ModelConnectionVersion;
            PauseProactive();
        }
        SyncProactiveTimer();
        SyncMemoryTimer();
        SyncKnowledgeTimer();
        if (openingOfferId != null && session.CurrentOptions.BlockOrdinaryOpenings) CloseOpening();
        if (conversationHint != null && (reminderConversation != session.CurrentConversation.Id ||
            !session.History.Contains(reminderTurn) || !session.Settings.AllowsReminder(conversationHint) ||
            session.CurrentOptions.BlockReminderOpenings)) ClearReminderLink();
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
                full = new ChatWindow(session, OpenSettings, SwitchToBubble, characters == null ? null : characters(), selectCharacter, openRoom)
                    { Owner = pet, Topmost = anchor().Topmost };
                full.Closed += delegate { full = null; if (useFull) visible = false; };
                PetDialogPlacement.Place(full, anchor());
                full.Show();
                if (settings != null && settings.IsVisible) settings.Owner = full;
            }
            else if (!full.IsVisible) full.Show();
            full.SetReminderFollowUp(ConversationFollowUp(full));
            if (focus) full.FocusInput();
            return;
        }
        if (full != null) { var previous = full; full = null; previous.Close(); }
        EnsureBubble();
        ChatBubbleKind kind = session.Busy ? ChatBubbleKind.Thinking : compose ? ChatBubbleKind.Input :
            session.State == ChatState.Replied ? ChatBubbleKind.Reply : session.State == ChatState.Error ? ChatBubbleKind.Error : ChatBubbleKind.Input;
        bubble.FollowReminder = ConversationFollowUp(bubble);
        bubble.Display(kind, focus);
    }

    private void EnsureBubble()
    {
        if (bubble != null) return;
        bubble = new ChatBubbleWindow(pet, session, anchor, Dismiss, OpenSettings, SwitchToFull, openRoom,
            characters == null ? null : characters(), selectCharacter);
        bubble.Closed += delegate
        {
            bubble = null;
            visible = false;
            if (opening != null) { CloseOpening("ignored"); DeferOpening(2); }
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
        habitDeferred = false;
    }

    private void SyncMemoryTimer()
    {
        if (session.CurrentOptions.AutomaticMemoryAnalysis || session.CurrentOptions.AutomaticMemoryOrganization) memoryTimer.Start();
        else memoryTimer.Stop();
    }

    internal async Task CheckMemoryAnalysisAsync()
    {
        if (disposed || !memoryTimer.IsEnabled || visible || alertActive || session.Busy || session.BackupBusy || session.HasDraft || openingRequest != null || opening != null ||
            (settings != null && settings.IsVisible) || getAvailability() != ProactiveAvailability.Ready) return;
        try
        {
            session.OrganizeMemory(true);
            if (session.CurrentOptions.AutomaticMemoryAnalysis) await session.AnalyzeMemoryAsync(true);
        }
        catch (ChatException) { }
        catch (OperationCanceledException) { }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void SyncKnowledgeTimer()
    {
        try
        {
            if (session.LoadKnowledgeSync().Options.Automatic) { knowledgeTimer.Start(); return; }
        }
        catch (ChatException) { }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
        knowledgeTimer.Stop();
    }

    internal async Task CheckKnowledgeSyncAsync()
    {
        if (disposed || !knowledgeTimer.IsEnabled || visible || alertActive || session.Busy || session.BackupBusy || session.HasDraft || openingRequest != null || opening != null ||
            (settings != null && settings.IsVisible) || getAvailability() != ProactiveAvailability.Ready) return;
        try { await session.ExchangeKnowledgeAsync(true); }
        catch (ChatException) { }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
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
        var settingsNow = session.Settings;
        ReminderChatHint hint = hintProvider == null || session.CurrentOptions.BlockReminderOpenings ||
            (!settingsNow.ReminderTopics && !settingsNow.ReminderHistoryTopics) ? null :
            hintProvider(settingsNow.ReminderTopics, settingsNow.ReminderHistoryTopics);
        int habitDelay = hint == null && !habitDeferred ? session.AdaptiveOpeningDelay() : 0;
        if (habitDelay > 0)
        {
            nextOpening = session.Now.AddMinutes(habitDelay);
            habitDeferred = true;
            return;
        }
        DeferOpening();
        if (hint != null && (claimHint == null || !claimHint(hint))) return;
        if (hint == null && !session.CanOfferOpening()) return;
        var plan = hint == null ? session.PlanOpening(config, previousTopic) : null;
        var topic = plan == null ? null : plan.Topic;
        if (hint == null && plan == null) return;
        ChatTopicSelection material = null;
        string conversation = session.CurrentConversation.Id;
        bool useModel = hint == null || (hint.AllowModel && settingsNow.ReminderModelGreetings);
        string text = hint == null ? null : hint.Greeting;
        if (useModel)
        {
            using (var request = new CancellationTokenSource())
            {
                openingRequest = request;
                try
                {
                    if (hint == null)
                    {
                        await session.RefreshDueTopicFeedAsync(request.Token);
                        if (request.IsCancellationRequested || GetOpeningAvailability() != ProactiveAvailability.Ready) return;
                        material = session.FindTopicMaterial(topic);
                    }
                    string generated = await session.GenerateOpeningAsync(topic, request.Token, hint, material, plan);
                    if (request.IsCancellationRequested || GetOpeningAvailability() != ProactiveAvailability.Ready ||
                        session.Settings.Proactive.IsQuiet(session.Now.ToLocalTime().Hour)) return;
                    if (hint == null || session.Settings.ReminderModelGreetings) text = generated ?? text;
                }
                finally { openingRequest = null; }
            }
        }
        if (text == null || conversation != session.CurrentConversation.Id) return;
        if (hint != null && !CanShowHint(hint, conversation)) return;
        if (topic != null)
        {
            if (!session.Settings.Proactive.Includes(topic.Id) || session.CurrentOptions.BlockOrdinaryOpenings) return;
            openingOfferId = session.RecordOpeningShown(plan, text);
            if (openingOfferId == null) return;
            previousTopic = topic.Id;
        }
        openingHint = hint;
        openingMaterial = material == null ? null : material.Reference;
        openingConversation = conversation;
        opening = text;
        EnsureBubble();
        bubble.FollowReminder = FollowAction(bubble,hint,conversation);
        bubble.DisplayOpening(text, AcceptOpening, openingMaterial,
            hint == null ? (Action)RejectTopic : null, ExpireOpening, hint == null ? (Action)RejectDirection : null);
        OwnedWindowLayers.SyncChildren(pet, anchor().Topmost);
    }

    private bool CanShowHint(ReminderChatHint hint, string conversation)
    {
        return !disposed && conversation == session.CurrentConversation.Id && !session.CurrentOptions.BlockReminderOpenings &&
            session.Settings.AllowsReminder(hint) && hintCurrent != null && hintCurrent(hint);
    }

    private Action FollowAction(Window owner, ReminderChatHint hint, string conversation)
    {
        if (hint == null || FollowReminder == null) return null;
        return delegate
        {
            if (CanShowHint(hint,conversation)) FollowReminder(owner,hint);
            else if (!disposed) DialogTheme.Message(owner,"日程跟进","日程或会话已变化，请从日程列表重新查看。");
        };
    }

    private Action ConversationFollowUp(Window owner)
    {
        return conversationHint == null || session.Busy ? null : FollowAction(owner,conversationHint,reminderConversation);
    }

    private void ClearReminderLink()
    {
        conversationHint = null;
        reminderTurn = null;
        reminderConversation = null;
    }

    internal void AfterReminderFollowUp(bool compose, bool changed, ChatUserProfile previousProfile)
    {
        if (disposed) return;
        if (changed && openingHint != null && !CanShowHint(openingHint,openingConversation)) CloseOpening();
        if (changed && conversationHint != null && !CanShowHint(conversationHint,reminderConversation)) ClearReminderLink();
        if (full != null) full.RefreshAfterReminder(previousProfile);
        if (compose) { PauseProactive(); visible = true; Present(true,true); }
        else if (visible && !alertActive) Present(false,false);
    }

    private void AcceptOpening()
    {
        var text = opening;
        if (text == null || !session.Settings.Proactive.Enabled) return;
        if (openingHint != null && !CanShowHint(openingHint, openingConversation)) { CloseOpening(); return; }
        // 授权模型生成问候不等同于授权之后的聊天反复发送日程。后续资料由用户自行选择。
        var hint = openingHint;
        string offerId = openingOfferId;
        if (openingHint == null)
        {
            if (session.CurrentOptions.BlockOrdinaryOpenings) { CloseOpening(); return; }
            session.RecordTopicFeedback(previousTopic, true);
            session.RecordOpeningOutcome(openingOfferId, "accepted");
            openingOfferId = null;
        }
        session.RecordChatActivity(session.Now);
        var material = openingMaterial;
        CloseOpening();
        ClearReminderLink();
        session.AcceptOpening(text, hint != null, material, offerId);
        if (hint != null && session.History.Count > 0)
        {
            reminderTurn = session.History[session.History.Count - 1];
            conversationHint = hint;
            reminderConversation = session.CurrentConversation.Id;
        }
        Open();
    }

    private void RejectTopic()
    {
        if (opening == null || openingHint != null) return;
        session.RecordTopicFeedback(previousTopic, false);
        CloseOpening("rejected");
        DeferOpening(2);
    }

    private void RejectDirection()
    {
        if (opening == null || openingHint != null) return;
        CloseOpening("direction-rejected");
        DeferOpening(2);
    }

    private void ExpireOpening()
    {
        if (opening == null) return;
        CloseOpening("ignored");
        DeferOpening(2);
    }

    private void CloseOpening(string outcome = "ignored")
    {
        if (opening == null) return;
        if (openingOfferId != null) session.RecordOpeningOutcome(openingOfferId, outcome);
        openingOfferId = null;
        opening = null;
        openingHint = null;
        openingMaterial = null;
        openingConversation = null;
        if (bubble != null && bubble.IsVisible) bubble.Conceal();
    }

    private void PauseProactive()
    {
        if (proactiveTimer.IsEnabled) DeferOpening();
        if (openingRequest != null) openingRequest.Cancel();
        CloseOpening();
    }

    internal void ResumeInMode(bool fullWindow, bool focus = false)
    {
        useFull = fullWindow;
        visible = true;
        Present(focus, true);
    }

    private void SwitchToFull() { useFull = true; visible = true; Present(true, false); }
    internal void OpenConversationList()
    {
        if (disposed || session.BackupBusy && !session.CancelMemoryAnalysis()) return;
        PauseProactive();
        SwitchToFull();
    }
    private void SwitchToBubble() { useFull = false; visible = true; Present(true, true); }
    private void Dismiss()
    {
        if (opening != null) { CloseOpening("later"); DeferOpening(2); return; }
        visible = false;
        if (proactiveTimer.IsEnabled) DeferOpening();
        if (bubble != null) bubble.Conceal();
        if (full != null && full.IsVisible) full.Hide();
        session.SaveDraft();
    }

    internal bool TryActivateOpening()
    {
        return !disposed && opening != null && bubble != null && bubble.TryActivateOpening();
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
        memoryTimer.Stop();
        knowledgeTimer.Stop();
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
