using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class AppResources
{
    // WPF styles belong to their UI thread. Frozen bitmaps are reused by all windows on that thread.
    [ThreadStatic] private static Dictionary<string, ResourceDictionary> themes;
    [ThreadStatic] private static Dictionary<string, BitmapSource> images;
    // Keep full-size artwork alive while displayed or recently used. A clip or
    // another window holding a frame must still get the same frozen instance.
    [ThreadStatic] private static Dictionary<string, WeakReference<BitmapSource>> artwork;
    [ThreadStatic] private static List<BitmapSource> recent;
    [ThreadStatic] private static DispatcherTimer expireRecent;
    [ThreadStatic] private static int decodedSinceSweep;
    private const int RecentLimit = 4;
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
        WeakReference<BitmapSource> entry;
        if (artwork != null && artwork.TryGetValue(key, out entry) && entry.TryGetTarget(out value))
            return expireRecent.IsEnabled ? Remember(value) : value;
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
        if ((long)value.PixelWidth * value.PixelHeight >= 1024 * 1024)
        {
            if (artwork == null) artwork = new Dictionary<string, WeakReference<BitmapSource>>();
            artwork[key] = new WeakReference<BitmapSource>(value);
            ScheduleReclaim();
            return Remember(value);
        }
        images.Add(key, value);
        return value;
    }

    // Most WPF pixel storage is native. CLR heap activity alone can leave
    // hundreds of MiB awaiting collection after a tour of the gallery.
    private static void ScheduleReclaim()
    {
        if (expireRecent == null)
        {
            recent = new List<BitmapSource>(RecentLimit);
            expireRecent = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            expireRecent.Tick += delegate
            {
                expireRecent.Stop();
                recent.Clear();
                // Skip a lone startup image. Count isolated loads across bursts.
                if (decodedSinceSweep < 2) return;
                decodedSinceSweep = 0;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, false);
            };
        }
        expireRecent.Stop();
        expireRecent.Start();
        // Eight new 1024x1536 textures alone represent 48 MiB. Request
        // background collection only on misses, never on animation ticks.
        if (++decodedSinceSweep % 8 == 0)
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, false);
    }

    private static BitmapSource Remember(BitmapSource value)
    {
        if (recent.Count > 0 && ReferenceEquals(recent[recent.Count - 1], value)) return value;
        recent.Remove(value);
        if (recent.Count == RecentLimit) recent.RemoveAt(0);
        recent.Add(value);
        return value;
    }

    internal static Stream Open(string name)
    {
        Stream stream = typeof(AppResources).Assembly.GetManifestResourceStream(name);
        if (stream == null) throw new InvalidOperationException("缺少程序资源：" + name);
        return stream;
    }
}
