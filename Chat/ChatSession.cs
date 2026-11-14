using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal enum ChatState { Ready, Waiting, Replied, Error, Cancelled }

internal sealed class ChatSession : IDisposable
{
    private readonly ChatStorage storage;
    private readonly IChatModelClient model;
    private readonly List<ChatTurn> history;
    private readonly IList<ChatTurn> historyView;
    private CancellationTokenSource pending;
    private int generation;
    private bool disposed;
    internal event EventHandler Changed;
    internal ChatSettings Settings { get; private set; }
    internal ChatState State { get; private set; }
    internal string Draft { get; set; }
    internal string LastInput { get; private set; }
    internal string Reply { get; private set; }
    internal string Error { get; private set; }
    internal string Notice { get; private set; }
    internal IList<ChatTurn> History { get { return historyView; } }
    internal bool Busy { get { return State == ChatState.Waiting; } }

    internal ChatSession(ChatStorage storage, IChatModelClient model)
    {
        this.storage = storage;
        this.model = model;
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

    internal static IList<ChatMessage> BuildMessages(ChatSettings settings, IList<ChatTurn> history, string input)
    {
        var messages = new List<ChatMessage> { new ChatMessage("system", settings.Persona +
            "\n你正在桌面宠物中与用户聊天。请直接输出回复正文，不要附加内部分析或动作标记。") };
        int available = 16000 - messages[0].content.Length - input.Length;
        var selected = new List<ChatTurn>();
        for (int index = history.Count - 1; index >= 0 && selected.Count < settings.HistoryRounds; index--)
        {
            ChatTurn turn = history[index];
            int length = turn.User.Length + turn.Assistant.Length;
            if (length > available) break;
            selected.Insert(0, turn);
            available -= length;
        }
        foreach (ChatTurn turn in selected)
        {
            messages.Add(new ChatMessage("user", turn.User));
            messages.Add(new ChatMessage("assistant", turn.Assistant));
        }
        messages.Add(new ChatMessage("user", input));
        return messages;
    }

    internal async Task SendAsync(string text)
    {
        if (disposed || Busy || string.IsNullOrWhiteSpace(text)) return;
        text = text.Trim();
        LastInput = text;
        Reply = Error = "";
        ChatSettings settings = Settings.Snapshot();
        try
        {
            if (text.Length > 4000) throw new ChatException("单次输入最多 4000 字，请缩短后发送。");
            settings.Validate(true);
        }
        catch (ChatException e) { State = ChatState.Error; Error = e.Message; Draft = text; Notify(); return; }
        int current = ++generation;
        var cancellation = new CancellationTokenSource();
        pending = cancellation;
        cancellation.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        State = ChatState.Waiting;
        Draft = "";
        SaveDraft();
        Notify();
        try
        {
            string reply = await model.ReplyAsync(settings, BuildMessages(settings, history, text), cancellation.Token);
            if (disposed || current != generation) return;
            cancellation.Token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(reply)) throw new ChatException("这次没有收到回复，请重试。");
            Reply = reply;
            history.Add(new ChatTurn { User = text, Assistant = reply, TimeUtc = DateTime.UtcNow.ToString("o") });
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
            if (string.IsNullOrEmpty(Draft)) Draft = text;
        }
        catch (Exception e)
        {
            if (disposed || current != generation) return;
            State = ChatState.Error;
            Error = e is ChatException ? e.Message : "这次对话未能完成，请重试或检查聊天设置。";
            if (string.IsNullOrEmpty(Draft)) Draft = text;
        }
        finally
        {
            if (current == generation) pending = null;
            cancellation.Dispose();
            if (!disposed && current == generation) { SaveDraft(); Notify(); }
        }
    }

    internal void Stop()
    {
        if (!Busy) return;
        generation++;
        var cancellation = pending;
        pending = null;
        if (cancellation != null) cancellation.Cancel();
        State = ChatState.Cancelled;
        Error = "";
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
