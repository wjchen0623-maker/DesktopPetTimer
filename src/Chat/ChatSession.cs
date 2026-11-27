using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

internal enum ChatState { Ready, Waiting, Replied, Error, Cancelled }

internal sealed class ChatSession : IDisposable
{
    private readonly ChatStorage storage;
    private readonly IChatModelClient model;
    private readonly Func<DateTimeOffset> utcNow;
    private readonly List<ChatTurn> history;
    private readonly IList<ChatTurn> historyView;
    private CancellationTokenSource pending;
    private readonly Stopwatch requestClock = new Stopwatch();
    private int generation;
    private bool disposed;
    internal event EventHandler Changed;
    internal ChatSettings Settings { get; private set; }
    internal ChatState State { get; private set; }
    internal string Draft { get; set; }
    internal string LastInput { get; private set; }
    internal string Reply { get; private set; }
    internal string Error { get; private set; }
    internal string ErrorSummary { get; private set; }
    internal string Notice { get; private set; }
    internal IList<ChatTurn> History { get { return historyView; } }
    internal bool Busy { get { return State == ChatState.Waiting; } }
    internal int RequestVersion { get { return generation; } }
    internal TimeSpan WaitElapsed { get { return Busy ? requestClock.Elapsed : TimeSpan.Zero; } }

    internal ChatSession(ChatStorage storage, IChatModelClient model, Func<DateTimeOffset> utcNow = null)
    {
        this.storage = storage;
        this.model = model;
        this.utcNow = utcNow ?? delegate { return DateTimeOffset.UtcNow; };
        Settings = storage.LoadSettings();
        history = storage.LoadHistory();
        historyView = history.AsReadOnly();
        Draft = storage.LoadDraft();
        Notice = storage.Notice;
        State = ChatState.Ready;
    }

    internal void SaveSettings(ChatSettings settings)
    {
        storage.SaveSettings(settings);
        Settings = settings.Snapshot();
        Notify();
    }

    internal void SaveDraft()
    {
        try { storage.SaveDraft(Draft); }
        catch (IOException) { Notice = "草稿暂时无法保存，请检查磁盘空间。"; }
        catch (UnauthorizedAccessException) { Notice = "草稿暂时无法保存，请检查数据目录权限。"; }
    }

    internal async Task SendAsync(string text)
    {
        if (disposed || Busy || string.IsNullOrWhiteSpace(text)) return;
        text = text.Trim();
        LastInput = text;
        Reply = Error = ErrorSummary = "";
        ChatSettings settings = Settings.Snapshot();
        try
        {
            if (text.Length > 4000) throw new ChatException("单次输入最多 4000 字，请缩短后发送。");
            settings.Validate(true);
        }
        catch (ChatException e) { State = ChatState.Error; Error = e.Message; ErrorSummary = "请检查输入或设置"; Draft = text; Notify(); return; }
        DateTimeOffset sentAt = utcNow().ToUniversalTime();
        int current = ++generation;
        var cancellation = new CancellationTokenSource();
        pending = cancellation;
        cancellation.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        State = ChatState.Waiting;
        requestClock.Restart();
        Draft = "";
        SaveDraft();
        Notify();
        try
        {
            string reply = await WaitForReply(model.ReplyAsync(settings,
                ChatContext.Build(settings, history, text, sentAt, TimeZoneInfo.Local), cancellation.Token), cancellation.Token);
            if (disposed || current != generation) return;
            cancellation.Token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(reply)) throw new ChatException("这次没有收到回复，请重试。", "未收到有效回复");
            Reply = reply;
            history.Add(new ChatTurn { User = text, Assistant = reply, UserTimeUtc = sentAt.ToString("o"),
                TimeUtc = utcNow().ToUniversalTime().ToString("o") });
            try { storage.SaveHistory(history); }
            catch (IOException) { Notice = "已收到回复，但记录未能保存到磁盘。"; }
            catch (UnauthorizedAccessException) { Notice = "已收到回复，但记录目录无法写入。"; }
            State = ChatState.Replied;
        }
        catch (OperationCanceledException)
        {
            if (disposed || current != generation) return;
            State = ChatState.Error;
            Error = "等待回复超时，可以重试或调整聊天设置中的超时时间。";
            ErrorSummary = "等待回复超时";
            if (string.IsNullOrEmpty(Draft)) Draft = text;
        }
        catch (Exception e)
        {
            if (disposed || current != generation) return;
            State = ChatState.Error;
            Error = e is ChatException ? e.Message : "这次对话未能完成，请重试或检查聊天设置。";
            ErrorSummary = e is ChatException ? ((ChatException)e).Summary : "暂时无法回复";
            if (string.IsNullOrEmpty(Draft)) Draft = text;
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
        generation++;
        var cancellation = pending;
        pending = null;
        requestClock.Stop();
        if (cancellation != null) cancellation.Cancel();
        State = ChatState.Cancelled;
        Error = ErrorSummary = "";
        if (string.IsNullOrEmpty(Draft)) Draft = LastInput;
        SaveDraft();
        Notify();
    }

    internal void ClearHistory()
    {
        Stop();
        storage.SaveHistory(new List<ChatTurn>());
        history.Clear();
        Reply = LastInput = Error = "";
        State = ChatState.Ready;
        Notify();
    }

    private void Notify() { if (Changed != null) Changed(this, EventArgs.Empty); }
    public void Dispose()
    {
        Stop();
        SaveDraft();
        disposed = true;
        generation++;
        model.Dispose();
    }
}
