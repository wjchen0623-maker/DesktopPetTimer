using System.Text.Json.Nodes;

namespace DesktopPetTimer.Mobile;

internal interface IChatConversationStore
{
    string Draft(string role);
    JsonArray History(string role);
    void SaveDraft(string role, string text);
    void SaveCompletedTurn(string role, JsonArray history, string draft);
}

// The Android controls access a conversation on the main thread, whether attached to the activity or the overlay.
internal sealed class ChatConversation
{
    private readonly string role, character;
    private readonly IChatConversationStore store;
    private readonly Func<JsonArray, string, DateTimeOffset, CancellationToken, Task<string>> reply;
    private CancellationTokenSource? request;

    internal ChatConversation(string role, string character, IChatConversationStore store,
        Func<JsonArray, string, DateTimeOffset, CancellationToken, Task<string>> reply)
    {
        this.role = role;
        this.character = character;
        this.store = store;
        this.reply = reply;
        Draft = store.Draft(role);
        History = store.History(role);
    }

    internal JsonArray History { get; private set; }
    internal string Draft { get; private set; }
    internal string Status { get; private set; } = "";
    internal bool Busy => request is not null;
    internal event Action? Changed;

    internal void SetDraft(string text)
    {
        if (text == Draft) return;
        store.SaveDraft(role, text);
        Draft = text;
        Changed?.Invoke();
    }

    internal async Task SendAsync()
    {
        if (Busy || string.IsNullOrWhiteSpace(Draft)) return;
        string originalDraft = Draft, text = originalDraft.Trim();
        var sentAt = DateTimeOffset.Now;
        using var cancellation = new CancellationTokenSource();
        request = cancellation;
        Status = $"{character}正在思考…";
        Changed?.Invoke();
        try
        {
            string result = await reply(History, text, sentAt, cancellation.Token);
            if (request != cancellation || cancellation.IsCancellationRequested) return;

            var updated = (JsonArray)History.DeepClone();
            updated.Add(new JsonObject { ["user"] = text, ["assistant"] = result, ["time"] = sentAt.ToUniversalTime().ToString("O") });
            string remainingDraft = Draft == originalDraft ? "" : Draft;
            store.SaveCompletedTurn(role, updated, remainingDraft);
            History = updated;
            Draft = remainingDraft;
            Status = "";
        }
        catch (OperationCanceledException) { if (request == cancellation) Status = "已取消，可以重新发送。"; }
        catch (Exception ex)
        {
            if (request == cancellation)
                Status = ex is InvalidOperationException or IOException ? ex.Message : "连接失败或返回格式异常，可以重试。";
        }
        finally
        {
            if (request == cancellation)
            {
                request = null;
                Changed?.Invoke();
            }
        }
    }

    internal void Cancel()
    {
        if (request is not { } current) return;
        request = null;
        Status = "已取消，可以重新发送。";
        Changed?.Invoke();
        current.Cancel();
    }
}
