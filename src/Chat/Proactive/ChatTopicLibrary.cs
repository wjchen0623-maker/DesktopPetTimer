using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal sealed class ChatTopicLibrarySettings
{
    public int Version { get; set; }
    public bool Enabled { get; set; }
    public bool AllowExternalModel { get; set; }

    public ChatTopicLibrarySettings() { Version = 1; }
}

internal sealed class ChatTopicSource
{
    public int Version { get; set; }
    public string Name { get; set; }
    public bool Enabled { get; set; }
    public string FeedUrl { get; set; }
    public string FeedTopic { get; set; }
    public bool RefreshAutomatically { get; set; }
    public string LastFeedAttemptUtc { get; set; }

    public ChatTopicSource() { Version = 1; }
}

internal sealed class ChatTopicImportPackage
{
    public int Version { get; set; }
    public string SourceId { get; set; }
    public string SourceName { get; set; }
    public List<ChatTopicMaterial> Items { get; set; }
}

internal sealed class ChatTopicSourceInfo
{
    public string Id { get; set; }
    public string DisplayName { get; set; }
}

internal sealed class ChatTopicMaterial
{
    internal const int TitleLimit = 100, ExcerptLimit = 400, UrlLimit = 1000;
    public string Id { get; set; }
    public string Title { get; set; }
    public string Excerpt { get; set; }
    public string[] Topics { get; set; }
    public string Url { get; set; }
    public string PublishedUtc { get; set; }
    public string ImportedUtc { get; set; }
    public string LastUsedUtc { get; set; }
}

internal sealed class ChatTopicReference
{
    public string SourceId { get; set; }
    public string MaterialId { get; set; }
    public string Source { get; set; }
    public string Title { get; set; }
    public string Url { get; set; }

    internal bool Matches(ChatTopicReference other)
    {
        if (other == null) return false;
        if (!string.IsNullOrEmpty(SourceId) && !string.IsNullOrEmpty(other.SourceId))
            return SourceId == other.SourceId && MaterialId == other.MaterialId;
        return Source == other.Source && Title == other.Title && Url == other.Url;
    }
}

internal sealed class ChatTopicSelection
{
    internal readonly string SourceId;
    internal readonly ChatTopicMaterial Material;
    internal readonly ChatTopicReference Reference;

    internal ChatTopicSelection(string sourceId, string sourceName, ChatTopicMaterial material)
    {
        SourceId = sourceId;
        Material = material;
        Reference = new ChatTopicReference { SourceId = sourceId, MaterialId = material.Id, Source = sourceName, Title = material.Title, Url = material.Url };
    }
}

internal sealed class ChatTopicLibrary
{
    internal const string ManualId = "manual", ManualName = "手动录入";
    private const int ItemsLimit = 500;
    private readonly string root;
    private readonly ChatStorage files;

    internal ChatTopicLibrary(string root)
    {
        this.root = root;
        files = new ChatStorage(root);
    }

    internal ChatTopicLibrarySettings LoadSettings()
    {
        var settings = files.Read<ChatTopicLibrarySettings>("settings.json", true) ?? new ChatTopicLibrarySettings();
        if (settings.Version != 1) throw new ChatException("当前版本无法读取这份素材库设置。");
        return settings;
    }

    internal void SaveSettings(ChatTopicLibrarySettings settings)
    {
        using (OpenWriteLock())
        {
            LoadSettings();
            Write("settings.json", settings);
        }
    }

    internal ChatTopicSource LoadSource(string id)
    {
        var source = files.Read<ChatTopicSource>(SourceFile(id, "source.json"), true);
        if (source != null && (source.Version != 1 || string.IsNullOrWhiteSpace(source.Name) || source.Name.Length > 80))
            throw new ChatException("无法读取此话题来源的设置。");
        return source;
    }

