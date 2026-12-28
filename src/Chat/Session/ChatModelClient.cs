using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal interface IChatModelClient : IDisposable
{
    Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation);
    Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation);
}

internal interface IStreamingChatModelClient : IChatModelClient
{
    Task<string> ReplyStreamingAsync(ChatSettings settings, IList<ChatMessage> messages, Action<string> partial, CancellationToken cancellation);
}

internal sealed class ChatModelClient : IStreamingChatModelClient
{
    private readonly HttpClient client, localClient;
    internal int? LastPromptTokens { get; private set; }
    internal ChatModelClient() : this(new HttpClientHandler { AllowAutoRedirect = false })
    { localClient = CreateClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }); }

    internal ChatModelClient(HttpMessageHandler handler)
    {
        client = localClient = CreateClient(handler);
    }

    private static HttpClient CreateClient(HttpMessageHandler handler)
    { return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 1024 * 1024 }; }

    public async Task<string> ReplyAsync(ChatSettings settings, IList<ChatMessage> messages, CancellationToken cancellation)
    {
        LastPromptTokens = null;
        settings.Validate(true);
        using (var request = Request(settings, false))
        {
            request.Content = new StringContent(ChatStorage.Json().Serialize(new { model = settings.ActiveModel.Trim(), messages = messages, stream = false }), Encoding.UTF8, "application/json");
            var data = await SendAsync(settings, request, cancellation).ConfigureAwait(false);
            object usage, tokens;
            int count;
            if (data.TryGetValue("usage", out usage) && usage is Dictionary<string, object> &&
                ((Dictionary<string, object>)usage).TryGetValue("prompt_tokens", out tokens) &&
                tokens != null && int.TryParse(tokens.ToString(), out count) && count > 0) LastPromptTokens = count;
            object choices;
            if (!data.TryGetValue("choices", out choices) || !(choices is object[]) || ((object[])choices).Length == 0)
                throw new ChatException("接口没有返回对话内容，请检查是否为 Chat Completions 兼容接口。", "接口不兼容");
            var choice = ((object[])choices)[0] as Dictionary<string, object>;
            object message;
            if (choice == null || !choice.TryGetValue("message", out message) || !(message is Dictionary<string, object>))
                throw new ChatException("接口返回的消息格式无法识别。", "回复格式有误");
            object content;
            var messageObject = (Dictionary<string, object>)message;
            messageObject.TryGetValue("content", out content);
            string text = content as string;
            if (content is object[])
                text = string.Concat(((object[])content).OfType<Dictionary<string, object>>()
                    .Where(part => part.ContainsKey("text") && part["text"] is string).Select(part => (string)part["text"]));
            if (string.IsNullOrWhiteSpace(text)) throw new ChatException("模型没有返回可显示的正文，请重试或更换模型。", "未收到有效回复");
            if (text.Length > 64000) throw new ChatException("这次回复过长，请缩小问题范围后重试。", "回复内容过长");
            return text.Trim();
        }
    }

    public async Task<IList<string>> ModelsAsync(ChatSettings settings, CancellationToken cancellation)
    {
        using (var request = Request(settings, true))
        {
            var data = await SendAsync(settings, request, cancellation).ConfigureAwait(false);
            object models;
            if (!data.TryGetValue("data", out models) || !(models is object[])) throw new ChatException("接口未提供可识别的模型列表，可以手动填写模型名称。");
            return ((object[])models).OfType<Dictionary<string, object>>().Where(m => m.ContainsKey("id") && m["id"] is string)
                .Select(m => (string)m["id"]).Distinct().OrderBy(m => m).ToList();
        }
    }

    public async Task<string> ReplyStreamingAsync(ChatSettings settings, IList<ChatMessage> messages, Action<string> partial, CancellationToken cancellation)
    {
        LastPromptTokens = null;
        settings.Validate(true);
        using (var request = Request(settings, false))
        {
            request.Headers.Accept.Clear(); request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            request.Content = new StringContent(ChatStorage.Json().Serialize(new { model = settings.ActiveModel.Trim(), messages = messages, stream = true }), Encoding.UTF8, "application/json");
            using (var response = await ClientFor(settings).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode) throw new ChatException("流式请求失败（HTTP " + (int)response.StatusCode + "），请检查接口或关闭流式回复。");
                using (cancellation.Register(response.Dispose))
                using (var reader = new StreamReader(await response.Content.ReadAsStreamAsync().ConfigureAwait(false), Encoding.UTF8))
                {
                    var text = new StringBuilder();
                    bool finished = false;
                    string line;
                    while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                        string payload = line.Substring(5).Trim();
                        if (payload == "[DONE]") { finished = true; break; }
                        Dictionary<string, object> data;
                        try { data = ChatStorage.Json().DeserializeObject(payload) as Dictionary<string, object>; }
                        catch (ArgumentException) { throw new ChatException("流式回复格式有误。"); }
                        object choices;
                        if (data == null || !data.TryGetValue("choices", out choices) || !(choices is object[])) throw new ChatException("接口未返回兼容的流式回复。");
                        var choice = ((object[])choices).FirstOrDefault() as Dictionary<string, object>;
                        if (choice == null) continue;
                        object reason, delta, content;
                        if (choice.TryGetValue("finish_reason", out reason) && reason != null) finished = true;
                        if (!choice.TryGetValue("delta", out delta) || !(delta is Dictionary<string, object>) ||
                            !((Dictionary<string, object>)delta).TryGetValue("content", out content) || !(content is string)) continue;
                        text.Append((string)content);
                        if (text.Length > 64000) throw new ChatException("流式回复内容过长。");
                        if (partial != null) partial(text.ToString());
                    }
                    cancellation.ThrowIfCancellationRequested();
                    if (!finished || string.IsNullOrWhiteSpace(text.ToString())) throw new ChatException("流式回复未完整结束，请重试或关闭流式回复。");
                    return text.ToString().Trim();
                }
            }
        }
    }

    private static HttpRequestMessage Request(ChatSettings settings, bool models)
    {
        var request = new HttpRequestMessage(models ? HttpMethod.Get : HttpMethod.Post, settings.Endpoint(models));
        if (!string.IsNullOrWhiteSpace(settings.ApiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private HttpClient ClientFor(ChatSettings settings) { return settings.UseLocalModel ? localClient : client; }

    private async Task<Dictionary<string, object>> SendAsync(ChatSettings settings, HttpRequestMessage request, CancellationToken cancellation)
    {
        try
        {
            using (var response = await ClientFor(settings).SendAsync(request, cancellation).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    int status = (int)response.StatusCode;
                    string reason = status == 401 || status == 403 ? "API Key 无效或没有模型访问权限。" :
                        status == 404 ? "没有找到接口或模型，请检查地址和模型名称。" :
                        status == 429 ? "请求太频繁或额度不足，请稍后重试并检查服务商账户。" :
                        status >= 500 ? "模型服务暂时不可用，请稍后重试。" :
                        status >= 300 && status < 400 ? "接口返回了跳转，请填写最终的 API 地址。" : "请求未被接口接受，请检查模型和配置。";
                    string summary = status == 401 || status == 403 ? "密钥或权限有误" :
                        status == 404 ? "地址或模型有误" : status == 429 ? "请求受限或额度不足" :
                        status >= 500 ? "模型服务暂不可用" : status >= 300 && status < 400 ? "接口地址需要更新" : "请求未被接受";
                    throw new ChatException(reason + "（HTTP " + status + "）", summary);
                }
                string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                var parsed = ChatStorage.Json().DeserializeObject(json) as Dictionary<string, object>;
                if (parsed == null) throw new ChatException("接口返回了无法识别的数据。", "回复格式有误");
                return parsed;
            }
        }
        catch (HttpRequestException)
        {
            throw new ChatException(settings.UseLocalModel ? "连接不上本机模型服务，请确认推理程序已启动、模型已加载且回环地址正确。" :
                "连接模型服务失败，请检查接口地址、网络或代理设置。", "连接不上模型");
        }
        catch (ArgumentException) { throw new ChatException("接口返回了无法识别的数据，请确认地址指向对话 API。", "回复格式有误"); }
        catch (InvalidOperationException) { throw new ChatException("接口配置或返回格式有误，请检查后重试。", "回复格式有误"); }
    }

    public void Dispose()
    {
        client.Dispose();
        if (localClient != client) localClient.Dispose();
    }
}
