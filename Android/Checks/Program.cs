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