    internal void SetSourceEnabled(string id, bool enabled)
    {
        string file = SourceFile(id, "source.json");
        using (OpenWriteLock())
        {
            var source = LoadSource(id);
            if (source == null && id == ManualId) source = new ChatTopicSource { Name = ManualName };
            if (source == null) throw new ChatException("找不到这个话题来源。");
            source.Enabled = enabled;
            Write(file, source);
        }
    }

    internal List<ChatTopicMaterial> LoadItems(string id)
    {
        return files.Read<List<ChatTopicMaterial>>(SourceFile(id, "items.json"), true) ?? new List<ChatTopicMaterial>();
    }

    internal IList<ChatTopicSourceInfo> ListImportedSources()
    {
        var result = new List<ChatTopicSourceInfo>();
        string folder = Path.Combine(root, "sources");
        if (!Directory.Exists(folder)) return result;
        foreach (string path in Directory.GetDirectories(folder).OrderBy(value => value, StringComparer.Ordinal))
        {
            string id = Path.GetFileName(path);
            if (id == ManualId || !ValidSourceId(id) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
            var source = LoadSource(id);
            if (source != null) result.Add(new ChatTopicSourceInfo { Id = id,
                DisplayName = source.Name + " · " + (source.Enabled ? "已启用" : "已停用") + " · " + LoadItems(id).Count + " 条" });
        }
        return result;
    }

    internal string ImportFile(string path, DateTimeOffset now)
    {
        if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new ChatException("单个素材包最多 2 MB。");
        ChatTopicImportPackage package;
        try { package = ChatStorage.Json().Deserialize<ChatTopicImportPackage>(File.ReadAllText(path)); }
        catch (ArgumentException) { throw new ChatException("无法解析素材包 JSON。"); }
        catch (InvalidOperationException) { throw new ChatException("无法解析素材包 JSON。"); }
        if (package == null || package.Version != 1 || !ValidSourceId(package.SourceId) || package.SourceId == ManualId ||
            package.Items == null || package.Items.Count == 0 || package.Items.Count > ItemsLimit)
            throw new ChatException("素材包需要版本 1、有效的独立来源 ID 和 1–500 条素材。");
        Import(package.SourceId, package.SourceName, package.Items, now);
        return package.SourceId;
    }

    // A collector supplies normalized entries and stable IDs, without gaining access to the conversation or model.
    internal void Import(string sourceId, string sourceName, IEnumerable<ChatTopicMaterial> entries, DateTimeOffset now, bool feedCache = false)
    {
        string file = SourceFile(sourceId, "items.json");
        string name = (sourceName ?? "").Trim();
        if (name.Length == 0 || name.Length > 80) throw new ChatException("话题来源名称应为 1–80 字。");
        var incoming = entries.Select(item => Normalize(item, now)).ToList();
        if (incoming.Count == 0) return;
        using (OpenWriteLock())
        {
            var source = LoadSource(sourceId);
            var items = LoadItems(sourceId);
            foreach (var material in incoming)
            {
                int index = items.FindIndex(item => item != null && item.Id == material.Id);
                if (index < 0) items.Add(material);
                else
                {
                    material.ImportedUtc = items[index].ImportedUtc ?? material.ImportedUtc;
                    material.LastUsedUtc = items[index].LastUsedUtc;
                    items[index] = material;
                }
            }
            if (items.Count > ItemsLimit)
            {
                if (!feedCache) throw new ChatException("一个话题来源最多保存 500 条素材。");
                items = items.Where(item => item != null).OrderByDescending(item => ParseDate(item.PublishedUtc) ?? ParseDate(item.ImportedUtc) ?? DateTimeOffset.MinValue).Take(ItemsLimit).ToList();
            }
            // Write the items first. An interrupted first import remains inactive until the source file exists.
            Write(file, items);
            if (source == null) Write(SourceFile(sourceId, "source.json"), new ChatTopicSource { Name = name, Enabled = sourceId == ManualId });
        }
    }

    internal string SaveFeed(string address, string name, string topic, bool automatic)
    {
        Uri uri = ChatTopicFeedClient.Address(address);
        if (!ChatTopic.All.Any(item => item.Id == topic)) throw new ChatException("请选择订阅类别。");
        string id = "feed-" + ChatBackupArchive.DerivedId(uri.AbsoluteUri);
        string label = string.IsNullOrWhiteSpace(name) ? uri.Host : name.Trim();
        if (label.Length > 80) throw new ChatException("来源名称最多 80 字。");
        using (OpenWriteLock())
        {
            var source = LoadSource(id) ?? new ChatTopicSource();
            source.Name = label; source.FeedUrl = uri.AbsoluteUri; source.FeedTopic = topic; source.RefreshAutomatically = automatic;
            Write(SourceFile(id, "source.json"), source);
        }
        return id;
    }

    internal string DueFeed(DateTimeOffset now)
    {
        if (!LoadSettings().Enabled) return null;
        foreach (var item in ListImportedSources())
        {
            var source = LoadSource(item.Id);
            if (source != null && source.Enabled && source.RefreshAutomatically && !string.IsNullOrWhiteSpace(source.FeedUrl) &&
                (!ParseDate(source.LastFeedAttemptUtc).HasValue || now - ParseDate(source.LastFeedAttemptUtc).Value >= TimeSpan.FromHours(6))) return item.Id;
        }
        return null;
    }

    internal async Task<int> RefreshFeedAsync(string id, ChatTopicFeedClient client, DateTimeOffset now, CancellationToken token)
    {
        ChatTopicSource source;
        using (OpenWriteLock())
        {
            source = LoadSource(id);
            if (source == null || string.IsNullOrWhiteSpace(source.FeedUrl)) throw new ChatException("请选择已保存的订阅来源。");
            source.LastFeedAttemptUtc = now.ToUniversalTime().ToString("o");
            Write(SourceFile(id, "source.json"), source);
        }
        var entries = await client.FetchAsync(source.FeedUrl, source.FeedTopic, token);
        token.ThrowIfCancellationRequested();
        Import(id, source.Name, entries, now, true);
        return entries.Count;
    }

    internal void Remove(string sourceId, string itemId)
    {
        string file = SourceFile(sourceId, "items.json");
        using (OpenWriteLock())
        {
            var items = LoadItems(sourceId);
            if (items.RemoveAll(item => item != null && item.Id == itemId) > 0) Write(file, items);
        }
    }

    internal ChatTopicSelection Select(ChatTopic topic, bool localModel, DateTimeOffset now)
    {
        var settings = LoadSettings();
        if (topic == null || !settings.Enabled || (!localModel && !settings.AllowExternalModel)) return null;
        var folder = Path.Combine(root, "sources");
        if (!Directory.Exists(folder)) return null;

        ChatTopicSelection best = null;
        DateTimeOffset bestDate = DateTimeOffset.MinValue;
        foreach (var path in Directory.GetDirectories(folder).OrderBy(value => value, StringComparer.Ordinal))
        {
            string id = Path.GetFileName(path);
            if (!ValidSourceId(id) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
            var source = LoadSource(id);
            if (source == null || !source.Enabled) continue;
            foreach (var item in LoadItems(id))
            {
                if (item == null || item.Topics == null || !item.Topics.Contains(topic.Id) ||
                    string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > ChatTopicMaterial.TitleLimit ||
                    string.IsNullOrWhiteSpace(item.Excerpt) || item.Excerpt.Length > ChatTopicMaterial.ExcerptLimit ||
                    ParseDate(item.LastUsedUtc).GetValueOrDefault(DateTimeOffset.MinValue) > now.AddDays(-7)) continue;
                var date = ParseDate(item.PublishedUtc) ?? ParseDate(item.ImportedUtc) ?? DateTimeOffset.MinValue;
                if (best != null && date <= bestDate) continue;
                best = new ChatTopicSelection(id, source.Name, item);
                bestDate = date;
            }
        }
        return best;
    }

    internal bool CanContinue(ChatTopicReference reference, bool localModel)
    {
        var settings = LoadSettings();
        if (reference == null || !settings.Enabled || (!localModel && !settings.AllowExternalModel)) return false;
        if (!string.IsNullOrEmpty(reference.SourceId))
        {
            var source = LoadSource(reference.SourceId);
            return source != null && source.Enabled && LoadItems(reference.SourceId).Any(item => item != null && item.Id == reference.MaterialId);
        }
        // Older saved invitations contain display metadata only. Accept a unique match to a currently enabled source.
        var folder = Path.Combine(root, "sources");
        if (!Directory.Exists(folder)) return false;
        int matches = 0;
        bool enabled = false;
        foreach (var path in Directory.GetDirectories(folder))
        {
            string id = Path.GetFileName(path);
            if (!ValidSourceId(id) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
            var source = LoadSource(id);
            if (source == null || source.Name != reference.Source) continue;
            int found = LoadItems(id).Count(item => item != null && item.Title == reference.Title && item.Url == reference.Url);
            matches += found;
            if (found > 0 && source.Enabled) enabled = true;
        }
        return matches == 1 && enabled;
    }

    internal void MarkUsed(ChatTopicSelection selection, DateTimeOffset now)
    {
        using (OpenWriteLock())
        {
            var items = LoadItems(selection.SourceId);
            var item = items.FirstOrDefault(value => value != null && value.Id == selection.Material.Id);
            if (item == null) return;
            item.LastUsedUtc = now.ToUniversalTime().ToString("o");
            Write(SourceFile(selection.SourceId, "items.json"), items);
        }
    }

    private FileStream OpenWriteLock()
    {
        Directory.CreateDirectory(root);
        return new FileStream(Path.Combine(root, "write.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }

    private void Write(string path, object value) { files.Write(path, ChatStorage.Json().Serialize(value)); }

    private static string SourceFile(string id, string name)
    {
        if (!ValidSourceId(id)) throw new ChatException("话题来源 ID 格式无效。");
        return Path.Combine("sources", id, name);
    }

    private static bool ValidSourceId(string id) { return id != null && Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9-]{0,63}\z"); }

    private static DateTimeOffset? ParseDate(string text)
    {
        DateTimeOffset date;
        return DateTimeOffset.TryParseExact(text, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ? date : (DateTimeOffset?)null;
    }

    private static ChatTopicMaterial Normalize(ChatTopicMaterial item, DateTimeOffset now)
    {
        if (item == null) throw new ChatException("没有读取到话题素材。");
        string id = (item.Id ?? "").Trim(), title = (item.Title ?? "").Trim(), excerpt = (item.Excerpt ?? "").Trim();
        if (id.Length == 0 || id.Length > 200) throw new ChatException("素材 ID 格式无效。");
        if (title.Length == 0 || title.Length > ChatTopicMaterial.TitleLimit || excerpt.Length == 0 || excerpt.Length > ChatTopicMaterial.ExcerptLimit)
            throw new ChatException("请填写标题和摘录，标题最多 100 字，摘录最多 400 字。");
        var topics = (item.Topics ?? new string[0]).Distinct().ToArray();
        if (topics.Length == 0 || topics.Any(value => !ChatTopic.All.Any(topic => topic.Id == value)))
            throw new ChatException("请为素材选择一个有效话题。");
        string url = (item.Url ?? "").Trim();
        Uri parsed;
        if (url.Length > ChatTopicMaterial.UrlLimit || (url.Length > 0 &&
            (!Uri.TryCreate(url, UriKind.Absolute, out parsed) || (parsed.Scheme != "https" && parsed.Scheme != "http") || parsed.UserInfo.Length > 0)))
            throw new ChatException("素材链接请填写普通的 HTTP 或 HTTPS 地址。");
        var published = ParseDate(item.PublishedUtc);
        return new ChatTopicMaterial { Id = id, Title = title, Excerpt = excerpt, Topics = topics, Url = url,
            PublishedUtc = published.HasValue ? published.Value.ToUniversalTime().ToString("o") : null,
            ImportedUtc = now.ToUniversalTime().ToString("o") };
    }
}
