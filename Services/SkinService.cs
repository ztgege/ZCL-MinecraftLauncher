using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZCL.Services;

/// <summary>皮肤获取与替换。Mojang 官方皮肤 API + 离线皮肤 PNG 支持</summary>
public static class SkinService
{
    /// <summary>从 Mojang 获取皮肤字节（16x16 头像 / 完整皮肤），失败返回 null</summary>
    public static async Task<byte[]?> FetchMojangSkinAsync(string uuid, bool avatar16 = true)
    {
        if (string.IsNullOrEmpty(uuid)) return null;
        try
        {
            using var res = await Net.Client.GetAsync($"https://sessionserver.mojang.com/session/minecraft/profile/{uuid}?unsigned=false");
            if (!res.IsSuccessStatusCode) return null;
            var json = System.Text.Json.Nodes.JsonNode.Parse(await res.Content.ReadAsStringAsync()) as System.Text.Json.Nodes.JsonObject;
            var props = json?["properties"] as System.Text.Json.Nodes.JsonArray;
            if (props == null) return null;
            foreach (var p in props)
            {
                if (p is not System.Text.Json.Nodes.JsonObject prop) continue;
                if (prop["name"]?.GetValue<string>() != "textures") continue;
                var encoded = prop["value"]?.GetValue<string>() ?? "";
                var decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                var skinJson = System.Text.Json.Nodes.JsonNode.Parse(decoded) as System.Text.Json.Nodes.JsonObject;
                var url = skinJson?["textures"]?["SKIN"]?["url"]?.GetValue<string>() ?? "";
                if (string.IsNullOrEmpty(url)) return null;
                using var skinRes = await Net.Client.GetAsync(url);
                if (!skinRes.IsSuccessStatusCode) return null;
                var bytes = await skinRes.Content.ReadAsByteArrayAsync();
                if (!avatar16) return bytes;

                // 切出 8x8~16x16 区域（标准皮肤头部）
                return CropHead(bytes);
            }
        }
        catch
        {
            // 忽略网络异常
        }
        return null;
    }

    /// <summary>把皮肤 PNG 头部区域切出来做头像</summary>
    private static byte[] CropHead(byte[] skinBytes)
    {
        try
        {
            using var stream = new MemoryStream(skinBytes);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return skinBytes;
            var frame = decoder.Frames[0];
            var w = frame.PixelWidth;
            var h = frame.PixelHeight;
            if (w < 32 || h < 32) return skinBytes;

            // 标准皮肤头部在 (8,8) 到 (24,24)，16x16
            var rect = new Int32Rect(8, 8, 16, 16);
            var cropped = new CroppedBitmap(frame, rect);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(cropped));
            using var outStream = new MemoryStream();
            encoder.Save(outStream);
            return outStream.ToArray();
        }
        catch
        {
            return skinBytes;
        }
    }

    /// <summary>本地 PNG → ImageSource（UI 用）</summary>
    public static ImageSource? LoadImageSource(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.UriSource = new Uri(path, UriKind.Absolute);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }

    /// <summary>字节 → ImageSource</summary>
    public static ImageSource? BytesToImageSource(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            using var ms = new MemoryStream(bytes);
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }

    /// <summary>下载后保存为本地 PNG 供 LaunchService 替换使用</summary>
    public static async Task<string?> DownloadAndSaveAsync(string uuid, string saveDir)
    {
        if (string.IsNullOrEmpty(uuid)) return null;
        try
        {
            Directory.CreateDirectory(saveDir);
            var bytes = await FetchMojangSkinAsync(uuid, false);
            if (bytes == null) return null;
            var file = Path.Combine(saveDir, $"{uuid}.png");
            await File.WriteAllBytesAsync(file, bytes);
            return file;
        }
        catch { return null; }
    }
}
