using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DesktopPetTimer.Mobile;

internal static class ChatProtocol
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 1024 * 1024 };

    internal static Uri Endpoint(string serviceUrl)
    {
        if (!Uri.TryCreate(serviceUrl.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("请输入有效的 HTTPS 模型接口地址。");
        const string suffix = "/chat/completions";
        string path = uri.AbsolutePath.TrimEnd('/');
        if (!path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) path += suffix;
        return new UriBuilder(uri) { Path = path }.Uri;
    }

    internal static JsonObject Message(string role, string content) => new() { ["role"] = role, ["content"] = content };

    internal static JsonArray Messages(string character, string persona, JsonArray history, string input, DateTimeOffset now)
    {
        string LocalTime(DateTimeOffset date) => date.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
        string system = $"你是桌宠{character}。{persona}\n请直接输出回复正文。\n" +
            $"【客户端时间】本次用户消息发送时的本地时间：{LocalTime(now)}，时区：{TimeZoneInfo.Local.Id}。\n" +
            "历史中的‘今天、明天、今晚’按该轮的发送日期理解；跨天后不要将旧安排当成仍在发生，不必每次报时。";
        var result = new JsonArray();
        var times = new StringBuilder();
        int budget = 16000 - system.Length - input.Length;
        var selected = new List<JsonObject>();
        for (int i = history.Count - 1; i >= 0 && selected.Count < 6; i--)
        {
            if (history[i] is not JsonObject turn) continue;
            string user = turn["user"]!.GetValue<string>(), reply = turn["assistant"]!.GetValue<string>();
            if (user.Length + reply.Length + 120 > budget) break;
            budget -= user.Length + reply.Length + 120;
            selected.Insert(0, turn);
        }
        foreach (var turn in selected)
        {
            if (DateTimeOffset.TryParse(turn["time"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var sent))
                times.Append("\n历史第 ").Append(result.Count / 2 + 1).Append(" 轮发送时间：").Append(LocalTime(sent));
            result.Add(Message("user", turn["user"]!.GetValue<string>()));
            result.Add(Message("assistant", turn["assistant"]!.GetValue<string>()));
        }
        result.Insert(0, Message("system", system + times));
        result.Add(Message("user", input));
        return result;
    }

    internal static async Task<string> ReplyAsync(string serviceUrl, string model, string key, JsonArray messages, CancellationToken cancellation, HttpClient? client = null)
    {
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("请先填写模型名称和 API Key。");
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint(serviceUrl));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        request.Content = new StringContent(new JsonObject { ["model"] = model.Trim(), ["messages"] = messages, ["stream"] = false }.ToJsonString(), Encoding.UTF8, "application/json");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        HttpResponseMessage response;
        var sending = (client ?? Client).SendAsync(request, timeout.Token);
        try { response = await sending.WaitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            _ = DisposeLateResponse(sending);
            cancellation.ThrowIfCancellationRequested();
            throw new InvalidOperationException("请求超时（60 秒），请重试。");
        }
        using (response)
        {
            int code = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(code switch
            {
                401 or 403 => "认证失败，请检查 API Key 或模型权限。",
                404 => "接口或模型未找到，请检查设置。",
                429 => "请求过于频繁或额度不足，请稍后重试。",
                _ => $"模型接口请求失败（HTTP {code}）。"
            });
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
            if (!json.RootElement.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0 ||
                !choices[0].TryGetProperty("message", out var message) || !message.TryGetProperty("content", out var content))
                throw new InvalidOperationException("模型返回格式无法识别，请检查是否为 Chat Completions 兼容接口。");
            string? text = content.ValueKind == JsonValueKind.String ? content.GetString() : null;
            if (content.ValueKind == JsonValueKind.Array)
                text = string.Concat(content.EnumerateArray().Where(part => part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String).Select(part => part.GetProperty("text").GetString()));
            if (string.IsNullOrWhiteSpace(text) || text.Length > 64000) throw new InvalidOperationException("模型没有返回有效正文。");
            return text.Trim();
        }
    }

    private static async Task DisposeLateResponse(Task<HttpResponseMessage> sending)
    {
        try { using var late = await sending.ConfigureAwait(false); }
        catch (Exception) { /* The request was already cancelled or reported as timed out. */ }
    }
}
