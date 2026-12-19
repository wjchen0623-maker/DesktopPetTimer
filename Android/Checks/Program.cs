using DesktopPetTimer.Mobile;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

static void Require(bool condition, string description)
{
    if (!condition) throw new Exception(description);
    Console.WriteLine("PASS " + description);
}

Require(ChatProtocol.Endpoint("https://example.invalid/v1/").AbsoluteUri == "https://example.invalid/v1/chat/completions", "base URL resolves to Chat Completions");
Require(ChatProtocol.Endpoint("https://example.invalid/v1/chat/completions").AbsoluteUri == "https://example.invalid/v1/chat/completions", "complete endpoint is retained");
try { ChatProtocol.Endpoint("http://example.invalid/v1"); throw new Exception("HTTP accepted"); }
catch (InvalidOperationException) { Console.WriteLine("PASS unencrypted endpoint rejected"); }

var history = new JsonArray();
for (int i = 0; i < 8; i++) history.Add(new JsonObject { ["user"] = "old question " + i, ["assistant"] = "answer " + i, ["time"] = "2026-10-01T00:00:00Z" });
var now = DateTimeOffset.Parse("2026-10-02T00:00:00Z");
var messages = ChatProtocol.Messages("火花", "测试人设", history, "test input", now);
Require(messages.Count == 14, "system, six complete history rounds, and current input");
Require(messages[1]!["content"]!.GetValue<string>() == "old question 2", "latest six rounds retained in chronological order");
Require(messages[0]!["content"]!.GetValue<string>().Contains("客户端时间") && messages[0]!["content"]!.GetValue<string>().Contains("测试人设"), "time and character persona included");
using var success = new HttpClient(new StubHandler(HttpStatusCode.OK, "{\"choices\":[{\"message\":{\"content\":\"成功回复\"}}]}"));
string reply = await ChatProtocol.ReplyAsync("https://example.invalid/v1", "test-model", "test-key", messages, CancellationToken.None, success);
Require(reply == "成功回复", "compatible API response parsed");
using var failed = new HttpClient(new StubHandler(HttpStatusCode.Unauthorized, "{}"));
try
{
    await ChatProtocol.ReplyAsync("https://example.invalid/v1", "test-model", "test-key", ChatProtocol.Messages("火花", "测试人设", history, "test input", now), CancellationToken.None, failed);
    throw new Exception("401 accepted");
}
catch (InvalidOperationException ex) { Require(ex.Message.Contains("认证失败"), "authentication error surfaced"); }

var firstTimer = new CountdownState(0, 0, false).Start(1000, 5);
Require(firstTimer.Running && firstTimer.Remaining(3000) == 3000 && firstTimer.Expire(5999) == firstTimer, "countdown is based on its deadline");
var resetTimer = firstTimer.Start(2000, 10);
Require(resetTimer.Expire(12000, firstTimer.Generation) == resetTimer, "previous alarm cannot expire a rescheduled timer");
var alert = resetTimer.Expire(12000, resetTimer.Generation);
Require(!alert.Running && alert.Alerting, "current alarm expires into pending alert");
Require(alert.Acknowledge(firstTimer.Generation) == alert && !alert.Acknowledge(resetTimer.Generation).Alerting, "previous notification cannot acknowledge a new alert");
var stopped = resetTimer.Stop();
Require(!stopped.Running && !stopped.Alerting && stopped.Expire(12000, resetTimer.Generation) == stopped, "cancelled timer cannot fire a late alarm");

