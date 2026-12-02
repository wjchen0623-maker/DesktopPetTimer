using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml;

internal sealed class ChatWebDavSettings
{
    public string Address { get; set; }
    public string UserName { get; set; }
    public bool RememberPassword { get; set; }
    public string ProtectedPassword { get; set; }
    [ScriptIgnore] public string Password { get; set; }

    internal Uri CollectionUri()
    {
        Uri uri;
        if (!Uri.TryCreate((Address ?? "").Trim(), UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ChatException("请填写 HTTPS WebDAV 文件夹地址，账号和口令请填在单独的输入框中。");
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
    }

    internal void Validate()
    {
        CollectionUri();
        string user = UserName ?? "", password = Password ?? "";
        if (user.Contains(":") || user.Any(char.IsControl) || password.Any(char.IsControl))
            throw new ChatException("WebDAV 账号或口令含有不支持的字符。");
        if (user.Length == 0 && password.Length != 0) throw new ChatException("填写 WebDAV 口令时，请同时填写账号。");
    }
}

internal sealed class ChatWebDavTransport : IChatSyncTransport
{
    private const long ZipLimit = 512L * 1024 * 1024;
    private const int ProbeLimit = 128 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);
    private readonly HttpClient client;
    private readonly Uri collection, resource;
    private readonly string credentials;
    private readonly Func<Stream> scratch;
    private EntityTagHeaderValue version;
    private bool read, missing;

    internal ChatWebDavTransport(ChatWebDavSettings settings, Func<Stream> scratch, string characterId = ChatCharacter.DefaultId)
        : this(settings, scratch, new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, true, characterId) { }

    internal ChatWebDavTransport(ChatWebDavSettings settings, Func<Stream> scratch, HttpMessageHandler handler, bool disposeHandler,
        string characterId = ChatCharacter.DefaultId)
    {
        try
        {
            settings.Validate();
            collection = settings.CollectionUri();
            resource = new Uri(collection, ChatFolderSyncTransport.FileNameFor(characterId));
            this.scratch = scratch;
            if (!string.IsNullOrEmpty(settings.UserName))
                credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(settings.UserName + ":" + (settings.Password ?? "")));
            client = new HttpClient(handler, disposeHandler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        }
        catch { if (disposeHandler) handler.Dispose(); throw; }
    }

    internal void CheckCollection()
    {
        using (var request = CreateRequest(new HttpMethod("PROPFIND"), collection))
        using (var deadline = new CancellationTokenSource(Timeout))
        {
            request.Headers.Add("Depth", "0");
            request.Content = new StringContent("<d:propfind xmlns:d=\"DAV:\"><d:prop><d:resourcetype/></d:prop></d:propfind>", Encoding.UTF8, "application/xml");
            using (var response = Send(request, deadline.Token))
            using (var body = new MemoryStream())
            {
                if ((int)response.StatusCode != 207) throw StatusError(response, "读取 WebDAV 文件夹");
                CopyResponse(response, body, ProbeLimit, deadline.Token);
                body.Position = 0;
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = ProbeLimit };
                try
                {
                    using (var reader = XmlReader.Create(body, settings))
                    {
                        var document = new XmlDocument { XmlResolver = null };
                        document.Load(reader);
                        var namespaces = new XmlNamespaceManager(document.NameTable);
                        namespaces.AddNamespace("d", "DAV:");
                        if (document.SelectSingleNode("/d:multistatus/d:response/d:propstat/d:prop/d:resourcetype/d:collection", namespaces) == null)
                            throw new ChatException("该 WebDAV 地址没有返回文件夹信息。请填写已存在的文件夹地址。");
                    }
                }
                catch (XmlException) { throw new ChatException("WebDAV 服务返回的文件夹信息无法读取。"); }
            }
        }
    }

