using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

internal sealed class ChatTopicFeedClient : IDisposable
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private readonly HttpClient client;

    internal ChatTopicFeedClient() : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { }
    internal ChatTopicFeedClient(HttpMessageHandler handler) { client = new HttpClient(handler) { MaxResponseContentBufferSize = MaxBytes, Timeout = TimeSpan.FromSeconds(20) }; }

    internal static Uri Address(string url)
    {
        Uri uri;
        if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out uri) || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0 ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)))
            throw new ChatException("订阅地址需为 HTTPS，或本机 HTTP 地址。");
        return uri;
    }

    internal async Task<List<ChatTopicMaterial>> FetchAsync(string address, string topic, CancellationToken token)
    {
        Uri uri = Address(address);
        try
        {
            using (var response = await client.GetAsync(uri, token).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode) throw new ChatException("订阅读取失败（HTTP " + (int)response.StatusCode + "）。请核对最终订阅地址。");
                var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (bytes.Length > MaxBytes) throw new ChatException("订阅内容超过 2 MB。");
                using (var stream = new MemoryStream(bytes)) return Parse(stream, uri, topic);
            }
        }
        catch (HttpRequestException) { throw new ChatException("未能读取订阅，请检查网络和地址。"); }
    }

    internal static List<ChatTopicMaterial> Parse(Stream stream, Uri address, string topic)
    {
        if (!ChatTopic.All.Any(item => item.Id == topic)) throw new ChatException("请选择有效的订阅类别。");
        var document = new XmlDocument { XmlResolver = null };
        try
        {
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = MaxBytes })) document.Load(reader);
        }
        catch (XmlException) { throw new ChatException("订阅内容不是有效的 RSS 或 Atom XML。"); }
        string root = document.DocumentElement == null ? "" : document.DocumentElement.LocalName;
        if (root != "rss" && root != "RDF" && root != "feed") throw new ChatException("订阅内容不是 RSS 或 Atom。");
        var result = new List<ChatTopicMaterial>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (XmlNode item in document.SelectNodes("//*[local-name()='item' or local-name()='entry']"))
        {
            string title = Clean(Text(item, "title"), ChatTopicMaterial.TitleLimit);
            if (title.Length == 0) continue;
            string excerpt = Clean(Text(item, "description") ?? Text(item, "summary") ?? Text(item, "content") ?? title, ChatTopicMaterial.ExcerptLimit);
            if (excerpt.Length == 0) excerpt = title;
            var linkNode = item.SelectSingleNode("./*[local-name()='link' and (not(@rel) or @rel='alternate')]");
            string link = linkNode == null ? "" : linkNode.Attributes["href"] == null ? linkNode.InnerText.Trim() : linkNode.Attributes["href"].Value;
            Uri target;
            link = Uri.TryCreate(address, link, out target) && (target.Scheme == "https" || target.Scheme == "http") && target.UserInfo.Length == 0 && link.Length > 0 && target.AbsoluteUri.Length <= ChatTopicMaterial.UrlLimit
                ? target.AbsoluteUri : "";
            string published = Text(item, "pubDate") ?? Text(item, "published") ?? Text(item, "updated") ?? Text(item, "date");
            DateTimeOffset date;
            published = DateTimeOffset.TryParse(published, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out date) ? date.ToUniversalTime().ToString("o") : null;
            string id = ChatBackupArchive.DerivedId(Text(item, "guid") ?? Text(item, "id") ?? (link.Length > 0 ? link : title + "\n" + published));
            if (!ids.Add(id)) continue;
            result.Add(new ChatTopicMaterial { Id = id, Title = title, Excerpt = excerpt, Url = link, Topics = new[] { topic }, PublishedUtc = published });
            if (result.Count == 100) break;
        }
        return result;
    }

    private static string Text(XmlNode element, string name)
    {
        var node = element.SelectSingleNode("./*[local-name()='" + name + "']");
        return node == null ? null : node.InnerText.Trim();
    }

    private static string Clean(string value, int limit)
    {
        string text = Regex.Replace(WebUtility.HtmlDecode(value ?? ""), "<[^>]*>", " ");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length <= limit ? text : text.Substring(0, limit);
    }

    public void Dispose() { client.Dispose(); }
}