var store = new MemoryStore();
var oldReply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
var newReply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
var replies = new Queue<Task<string>>(new[] { oldReply.Task, newReply.Task });
var conversation = new ChatConversation("sparxie", "火花", store, (_, _, _, _) => replies.Dequeue());
conversation.SetDraft("first draft");
var oldSend = conversation.SendAsync();
Require(conversation.Busy && store.Draft("sparxie") == "first draft", "pending request preserves its draft");
conversation.Cancel();
Require(!conversation.Busy && conversation.Draft == "first draft", "cancel immediately releases the conversation");
conversation.SetDraft("retry draft");
var retrySend = conversation.SendAsync();
oldReply.SetResult("late result");
await oldSend;
Require(conversation.Busy && conversation.History.Count == 0 && conversation.Draft == "retry draft", "late cancelled reply cannot change new request or draft");
newReply.SetResult("complete result");
await retrySend;
Require(!conversation.Busy && conversation.History.Count == 1 && conversation.Draft == "" && store.Draft("sparxie") == "", "success commits history and clears the matching draft together");
var anotherRole = new ChatConversation("firefly", "流萤", store, (_, _, _, _) => Task.FromException<string>(new InvalidOperationException("test failure")));
anotherRole.SetDraft("separate draft");
await anotherRole.SendAsync();
Require(anotherRole.Draft == "separate draft" && anotherRole.History.Count == 0 && anotherRole.Status == "test failure", "failure keeps its own role's draft and context");
Require(conversation.History.Count == 1 && conversation.Draft == "", "role conversations are isolated");
var reopened = new ChatConversation("firefly", "流萤", store, (_, _, _, _) => Task.FromResult("unused"));
Require(reopened.Draft == "separate draft", "draft reloads after a conversation is reopened");

using var stalledHandler = new StalledHandler();
using var stalledClient = new HttpClient(stalledHandler);
using var cancelled = new CancellationTokenSource();
var stalled = ChatProtocol.ReplyAsync("https://example.invalid/v1", "test-model", "test-key", ChatProtocol.Messages("火花", "测试人设", history, "test input", now), cancelled.Token, stalledClient);
cancelled.Cancel();
Require(await Task.WhenAny(stalled, Task.Delay(2000)) == stalled && stalled.IsCanceled, "HTTP cancellation completes even when handler ignores cancellation");
stalledHandler.Response.TrySetResult(new HttpResponseMessage(HttpStatusCode.OK));

var phonePet = new BubbleBounds(255, 160, 144, 216);
var phoneBubble = BubblePlacement.Place(phonePet, 411, 850, 310, 245, 8, false);
Require(phoneBubble.Y >= phonePet.Y + phonePet.Height && phoneBubble.X + phoneBubble.Width <= 411, "phone bubble placed below pet when sides do not fit");
var tabletPet = new BubbleBounds(60, 300, 144, 216);
var tabletBubble = BubblePlacement.Place(tabletPet, 1200, 800, 310, 245, 8, false);
Require(tabletBubble.X >= tabletPet.X + tabletPet.Width && tabletBubble.Y == tabletPet.Y, "tablet bubble follows on the available side");
var landscapeEditing = BubblePlacement.Place(phonePet, 850, 390, 310, 245, 8, true);
Require(landscapeEditing.Y == 8 && landscapeEditing.Height <= 206, "editing reserves lower screen for the keyboard");

sealed class StubHandler(HttpStatusCode status, string response) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.AbsolutePath != "/v1/chat/completions" || request.Headers.Authorization?.Parameter != "test-key")
            throw new Exception("Unexpected outgoing API request");
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        if (body?["model"]?.GetValue<string>() != "test-model" || body?["messages"] is not JsonArray || body?["stream"]?.GetValue<bool>() != false)
            throw new Exception("Unexpected request JSON");
        return new HttpResponseMessage(status) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
    }
}

sealed class MemoryStore : IChatConversationStore
{
    private readonly Dictionary<string, string> drafts = new();
    private readonly Dictionary<string, JsonArray> histories = new();
    public string Draft(string role) => drafts.GetValueOrDefault(role, "");
    public JsonArray History(string role) => histories.TryGetValue(role, out var value) ? (JsonArray)value.DeepClone() : new JsonArray();
    public void SaveDraft(string role, string text) => drafts[role] = text;
    public void SaveCompletedTurn(string role, JsonArray history, string draft)
    {
        histories[role] = (JsonArray)history.DeepClone();
        drafts[role] = draft;
    }
}

sealed class StalledHandler : HttpMessageHandler
{
    internal TaskCompletionSource<HttpResponseMessage> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Response.Task;
}