    public Stream OpenSnapshot()
    {
        read = false;
        missing = false;
        version = null;
        using (var request = CreateRequest(HttpMethod.Get, resource))
        using (var deadline = new CancellationTokenSource(Timeout))
        {
            request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
            using (var response = Send(request, deadline.Token))
            {
                if (response.StatusCode == HttpStatusCode.NotFound) missing = true;
                else
                {
                    if (response.StatusCode != HttpStatusCode.OK) throw StatusError(response, "下载聊天同步包");
                    if (response.Content != null && response.Content.Headers.ContentType != null &&
                        string.Equals(response.Content.Headers.ContentType.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
                        throw new ChatException("服务器返回了网页，请填入实际 WebDAV 文件夹地址并核对认证方式。");
                    version = response.Headers.ETag;
                    Stream file = scratch();
                    try
                    {
                        CopyResponse(response, file, ZipLimit, deadline.Token);
                        file.Position = 0;
                        read = true;
                        return file;
                    }
                    catch { file.Dispose(); throw; }
                }
            }
        }
        CheckCollection();
        read = true;
        return null;
    }

    public void Publish(Stream snapshot)
    {
        if (!read) throw new InvalidOperationException("The remote snapshot must be read before publishing.");
        if (!missing && (version == null || version.IsWeak || version.Tag == "*"))
            throw new ChatException("服务器没有提供可用于并发写入的强 ETag。本次同步无法安全上传。");
        if (snapshot.Length - snapshot.Position > ZipLimit) throw new ChatException("聊天同步包超过 WebDAV 单次可传输的 512 MiB。");
        using (var deadline = new CancellationTokenSource(Timeout))
        using (var request = CreateRequest(HttpMethod.Put, resource))
        {
            if (missing) request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
            else request.Headers.IfMatch.Add(version);
            request.Content = new SnapshotContent(snapshot, deadline.Token);
            using (var response = Send(request, deadline.Token))
            {
                if (response.StatusCode == HttpStatusCode.PreconditionFailed) throw new ChatSyncStaleSnapshotException();
                if (response.StatusCode != HttpStatusCode.OK && response.StatusCode != HttpStatusCode.Created && response.StatusCode != HttpStatusCode.NoContent)
                    throw StatusError(response, "上传聊天同步包");
                read = false;
            }
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, Uri uri)
    {
        var request = new HttpRequestMessage(method, uri);
        if (credentials != null) request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        return request;
    }

    private HttpResponseMessage Send(HttpRequestMessage request, CancellationToken token)
    {
        try { return client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { throw new ChatException("连接 WebDAV 服务超时，请检查网络后重试。"); }
        catch (HttpRequestException) { throw new ChatException("无法连接 WebDAV 服务，请检查地址、网络及 HTTPS 证书。"); }
    }

    private static void CopyResponse(HttpResponseMessage response, Stream target, long limit, CancellationToken token)
    {
        if (response.Content == null) throw new ChatException("WebDAV 服务返回了空响应。");
        if (response.Content.Headers.ContentLength > limit) throw new ChatException("WebDAV 响应超过本次可读取的大小。");
        try
        {
            using (token.Register(response.Dispose))
            using (var body = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
            {
                var buffer = new byte[65536];
                long size = 0;
                int count;
                while ((count = body.ReadAsync(buffer, 0, buffer.Length, token).GetAwaiter().GetResult()) > 0)
                {
                    size += count;
                    if (size > limit) throw new ChatException("WebDAV 响应超过本次可读取的大小。");
                    target.Write(buffer, 0, count);
                }
                token.ThrowIfCancellationRequested();
                if (response.Content.Headers.ContentLength.HasValue && size != response.Content.Headers.ContentLength.Value)
                    throw new ChatException("WebDAV 服务返回的数据不完整，请重试。");
            }
        }
        catch (Exception)
        {
            if (token.IsCancellationRequested) throw new ChatException("读取 WebDAV 数据超时，请检查网络后重试。");
            throw;
        }
    }

    private static ChatException StatusError(HttpResponseMessage response, string activity)
    {
        int code = (int)response.StatusCode;
        if (code == 401 || code == 403) return new ChatException("WebDAV 认证或目录权限有误。请检查账号、应用密码和读写权限。");
        if (code >= 300 && code < 400) return new ChatException("WebDAV 服务返回了跳转。请填写实际的 HTTPS 文件夹地址。");
        if (code == 404 || code == 409) return new ChatException("WebDAV 文件夹不存在或地址有误。请在云盘中先创建目标文件夹。");
        if (code == 423) return new ChatException("WebDAV 文件正在被另一端锁定，请稍后再试。");
        if (code == 507) return new ChatException("WebDAV 云端空间不足。");
        return new ChatException(activity + "失败（HTTP " + code + "）。请检查服务端是否支持此操作。");
    }

    private sealed class SnapshotContent : HttpContent
    {
        private readonly Stream source;
        private readonly CancellationToken token;
        internal SnapshotContent(Stream source, CancellationToken token)
        {
            this.source = source;
            this.token = token;
            Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        }
        protected override Task SerializeToStreamAsync(Stream target, TransportContext context) { return source.CopyToAsync(target, 65536, token); }
        protected override bool TryComputeLength(out long length) { length = source.Length - source.Position; return true; }
    }

    public void Dispose() { client.Dispose(); }
}
