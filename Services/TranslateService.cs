using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZCL.Services;

/// <summary>模组简介自动翻译（MyMemory / Google 双通道）</summary>
public static class TranslateService
{
    private static readonly Dictionary<string, string> Cache = new();
    private const int Chunk = 480;

    private static bool HasChinese(string text)
    {
        var count = Regex.Matches(text, "[\\u4e00-\\u9fa5]").Count;
        return count > text.Length * 0.3;
    }

    private static List<string> SplitText(string text, int limit = Chunk)
    {
        var chunks = new List<string>();
        var rest = text ?? "";
        while (rest.Length > limit)
        {
            var cut = rest.LastIndexOf('\n', Math.Min(limit, rest.Length - 1));
            if (cut < limit * 0.4) cut = rest.LastIndexOf(". ", Math.Min(limit, rest.Length - 1), StringComparison.Ordinal);
            if (cut < limit * 0.4) cut = rest.LastIndexOf(' ', Math.Min(limit, rest.Length - 1));
            if (cut < limit * 0.4) cut = limit;
            chunks.Add(rest[..(cut + 1)]);
            rest = rest[(cut + 1)..];
        }
        if (rest.Trim().Length > 0) chunks.Add(rest);
        return chunks;
    }

    private static async Task<string> MyMemoryAsync(string text)
    {
        var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair=en|zh-CN";
        var data = await Net.GetJsonAsync(url, 15000);
        var output = data["responseData"]?["translatedText"]?.GetValue<string>() ?? "";
        if (string.IsNullOrEmpty(output)) throw new Exception("翻译服务没有返回内容");
        if (output.Contains("MYMEMORY WARNING")) throw new Exception("免费翻译额度已用完");
        return output;
    }

    private static async Task<string> GoogleAsync(string text)
    {
        var url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=zh-CN&dt=t&q={Uri.EscapeDataString(text)}";
        var data = await Net.GetJsonAsync(url, 8000);
        var segments = data[0] as JsonArray ?? new JsonArray();
        var output = string.Concat(segments.Select(part => part?[0]?.GetValue<string>() ?? ""));
        if (string.IsNullOrEmpty(output)) throw new Exception("翻译服务没有返回内容");
        return output;
    }

    public static async Task<string> TranslateAsync(string text)
    {
        var source = (text ?? "").Trim();
        if (source.Length == 0) return "";
        if (Cache.TryGetValue(source, out var cached)) return cached;
        if (HasChinese(source))
        {
            Cache[source] = source;
            return source;
        }
        var parts = new List<string>();
        foreach (var chunk in SplitText(source))
        {
            var translated = "";
            try { translated = await MyMemoryAsync(chunk); } catch { }
            if (string.IsNullOrEmpty(translated))
            {
                try { translated = await GoogleAsync(chunk); } catch { }
            }
            parts.Add(string.IsNullOrEmpty(translated) ? chunk : translated);
        }
        var result = string.Concat(parts);
        Cache[source] = result;
        return result;
    }
}
