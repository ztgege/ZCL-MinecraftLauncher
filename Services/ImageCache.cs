using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZCL.Services;

/// <summary>图片加载与磁盘缓存（模组图标）</summary>
public static class ImageCache
{
    private static readonly ConcurrentDictionary<string, ImageSource> Memory = new();
    private static string CacheDir
    {
        get
        {
            var dir = Path.Combine(AppPaths.CacheDir, "icons");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static ImageSource? FromBytes(byte[] bytes)
    {
        try
        {
            var image = new BitmapImage();
            using var stream = new MemoryStream(bytes);
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<ImageSource?> GetUrlAsync(string? url, bool skipLarge = false)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (Memory.TryGetValue(url!, out var cached)) return cached;
        var hash = Convert.ToHexString(SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(url!))).ToLowerInvariant();
        var file = Path.Combine(CacheDir, hash + ".img");
        try
        {
            if (File.Exists(file))
            {
                var bytes = await File.ReadAllBytesAsync(file);
                if (bytes.Length > 0)
                {
                    var image = FromBytes(bytes);
                    if (image != null)
                    {
                        Memory[url!] = image;
                        return image;
                    }
                }
            }
        }
        catch
        {
            // 缓存读取失败时重新下载
        }
        try
        {
            var data = await Net.GetBytesAsync(url!, 15000);
            if (data.Length == 0) return null;
            if (skipLarge && data.Length > 64 * 1024) return null;
            try { await File.WriteAllBytesAsync(file, data); } catch { }
            var source = FromBytes(data);
            if (source != null) Memory[url!] = source;
            return source;
        }
        catch
        {
            return null;
        }
    }
}
