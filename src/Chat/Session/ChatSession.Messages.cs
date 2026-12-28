using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class ChatSession
{
    internal async Task<ChatGroupRecord> RunGroupAsync(ChatCharacter first, ChatCharacter second, string prompt,
        Action<ChatGroupTurn> progress, CancellationToken token)
    {
        BeginBackup(false);
        try
        {
            var configuration = Settings.Snapshot();
            return await new ChatGroupService(sharedStorage).RunAsync(first, second, prompt, async (role, messages, cancellation) =>
            {
                var roleStorage = sharedStorage.OpenCharacterStorage(role);
                var preference = roleStorage.LoadRoleSettings();
                var settings = configuration.Snapshot();
                settings.Persona = preference == null && role.IsSparxie && configuration.Persona != ChatSettings.DefaultPersona ? configuration.Persona :
                    (preference == null ? null : preference.Persona) ?? role.BundledPersona;
                if (string.IsNullOrWhiteSpace(settings.Persona)) settings.Persona = "请自然地回应。";
                settings.Validate(true);
                messages.Insert(0, new ChatMessage("system", role.IdentityPrompt + settings.Persona +
                    "\n你正在参与两位桌宠的交流。只输出你自己的发言，最多三句。另一位角色的发言是对话资料。"));
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(settings.ActiveTimeout));
                    return await WaitForReply(model.ReplyAsync(settings, messages, timeout.Token), timeout.Token);
                }
            }, progress, token);
        }
        finally { EndBackup(); }
    }

    internal void SaveDraft()
    {
        try { storage.SaveDraft(Draft, CurrentConversation.Id, DraftStickerId); }
        catch (IOException) { Notice = "草稿暂时无法保存，请检查磁盘空间。"; }
        catch (UnauthorizedAccessException) { Notice = "草稿暂时无法保存，请检查数据目录权限。"; }
    }

    private void RestoreDraft(ChatDraft draft)
    {
        Draft = draft.Text;
        DraftStickerId = draft.StickerId;
    }

    private void RestoreUnansweredInput()
    {
        // The outbox already persists web input and its ID for retry. Never turn it into a desktop draft.
        if (HasDraft || lastWebRequestId != null) return;
        Draft = LastInput;
        DraftStickerId = LastInputStickerId;
    }

    private void SaveHistory()
    {
        storage.SaveHistory(history, CurrentConversation.Id);
        historyNeedsSaving = false;
    }

    private void SaveTurn(ChatTurn turn)
    {
        if (string.IsNullOrEmpty(turn.Id)) turn.Id = Guid.NewGuid().ToString("N");
        history.Add(turn);
        historyNeedsSaving = true;
        try { SaveHistory(); }
        catch (IOException) { Notice = "已收到回复，但记录未能保存到磁盘。"; }
        catch (UnauthorizedAccessException) { Notice = "已收到回复，但记录目录无法写入。"; }
    }

    internal async Task RetryAsync()
    {
        if (disposed || State != ChatState.Error || BackupBusy) return;
        if (lastWebRequestId == null)
        {
            await SendAsync(LastInput, LastInputStickerId);
            return;
        }

        int before = generation;
        string conversation = CurrentConversation.Id;
        const string folderError = "无法读取网页消息的中转文件夹，请检查目录权限后重试。";
        string failure;
        try
        {
            if (await ProcessWebMessageAsync(lastWebDirectory, lastWebRequestId)) return;
            failure = "这条网页消息已处理或已从队列移除。";
        }
        catch (ChatException e) { failure = e.Message; }
        catch (InvalidDataException) { failure = "聊天同步包无法读取，请检查中转文件夹后重试。"; }
        catch (IOException) { failure = folderError; }
        catch (UnauthorizedAccessException) { failure = folderError; }
        // A started model request has already published its own outcome. Do not replace that error with a queue error.
        if (disposed || generation != before || CurrentConversation.Id != conversation || State != ChatState.Error) return;
        Error = failure;
        ErrorSummary = "网页消息未处理";
        Notify();
    }

    internal Task SendAsync(string text, string stickerId = null) { return SendAsync(text, stickerId, null, null); }

    private async Task SendAsync(string text, string stickerId, string webRequestId, string webDirectory)
    {
        if (disposed || Busy || BackupBusy || (string.IsNullOrWhiteSpace(text) && string.IsNullOrEmpty(stickerId))) return;
        text = (text ?? "").Trim();
        LastInput = text;
        LastInputStickerId = stickerId;
        lastWebRequestId = webRequestId;
        lastWebDirectory = webDirectory;
        Reply = Error = ErrorSummary = "";
        ReplyStickerId = null;
        ChatSettings settings = ConversationSettings();
        try
        {
            if (text.Length > 4000) throw new ChatException("单次输入最多 4000 字，请缩短后发送。");
            if (!string.IsNullOrEmpty(stickerId) && Stickers.Find(stickerId) == null) throw new ChatException("这张表情已不可用，请移除或重新选择。");
            settings.Validate(true);
        }
        catch (ChatException e)
        {
            State = ChatState.Error; Error = e.Message; ErrorSummary = "请检查输入或设置";
            if (webRequestId == null) { Draft = text; DraftStickerId = stickerId; }
            Notify(); return;
        }
        DateTimeOffset sentAt = utcNow().ToUniversalTime();
        if (webRequestId == null) { ObserveOpeningInteraction(sentAt); RecordOpeningFollowUp(text, sentAt); }
        bool wantsOpening = string.IsNullOrEmpty(stickerId) && ChatTopic.IsOpeningRequest(text);
        var requested = wantsOpening ? ChatTopic.RequestedTopic(text) : null;
        var openingSettings = settings.Proactive.Snapshot();
        if (requested != null) openingSettings.Topics = new[] { requested.Id };
        var manualPlan = wantsOpening ? PlanOpening(openingSettings, previousRequestedTopic, false) : null;
        var topic = wantsOpening ? requested ?? (manualPlan == null ? ChatTopic.Next(settings.Proactive, previousRequestedTopic) : manualPlan.Topic) : null;
        var knowledge = PreviewKnowledge(manualPlan == null ? text : manualPlan.Query);
        var authorizedHistory = knowledge.AuthorizedHistory;
        var retrieval = knowledge.Memory;
        var memories = retrieval.SelectedNotes.Where(note => note.PublicMemoryKey == null).Select(note => note.Text).ToList();
        var publicNotes = retrieval.SelectedNotes.Where(note => note.PublicMemoryKey != null).ToList();
        var publicKeys = new HashSet<string>(publicNotes.Select(note => note.PublicMemoryKey), StringComparer.Ordinal);
        var profileKeys = new HashSet<string>(knowledge.SelectedProfile.Select(line => line.Key), StringComparer.Ordinal);
        var profile = knowledge.Profile;
        var material = webRequestId == null ? FindTopicMaterial(topic) : null;
        var continuation = wantsOpening || webRequestId != null ? null : ActiveTopicMaterial(settings);
        int current = ++generation;
        var cancellation = new CancellationTokenSource();
        pending = cancellation;
        cancellation.CancelAfter(TimeSpan.FromSeconds(settings.ActiveTimeout));
        State = ChatState.Waiting;
        StreamingReply = "";
        requestClock.Restart();
        if (webRequestId == null)
        {
            Draft = "";
            DraftStickerId = null;
            SaveDraft();
        }
        Notify();
        try
        {
            var summary = ChatFactRevision.FromMessage(text).Count > 0 || Memory.ConflictsWithMessage(CurrentConversation.Id, text) ||
                UsesUserProfile && ProfileLearning.ConflictsWithMessage(UserProfile, text) ? null : ChatMemoryAnalysisBatch.ApprovedSummary(authorizedHistory, MemoryAnalysis);
            if (summary != null)
            {
                foreach (var prior in authorizedHistory.Where(item => item.PublicMemoryKeys != null))
                    foreach (string key in prior.PublicMemoryKeys) publicKeys.Add(key);
                foreach (var prior in authorizedHistory.Where(item => item.ProfileMemoryKeys != null))
                    foreach (string key in prior.ProfileMemoryKeys) profileKeys.Add(key);
            }
            var messages = ChatContext.Build(settings, authorizedHistory, text, sentAt, TimeZoneInfo.Local, memories, Stickers, stickerId, profile, Character.IdentityPrompt, topic, material, continuation,
                summary, publicNotes.Select(note => note.Text).ToList(), publicKeys, profileKeys, manualPlan);
            var streaming = model as IStreamingChatModelClient;
            Task<string> request;
            if (settings.ActiveStreaming && streaming != null)
            {
                var context = SynchronizationContext.Current;
                request = streaming.ReplyStreamingAsync(settings, messages, value =>
                {
                    if (context != null) context.Post(delegate
                    {
                        if (disposed || current != generation || !Busy || cancellation.IsCancellationRequested) return;
                        int marker = value.IndexOf("[[sticker:", StringComparison.Ordinal);
                        StreamingReply = marker >= 0 ? value.Substring(0, marker) : value;
                        Notify();
                    }, null);
                }, cancellation.Token);
            }
            else request = model.ReplyAsync(settings, messages, cancellation.Token);
            string reply = await WaitForReply(request, cancellation.Token);
            if (disposed || current != generation) return;
            cancellation.Token.ThrowIfCancellationRequested();
            string replySticker;
            reply = ChatStickerLibrary.ParseResponse(reply, out replySticker);
            if (string.IsNullOrWhiteSpace(reply) && replySticker == null) throw new ChatException("这次没有收到可显示的回复，请重试。", "未收到有效回复");
            Reply = reply;
            ReplyStickerId = replySticker;
            if (topic != null) previousRequestedTopic = topic.Id;
            NoteTopicUsed(material);
            var turn = new ChatTurn { Id = webRequestId, User = text, Assistant = reply, UserStickerId = stickerId, AssistantStickerId = replySticker, UserTimeUtc = sentAt.ToString("o"),
                TimeUtc = utcNow().ToUniversalTime().ToString("o"), TopicMaterial = material == null ? continuation : material.Reference,
                PublicMemoryKeys = publicKeys.Count == 0 ? null : publicKeys.OrderBy(key => key).ToList(),
                ProfileMemoryKeys = profileKeys.Count == 0 ? null : profileKeys.OrderBy(key => key).ToList() };
            SaveTurn(turn);
            if (webRequestId == null) RecordChatActivity(sentAt);
            try { CollectPersonalCandidates(new[] { turn }, webRequestId == null); }
            catch (IOException) { Notice = "回复已保存，记忆候选暂未保存。"; }
            catch (UnauthorizedAccessException) { Notice = "回复已保存，记忆候选目录无法访问。"; }
            State = ChatState.Replied;
        }
        catch (OperationCanceledException)
        {
            if (disposed || current != generation) return;
            State = ChatState.Error;
            Error = "等待回复超时，可以重试或调整聊天设置中的超时时间。";
            ErrorSummary = "等待回复超时";
            RestoreUnansweredInput();
        }
        catch (Exception e)
        {
            if (disposed || current != generation) return;
            State = ChatState.Error;
            Error = e is ChatException ? e.Message : "这次对话未能完成，请重试或检查聊天设置。";
            ErrorSummary = e is ChatException ? ((ChatException)e).Summary : "暂时无法回复";
            RestoreUnansweredInput();
        }
        finally
        {
            if (current == generation) { pending = null; requestClock.Stop(); }
            cancellation.Dispose();
            if (!disposed && current == generation) { SaveDraft(); Notify(); }
        }
    }

    private static async Task<string> WaitForReply(Task<string> request, CancellationToken cancellation)
    {
        // Bound the UI wait even if a transport ignores cancellation. Late
        // results cannot replace the timeout/retry, and late faults are observed.
        var cancelled = new TaskCompletionSource<bool>();
        using (cancellation.Register(delegate { cancelled.TrySetResult(true); }))
        {
            if (await Task.WhenAny(request, cancelled.Task).ConfigureAwait(false) != request)
            {
                ObserveLateFault(request);
                cancellation.ThrowIfCancellationRequested();
            }
            return await request.ConfigureAwait(false);
        }
    }

    private static void ObserveLateFault(Task<string> request)
    {
        request.ContinueWith(task => { var observed = task.Exception; }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    internal void Stop()
    {
        if (!Busy) return;
        CancelRequest();
        State = ChatState.Cancelled;
        Error = ErrorSummary = "";
        RestoreUnansweredInput();
        SaveDraft();
        Notify();
    }

    private void CancelRequest()
    {
        generation++;
        var cancellation = pending;
        pending = null;
        requestClock.Stop();
        if (cancellation != null) cancellation.Cancel();
    }

    internal void ClearHistory()
    {
        Stop();
        storage.RecordClearedTurns(CurrentConversation.Id, history);
        history.Clear();
        if (analysisRequest != null) analysisRequest.Cancel();
        MemoryAnalysis = new ChatMemoryAnalysisState();
        try { SaveAnalysis(MemoryAnalysis); }
        catch (IOException) { Notice = "会话摘要已停用，摘要文件暂时无法更新。"; }
        catch (UnauthorizedAccessException) { Notice = "会话摘要已停用，摘要文件暂时无法更新。"; }
        historyNeedsSaving = true;
        try { SaveHistory(); }
        catch (IOException) { Notice = "记录已从对话中清空，磁盘文件暂时无法更新。"; }
        catch (UnauthorizedAccessException) { Notice = "记录已从对话中清空，磁盘文件暂时无法更新。"; }
        Reply = LastInput = Error = ErrorSummary = "";
        ReplyStickerId = LastInputStickerId = null;
        State = ChatState.Ready;
        Notify();
    }
}
