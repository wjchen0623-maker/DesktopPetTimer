using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media.Imaging;

internal static class AppResources
{
    // WPF styles belong to their UI thread. Frozen bitmaps are reused by all windows on that thread.
    [ThreadStatic] private static Dictionary<string, ResourceDictionary> themes;
    [ThreadStatic] private static Dictionary<string, BitmapSource> images;
    private static readonly ConcurrentDictionary<string, Func<BitmapSource, BitmapSource>> layers =
        new ConcurrentDictionary<string, Func<BitmapSource, BitmapSource>>();

    internal static void AddLayer(string name, Func<BitmapSource, BitmapSource> compose)
    {
        layers[name] = compose;
    }

    internal static ResourceDictionary Theme(string name)
    {
        if (themes == null) themes = new Dictionary<string, ResourceDictionary>();
        ResourceDictionary value;
        if (!themes.TryGetValue(name, out value))
        {
            using (Stream stream = Open(name)) value = (ResourceDictionary)XamlReader.Load(stream);
            CharacterTheme.Current.Attach(value);
            themes.Add(name, value);
        }
        return value;
    }

    internal static BitmapSource Image(string name, int decodeWidth = 0)
    {
        if (images == null) images = new Dictionary<string, BitmapSource>();
        string key = name + ":" + decodeWidth;
        BitmapSource value;
        if (images.TryGetValue(key, out value)) return value;
        using (Stream stream = Open(name))
        {
            if (name.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                value = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderByDescending(frame => frame.PixelWidth).First();
            else
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                if (decodeWidth > 0) bitmap.DecodePixelWidth = decodeWidth;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                value = bitmap;
            }
        }
        // The base portrait never needs a second full-resolution cache entry.
        Func<BitmapSource, BitmapSource> compose;
        if (decodeWidth == 0 && layers.TryGetValue(name, out compose)) value = compose(value);
        value.Freeze();
        images.Add(key, value);
        return value;
    }

    internal static Stream Open(string name)
    {
        Stream stream = typeof(AppResources).Assembly.GetManifestResourceStream(name);
        if (stream == null) throw new InvalidOperationException("缺少程序资源：" + name);
        return stream;
    }
}
