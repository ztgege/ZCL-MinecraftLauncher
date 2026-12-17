using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace ZCL.Services;

/// <summary>Mojang 版本清单与游戏文件安装（支持断点续传）</summary>
public class InstallerService
{
    private static readonly Dictionary<string, string> ManifestUrls = new()
    {
        ["official"] = "https://launchermeta.mojang.com/mc/game/version_manifest_v2.json",
        ["bmclapi"] = "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json",
    };

    private readonly Dictionary<string, (DateTime Time, GameManifest Data)> _manifestCache = new();

    public const string BmclApi = "https://bmclapi2.bangbang93.com";

    public static string MirrorLibraryUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        return url
            .Replace("https://libraries.minecraft.net", $"{BmclApi}/maven")
            .Replace("http://files.minecraftforge.net/maven", $"{BmclApi}/maven")
            .Replace("https://maven.minecraftforge.net", $"{BmclApi}/maven");
    }

    private static List<string> VersionJsonUrls(string id, string? url, string source)
    {
        var urls = new List<string>();
        var mirror = $"{BmclApi}/version/{id}/json";
        if (source == "bmclapi")
        {
            urls.Add(mirror);
            if (!string.IsNullOrEmpty(url)) urls.Add(url!);
        }
        else
        {
            if (!string.IsNullOrEmpty(url)) urls.Add(url!);
            urls.Add(mirror);
        }
        return urls.Distinct().ToList();
    }

    private static List<string> ClientJarUrls(string id, JsonObject json, string source)
    {
        var mirror = $"{BmclApi}/version/{id}/client";
        var official = json["downloads"]?["client"]?["url"]?.GetValue<string>();
        if (source == "bmclapi") return official == null ? new List<string> { mirror } : new List<string> { mirror, official };
        return official == null ? new List<string> { mirror } : new List<string> { official, mirror };
    }

    private static List<string> AssetObjectUrls(string hash, string source)
    {
        var sub = hash.Substring(0, 2);
        var official = $"https://resources.download.minecraft.net/{sub}/{hash}";
        var mirror = $"{BmclApi}/assets/{sub}/{hash}";
        return source == "bmclapi" ? new List<string> { mirror, official } : new List<string> { official, mirror };
    }

    /// <summary>供 IntegrityService 调用</summary>
    public static List<string> AssetObjectUrlsPublic(string hash, string source) => AssetObjectUrls(hash, source);

    public async Task<GameManifest> GetManifestAsync(string source, bool force = false)
    {
        source = ManifestUrls.ContainsKey(source) ? source : "official";
        if (!force && _manifestCache.TryGetValue(source, out var cached) &&
            DateTime.Now - cached.Time < TimeSpan.FromMinutes(10))
            return cached.Data;

        var url = ManifestUrls[source];
        var json = await Net.GetJsonAsync(url, 20000);
        var manifest = new GameManifest
        {
            LatestRelease = json["latest"]?["release"]?.GetValue<string>() ?? "",
            LatestSnapshot = json["latest"]?["snapshot"]?.GetValue<string>() ?? "",
        };
        foreach (var item in json["versions"] as JsonArray ?? new JsonArray())
        {
            if (item == null) continue;
            manifest.Versions.Add(new ManifestEntry
            {
                Id = item["id"]?.GetValue<string>() ?? "",
                Type = item["type"]?.GetValue<string>() ?? "release",
                ReleaseTime = item["releaseTime"]?.GetValue<string>() ?? "",
                Url = item["url"]?.GetValue<string>() ?? "",
            });
        }
        _manifestCache[source] = (DateTime.Now, manifest);
        return manifest;
    }

    private static bool RuleAllowed(JsonObject rule)
    {
        if (rule["features"] != null) return false;
        var os = rule["os"] as JsonObject;
        if (os != null)
        {
            var name = os["name"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(name) && name != "windows") return false;
            var arch = os["arch"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(arch) && arch != (Environment.Is64BitProcess ? "x64" : "x86")) return false;
        }
        return true;
    }

    public static bool LibAllowed(JsonObject lib)
    {
        var rules = lib["rules"] as JsonArray;
        if (rules == null || rules.Count == 0) return true;
        var allowed = false;
        foreach (var ruleNode in rules)
        {
            if (ruleNode is not JsonObject rule) continue;
            if (RuleAllowed(rule)) allowed = rule["action"]?.GetValue<string>() == "allow";
        }
        return allowed;
    }

    private static JsonObject? NativeClassifier(JsonObject lib)
        => (lib["downloads"]?["classifiers"]?["natives-windows"] ?? lib["downloads"]?["classifiers"]?["natives-windows-64"]) as JsonObject;

    private static async Task RunPool<T>(IReadOnlyList<T> items, int limit, Func<T, Task> worker,
        CancellationToken token)
    {
        var index = -1;
        var runners = new List<Task>();
        var size = Math.Min(limit, Math.Max(items.Count, 1));
        for (var i = 0; i < size; i++)
        {
            runners.Add(Task.Run(async () =>
            {
                while (true)
                {
                    if (token.IsCancellationRequested) return;
                    var current = Interlocked.Increment(ref index);
                    if (current >= items.Count) return;
                    await worker(items[current]);
                }
            }, token));
        }
        await Task.WhenAll(runners);
    }

    private static bool IsValidJson(string file)
    {
        try
        {
            JsonNode.Parse(File.ReadAllText(file));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<object> InstallAsync(string root, string id, string? url, string source, CancellationToken token,
        Action<InstallProgress> onProgress)
    {
        var concurrency = Math.Clamp(App.Settings.downloadConcurrency, 2, 64);
        var dir = Path.Combine(root, "versions", id);
        Directory.CreateDirectory(dir);

        onProgress(new InstallProgress("json", "获取版本信息", 0, 1));
        JsonObject? json = null;
        string lastError = "";
        foreach (var candidate in VersionJsonUrls(id, url, source))
        {
            try
            {
                json = await Net.GetJsonAsync(candidate, 20000, token) as JsonObject;
                break;
            }
            catch (Exception err)
            {
                lastError = err.Message;
            }
        }
        if (json == null) throw new Exception($"无法获取版本 {id} 的信息（{(lastError == "" ? "网络错误" : lastError)}）");
        File.WriteAllText(Path.Combine(dir, $"{id}.json"),
            json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        onProgress(new InstallProgress("json", "版本信息已获取", 1, 1));

        token.ThrowIfCancellationRequested();

        var libs = new List<JsonObject>();
        var natives = new List<JsonObject>();
        foreach (var libNode in json["libraries"] as JsonArray ?? new JsonArray())
        {
            if (libNode is not JsonObject lib) continue;
            if (!LibAllowed(lib)) continue;
            if (lib["downloads"]?["artifact"]?["path"] != null) libs.Add(lib);
            var native = NativeClassifier(lib);
            if (native != null) natives.Add(native);
        }

        var assetIndex = json["assetIndex"] as JsonObject ?? throw new Exception("该版本缺少资源索引信息");

        onProgress(new InstallProgress("client", "下载客户端核心", 0, 1));
        var jarPath = Path.Combine(dir, $"{id}.jar");
        long? clientSize = null;
        try { clientSize = json["downloads"]?["client"]?["size"]?.GetValue<long>(); } catch { }
        var jarOk = File.Exists(jarPath) && new FileInfo(jarPath).Length > 0 &&
                    (clientSize == null || new FileInfo(jarPath).Length == clientSize.Value);
        if (!jarOk)
        {
            await Net.DownloadFileAsync(ClientJarUrls(id, json, source), jarPath, token,
                (done, total) => onProgress(new InstallProgress("client", "下载客户端核心", done, total)));
        }
        onProgress(new InstallProgress("client", "客户端核心就绪", 1, 1));

        onProgress(new InstallProgress("index", "下载资源索引", 0, 1));
        var indexDir = Path.Combine(root, "assets", "indexes");
        Directory.CreateDirectory(indexDir);
        var indexId = assetIndex["id"]?.GetValue<string>() ?? "legacy";
        var indexPath = Path.Combine(indexDir, $"{indexId}.json");
        if (File.Exists(indexPath) && !IsValidJson(indexPath)) TryDelete(indexPath);

        if (!File.Exists(indexPath))
        {
            var official = assetIndex["url"]?.GetValue<string>();
            var mirror = $"{BmclApi}/assets/indexes/{indexId}.json";
            var urls = source == "bmclapi"
                ? new List<string?> { mirror, official }
                : new List<string?> { official, mirror };
            await Net.DownloadFileAsync(urls, indexPath, token);
        }
        var alias = Path.Combine(indexDir, $"{id}.json");
        if (File.Exists(alias) && !IsValidJson(alias)) TryDelete(alias);
        if (!File.Exists(alias)) File.Copy(indexPath, alias, true);
        onProgress(new InstallProgress("index", "资源索引就绪", 1, 1));

        var libDone = 0;
        await RunPool(libs, Math.Max(4, concurrency / 2), async lib =>
        {
            var artifact = lib["downloads"]!["artifact"]!;
            var path = artifact["path"]!.GetValue<string>();
            var dest = Path.Combine(root, "libraries", path.Replace('/', Path.DirectorySeparatorChar));
            long? libSize = null;
            try { libSize = artifact["size"]?.GetValue<long>(); } catch { }
            var libOk = File.Exists(dest) && new FileInfo(dest).Length > 0 &&
                        (libSize == null || new FileInfo(dest).Length == libSize.Value);
            if (!libOk)
            {
                var artifactUrl = artifact["url"]?.GetValue<string>();
                var urls = source == "bmclapi"
                    ? new List<string?> { MirrorLibraryUrl(artifactUrl), artifactUrl }
                    : new List<string?> { artifactUrl, MirrorLibraryUrl(artifactUrl) };
                await Net.DownloadFileAsync(urls, dest, token);
            }
            var done = Interlocked.Increment(ref libDone);
            onProgress(new InstallProgress("libraries", $"依赖库 {done}/{libs.Count}", done, libs.Count));
        }, token);

        if (natives.Count > 0)
        {
            var nativeDir = Path.Combine(dir, "natives");
            Directory.CreateDirectory(nativeDir);
            var nativeDone = 0;
            await RunPool(natives, Math.Max(2, concurrency / 4), async native =>
            {
                var path = native["path"]!.GetValue<string>();
                var name = path.Split('/').Last();
                var zipPath = Path.Combine(nativeDir, name);
                var nativeUrl = native["url"]?.GetValue<string>();
                var urls = source == "bmclapi"
                    ? new List<string?> { MirrorLibraryUrl(nativeUrl), nativeUrl }
                    : new List<string?> { nativeUrl, MirrorLibraryUrl(nativeUrl) };
                if (!File.Exists(zipPath)) await Net.DownloadFileAsync(urls, zipPath, token);
                try
                {
                    ZipFile.ExtractToDirectory(zipPath, nativeDir, true);
                }
                catch
                {
                    // 忽略包含非法条目的压缩包
                }
                TryDelete(zipPath);
                var done = Interlocked.Increment(ref nativeDone);
                onProgress(new InstallProgress("natives", $"本地库 {done}/{natives.Count}", done, natives.Count));
            }, token);
        }

        var index = JsonNode.Parse(File.ReadAllText(indexPath)) as JsonObject ?? new JsonObject();
        var objects = (index["objects"] as JsonObject)?.ToList() ?? new List<KeyValuePair<string, JsonNode?>>();
        var assetDone = 0;
        onProgress(new InstallProgress("assets", $"资源文件 0/{objects.Count}", 0, objects.Count));
        await RunPool(objects, concurrency, async pair =>
        {
            var hash = pair.Value?["hash"]?.GetValue<string>();
            if (string.IsNullOrEmpty(hash)) return;
            var dest = Path.Combine(root, "assets", "objects", hash.Substring(0, 2), hash);
            long? size = null;
            try { size = pair.Value?["size"]?.GetValue<long>(); } catch { }
            var info = new FileInfo(dest);
            var need = !info.Exists || info.Length == 0 || (size != null && info.Length != size.Value);
            if (need) await Net.DownloadFileAsync(AssetObjectUrls(hash, source), dest, token);
            var done = Interlocked.Increment(ref assetDone);
            if (done % 10 == 0 || done == objects.Count)
                onProgress(new InstallProgress("assets", $"资源文件 {done}/{objects.Count}", done, objects.Count));
        }, token);

        onProgress(new InstallProgress("base", "原版文件下载完成", 1, 1));
        MarkComplete(root, id);
        return new { id, libraries = libs.Count, assets = objects.Count };
    }

    /// <summary>安装完成标记：只有整条安装流程跑完才会写入</summary>
    private static string MarkerFile(string root, string id) =>
        Path.Combine(VersionService.VersionDir(root, id), ".zcl-installed");

    public static bool IsComplete(string root, string id) => File.Exists(MarkerFile(root, id));

    public static void MarkComplete(string root, string id)
    {
        try
        {
            Directory.CreateDirectory(VersionService.VersionDir(root, id));
            File.WriteAllText(MarkerFile(root, id), DateTimeOffset.Now.ToString("O"));
        }
        catch
        {
            // 标记写入失败不影响游戏本身
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
        }
        catch
        {
            // 忽略删除失败
        }
    }
}
