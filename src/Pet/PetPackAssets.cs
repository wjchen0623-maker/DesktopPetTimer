using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

// Names are local to one pack. Installed artwork is read from an immutable
// snapshot, so replacing the on-disk pack cannot change an in-flight action.
internal sealed class PetPackAssets
{
    internal static readonly PetPackAssets Embedded = new PetPackAssets(null);
    internal const int MaxBytes = 48 * 1024 * 1024;
    private readonly Dictionary<string,byte[]> entries;
    private readonly Dictionary<string,BitmapSource> images = new Dictionary<string,BitmapSource>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private long referencedPixels;
    internal bool IsEmbedded { get { return entries == null; } }
    private PetPackAssets(Dictionary<string,byte[]> entries) { this.entries = entries; }

    internal static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }
    internal static PetPackAssets ReadArchive(byte[] bytes)
    {
        var files = new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        using (var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read))
        {
            Require(zip.Entries.Count > 0 && zip.Entries.Count <= 192, "角色包文件数量无效。");
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                string name = entry.FullName;
                Require(Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,99}\.(png|json)\z",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                    && !files.ContainsKey(name), "角色包文件名无效或重复：" + name);
                long limit = name.EndsWith(".json",StringComparison.OrdinalIgnoreCase) ? 512*1024 : 12*1024*1024;
                Require(entry.Length > 0 && entry.Length <= limit && (total += entry.Length) <= MaxBytes, "素材过大：" + name);
                var data = new byte[(int)entry.Length];
                using (var stream = entry.Open())
                {
                    int offset = 0;
                    while (offset < data.Length)
                    {
                        int n = stream.Read(data,offset,data.Length-offset);
                        Require(n > 0, "素材内容不完整：" + name);
                        offset += n;
                    }
                    Require(stream.ReadByte() == -1, "素材长度不一致：" + name);
                }
                files.Add(name,data);
            }
        }
        return new PetPackAssets(files);
    }
    internal bool Contains(string name)
    {
        return IsEmbedded ? typeof(PetPackAssets).Assembly.GetManifestResourceInfo(name) != null : entries.ContainsKey(name);
    }

    private byte[] Bytes(string name)
    {
        byte[] value;
        if (name == null || !entries.TryGetValue(name,out value)) throw new InvalidDataException("缺少素材：" + name);
        return value;
    }
    internal T Json<T>(string name) where T : class
    {
        Require(name != null && name.EndsWith(".json",StringComparison.OrdinalIgnoreCase),"配置文件应为 JSON：" + name);
        using (var stream = IsEmbedded ? AppResources.Open(name) : new MemoryStream(Bytes(name),false))
        using (var reader = new StreamReader(stream))
        {
            var value = new JavaScriptSerializer().Deserialize<T>(reader.ReadToEnd());
            Require(value != null,"JSON 内容为空：" + name);
            return value;
        }
    }
    private static int UInt32(byte[] bytes,int i)
    { return bytes[i]<<24 | bytes[i+1]<<16 | bytes[i+2]<<8 | bytes[i+3]; }

    internal void CheckImage(string name,int width,int height)
    {
        Require(name != null && name.EndsWith(".png",StringComparison.OrdinalIgnoreCase),"图层和立绘应为 PNG：" + name);
        if (IsEmbedded) return;
        var bytes = Bytes(name);
        Require(bytes.Length >= 33 && UInt32(bytes,0) == unchecked((int)0x89504e47) && UInt32(bytes,4) == 0x0d0a1a0a &&
            UInt32(bytes,12) == 0x49484452 && UInt32(bytes,16) == width && UInt32(bytes,20) == height,
            "PNG 尺寸与画布或分层边界不符：" + name);
        if (referenced.Add(name)) referencedPixels += (long)width*height;
        Require(referencedPixels <= 32L*1024*1024,"一个角色包的图片总像素过多。");
    }
    internal void VerifyImages()
    {
        foreach (string file in referenced)
        {
            var bitmap = Image(file);
            int stride = (bitmap.PixelWidth * bitmap.Format.BitsPerPixel + 7) / 8;
            // Force the codec to read through the last row before publishing the pack.
            bitmap.CopyPixels(new System.Windows.Int32Rect(0,bitmap.PixelHeight-1,bitmap.PixelWidth,1),new byte[stride],stride,0);
            images.Remove(file);
        }
    }
    // Browsing the roster must not populate the full-size sprite cache.
    internal BitmapSource Thumbnail(string name)
    {
        const int width = 160;
        if (IsEmbedded) return AppResources.Image(name, width);
        using (var stream = new MemoryStream(Bytes(name), false))
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = width;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
    }

    internal BitmapSource Image(string name)
    {
        if (IsEmbedded) return AppResources.Image(name);
        BitmapSource result;
        if (images.TryGetValue(name,out result)) return result;
        using (var stream = new MemoryStream(Bytes(name),false))
            result = new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
        result.Freeze();
        images.Add(name,result);
        return result;
    }
}
