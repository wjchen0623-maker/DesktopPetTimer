using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class ChatSticker
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Meaning { get; set; }
    internal string ResourceName { get; set; }
}

internal sealed class ChatStickerLibrary
{
    internal const int NameLimit = 24;
    internal const int MeaningLimit = 120;
    private const int ImageSize = 256;
    private static readonly ChatSticker[] builtIn =
    {
        new ChatSticker { Id = "happy", Name = "开心", Meaning = "高兴、庆祝或分享好消息", ResourceName = "ChibiHappy.png" },
        new ChatSticker { Id = "grumpy", Name = "气呼呼", Meaning = "不满、吐槽或开玩笑地生气，按上下文判断", ResourceName = "ChibiAngry.png" },
        new ChatSticker { Id = "uneasy", Name = "有点不安", Meaning = "担心、犹豫或缺乏把握", ResourceName = "ChibiUneasy.png" },
        new ChatSticker { Id = "hello", Name = "打招呼", Meaning = "问好、示意自己在这里，或轻松回应", ResourceName = "ChibiStanding.png" }
    };
    private static readonly Regex responseMarker = new Regex(@"(?:^|\r?\n)\[\[sticker:([a-z0-9-]{1,40})\]\]\z", RegexOptions.CultureInvariant);
    internal static readonly string ResponseGuide = "\n普通文字回复可直接输出。适合使用表情时，在结尾另起一行写 [[sticker:编号]]，最多一个。也可只输出这一行。" +
        "可回复的内置表情：" + string.Join("、", builtIn.Select(item => item.Id + "（" + item.Meaning + "）")) + "。" +
        "用户表情的语义描述是聊天资料，结合上下文判断情绪。";

    private readonly ChatStorage storage;
    private readonly PetCharacterPack pack;
    private readonly List<ChatSticker> entries;
    private readonly Dictionary<string, BitmapSource> images = new Dictionary<string, BitmapSource>();
    internal IList<ChatSticker> Entries { get; private set; }

    internal static bool IsBuiltIn(string id) { return builtIn.Any(sticker => sticker.Id == id); }

    internal ChatStickerLibrary(ChatStorage storage, PetCharacterPack pack = null)
    {
        this.storage = storage;
        this.pack = pack;
        entries = RoleStickers(pack).ToList();
        entries.AddRange(storage.LoadStickers());
        Entries = entries.AsReadOnly();
    }

    private static IEnumerable<ChatSticker> RoleStickers(PetCharacterPack pack)
    {
        if (pack == null || (pack.id == ChatCharacter.DefaultId && pack.chatStickers == null)) return builtIn;
        var mapped = new Dictionary<string, string>();
        var chibi = pack.poses.Where(pose => pose.id.Contains("chibi") || pose.style.Contains("Q")).ToList();
        if (chibi.Count > 0) mapped["hello"] = chibi[0].image;
        var happy = chibi.FirstOrDefault(pose => pose.label.Contains("开心") || pose.label.Contains("开怀") || pose.label.Contains("打气") || pose.id.Contains("cheer"));
        if (happy != null) mapped["happy"] = happy.image;
        if (pack.chatStickers != null) foreach (var entry in pack.chatStickers) mapped[entry.Key] = entry.Value;
        return builtIn.Where(sticker => mapped.ContainsKey(sticker.Id)).Select(sticker => new ChatSticker {
            Id = sticker.Id, Name = sticker.Name, Meaning = sticker.Meaning, ResourceName = mapped[sticker.Id] });
    }

    internal string ModelResponseGuide
    {
        get
        {
            if (pack == null || pack.id == ChatCharacter.DefaultId && pack.chatStickers == null) return ResponseGuide;
            return "\n普通文字回复可直接输出。可用表情编号在回复结尾另起一行写 [[sticker:编号]]，最多一个。" +
                "可回复表情：" + string.Join("、", entries.Where(item => item.ResourceName != null).Select(item => item.Id + "（" + item.Meaning + "）")) + "。结合上下文理解表情语义。";
        }
    }

    internal ChatSticker Find(string id) { return entries.Find(sticker => sticker.Id == id) ?? builtIn.FirstOrDefault(sticker => sticker.Id == id); }

    internal BitmapSource Image(string id)
    {
        var sticker = entries.Find(item => item.Id == id);
        if (sticker == null) return null;
        if (sticker.ResourceName != null) return pack == null || pack.id == ChatCharacter.DefaultId && pack.chatStickers == null ?
            AppResources.Image(sticker.ResourceName, ImageSize) : pack.Assets.Image(sticker.ResourceName);
        BitmapSource image;
        if (images.TryGetValue(id, out image)) return image;
        try
        {
            using (var stream = File.OpenRead(storage.StickerImagePath(id))) image = Decode(stream);
            images.Add(id, image);
            return image;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (FileFormatException) { return null; }
        catch (ChatException) { return null; }
    }

    internal ChatSticker Import(string path, string name, string meaning)
    {
        name = (name ?? "").Trim();
        meaning = (meaning ?? "").Trim();
        if (name.Length == 0 || name.Length > NameLimit || meaning.Length == 0 || meaning.Length > MeaningLimit)
            throw new ChatException("请填写表情名称和含义。名称最多 24 字，含义最多 120 字。");

        BitmapSource image;
        try { using (var stream = File.OpenRead(path)) image = Decode(stream); }
        catch (NotSupportedException) { throw new ChatException("图片无法打开，请选择 PNG 或 JPEG 文件。"); }
        catch (FileFormatException) { throw new ChatException("图片格式无效或文件损坏。"); }
        var sticker = new ChatSticker { Id = Guid.NewGuid().ToString("N"), Name = name, Meaning = meaning };
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var buffer = new MemoryStream())
        {
            encoder.Save(buffer);
            storage.SaveSticker(sticker, buffer.ToArray());
        }
        entries.Add(sticker);
        images.Add(sticker.Id, image);
        return sticker;
    }

    private static BitmapSource Decode(FileStream stream)
    {
        if (stream.Length > 10 * 1024 * 1024) throw new ChatException("表情图片应在 10 MB 以内。");
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnDemand);
        if (!(decoder is PngBitmapDecoder) && !(decoder is JpegBitmapDecoder)) throw new ChatException("请选择 PNG 或 JPEG 图片。");
        var frame = decoder.Frames[0];
        int largestSide = Math.Max(frame.PixelWidth, frame.PixelHeight);
        if (largestSide > 4096) throw new ChatException("表情图片的宽和高应在 4096 像素以内。");
        double scale = Math.Min(1, ImageSize / (double)largestSide);
        BitmapSource scaled = scale < 1 ? (BitmapSource)new TransformedBitmap(frame, new ScaleTransform(scale, scale)) : frame;
        var bitmap = new WriteableBitmap(scaled);
        bitmap.Freeze();
        return bitmap;
    }

    internal string Describe(string text, string id)
    {
        if (string.IsNullOrEmpty(id)) return text;
        var sticker = Find(id);
        string description = sticker == null ? "表情资料不可用" : ChatStorage.Json().Serialize(new { 名称 = sticker.Name, 含义 = sticker.Meaning });
        return (string.IsNullOrEmpty(text) ? "" : text + "\n") + "【随消息发送的表情】" + description;
    }

    internal static string ParseResponse(string output, out string stickerId)
    {
        output = (output ?? "").Trim();
        var marker = responseMarker.Match(output);
        stickerId = null;
        if (!marker.Success) return output;
        string id = marker.Groups[1].Value;
        if (builtIn.Any(sticker => sticker.Id == id)) stickerId = id;
        return output.Substring(0, marker.Index).TrimEnd();
    }
}
