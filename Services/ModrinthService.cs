using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZCL.Services;

public sealed class ModInstallResult
{
    public string File { get; set; } = "";
    public string Version { get; set; } = "";
    public long Size { get; set; }
    public List<string> Dependencies { get; set; } = new();
}

public sealed class ModDetail
{
    public string Id { get; set; } = "";
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Body { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public long Downloads { get; set; }
    public long Followers { get; set; }
    public List<string> Categories { get; set; } = new();
    public List<string> Loaders { get; set; } = new();
    public List<string> GameVersions { get; set; } = new();
    public string SourceUrl { get; set; } = "";
    public string IssuesUrl { get; set; } = "";
    public string License { get; set; } = "";
    public string Updated { get; set; } = "";
}

/// <summary>Modrinth 模组搜索、详情与安装（含必需前置递归安装）</summary>
public class ModrinthService
{
    private const string Api = "https://api.modrinth.com/v2";
    private static readonly Dictionary<string, string> LoaderKeys = new()
    {
        ["Fabric"] = "fabric",
        ["Forge"] = "forge",
        ["NeoForge"] = "neoforge",
        ["Quilt"] = "quilt",
    };

    public static string LoaderKey(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        return LoaderKeys.TryGetValue(name!, out var key) ? key : name!.ToLowerInvariant();
    }

    public async Task<string?> GetLatestVersionAsync(string projectId, string mcVersion, string? loader, CancellationToken token = default)
    {
        if (string.IsNullOrEmpty(projectId)) return null;
        try
        {
            var loaderStr = string.IsNullOrEmpty(loader) ? "" : $"&loaders=[\"{loader}\"]";
            var mcStr = string.IsNullOrEmpty(mcVersion) ? "" : $"&game_versions=[\"{mcVersion}\"]";
            var url = $"{Api}/project/{projectId}/version?featured=false&loaders={loaderStr}{mcStr}&version_type=release&limit=1";
            using var res = await Net.Client.GetAsync(url, token);
            if (!res.IsSuccessStatusCode) return null;
            var arr = JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonArray;
            if (arr == null || arr.Count == 0) return null;
            return arr[0]?["id"]?.GetValue<string>();
        }
        catch { return null; }
    }

    public sealed class ModVersionFile
    {
        public string FileName { get; set; } = "";
        public List<string?> Urls { get; set; } = new();
    }

    public async Task<List<ModVersionFile>> GetVersionFilesAsync(string projectId, string versionId, string? loader, CancellationToken token = default)
    {
        var result = new List<ModVersionFile>();
        if (string.IsNullOrEmpty(projectId) || string.IsNullOrEmpty(versionId)) return result;
        try
        {
            var url = $"{Api}/project/{projectId}/version/{versionId}";
            using var res = await Net.Client.GetAsync(url, token);
            if (!res.IsSuccessStatusCode) return result;
            var json = JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonObject;
            var files = json?["files"] as JsonArray;
            if (files == null) return result;
            foreach (var f in files)
            {
                if (f is not JsonObject file) continue;
                var primary = file["primary"]?.GetValue<bool>() ?? false;
                var fn = file["filename"]?.GetValue<string>() ?? "";
                var urls = new List<string?>();
                if (file["url"] is JsonValue u) urls.Add(u.GetValue<string>());
                if (primary || result.Count == 0)
                    result.Insert(0, new ModVersionFile { FileName = fn, Urls = urls });
                else
                    result.Add(new ModVersionFile { FileName = fn, Urls = urls });
            }
            return result;
        }
        catch { return result; }
    }

    private static async Task<JsonNode> RequestAsync(string url)
    {
        try
        {
            return await Net.GetJsonAsync(url, 20000);
        }
        catch (Exception err)
        {
            throw new Exception($"Modrinth 请求失败（{err.Message}）");
        }
    }

    public async Task<(long Total, List<ModHit> Hits)> SearchAsync(string query, string mcVersion, string loader,
        int offset, int limit)
    {
        var facets = new JsonArray { new JsonArray("project_type:mod") };
        if (!string.IsNullOrEmpty(mcVersion)) facets.Add(new JsonArray($"versions:{mcVersion}"));
        if (!string.IsNullOrEmpty(loader)) facets.Add(new JsonArray($"categories:{loader}"));

        var url = $"{Api}/search?query={Uri.EscapeDataString(query ?? "")}" +
                  $"&facets={Uri.EscapeDataString(facets.ToJsonString())}&index=relevance&limit={limit}&offset={offset}";
        var data = await RequestAsync(url);
        var hits = new List<ModHit>();
        foreach (var hit in data["hits"] as JsonArray ?? new JsonArray())
        {
            if (hit == null) continue;
            var versions = (hit["versions"] as JsonArray)?.ToList();
            hits.Add(new ModHit
            {
                Id = hit["project_id"]?.GetValue<string>() ?? "",
                Slug = hit["slug"]?.GetValue<string>() ?? "",
                Title = hit["title"]?.GetValue<string>() ?? "",
                Description = hit["description"]?.GetValue<string>() ?? "",
                IconUrl = hit["icon_url"]?.GetValue<string>() ?? "",
                Author = hit["author"]?.GetValue<string>() ?? "",
                Downloads = hit["downloads"]?.GetValue<long>() ?? 0,
                Categories = (hit["categories"] as JsonArray)?.Select(c => c?.GetValue<string>() ?? "").Where(c => c != "").ToList() ?? new List<string>(),
                LatestGameVersion = versions is { Count: > 0 } ? versions[^1]?.GetValue<string>() ?? "" : "",
            });
        }
        return (data["total_hits"]?.GetValue<long>() ?? 0, hits);
    }

    public async Task<ModDetail> DetailAsync(string projectId)
    {
        var data = await RequestAsync($"{Api}/project/{projectId}");
        var versions = (data["game_versions"] as JsonArray)?.Select(v => v?.GetValue<string>() ?? "")
            .Where(v => v != "").ToList() ?? new List<string>();
        versions.Reverse();
        return new ModDetail
        {
            Id = data["id"]?.GetValue<string>() ?? "",
            Slug = data["slug"]?.GetValue<string>() ?? "",
            Title = data["title"]?.GetValue<string>() ?? "",
            Description = data["description"]?.GetValue<string>() ?? "",
            Body = data["body"]?.GetValue<string>() ?? "",
            IconUrl = data["icon_url"]?.GetValue<string>() ?? "",
            Downloads = data["downloads"]?.GetValue<long>() ?? 0,
            Followers = data["followers"]?.GetValue<long>() ?? 0,
            Categories = (data["categories"] as JsonArray)?.Select(c => c?.GetValue<string>() ?? "").Where(c => c != "").ToList() ?? new(),
            Loaders = (data["loaders"] as JsonArray)?.Select(c => c?.GetValue<string>() ?? "").Where(c => c != "").ToList() ?? new(),
            GameVersions = versions.Take(10).ToList(),
            SourceUrl = data["source_url"]?.GetValue<string>() ?? "",
            IssuesUrl = data["issues_url"]?.GetValue<string>() ?? "",
            License = data["license"]?["name"]?.GetValue<string>() ?? "",
            Updated = data["updated"]?.GetValue<string>() ?? "",
        };
    }

    private static async Task<(long Done, long Total)> DownloadToAsync(string url, string target,
        Action<ModInstallTask>? onProgress)
    {
        // 复用 Net 的下载实现：.part 断点续传 + 大文件多连接 + 卡住自动换源
        var lastPercent = -1;
        var lastAt = DateTime.MinValue;
        await Net.DownloadFileAsync(new[] { url }, target, CancellationToken.None, (done, total) =>
        {
            var percent = total > 0 ? Math.Min(100, (int)Math.Round(done * 100.0 / total)) : 0;
            if (percent == lastPercent && (DateTime.Now - lastAt).TotalMilliseconds < 150) return;
            lastPercent = percent;
            lastAt = DateTime.Now;
            onProgress?.Invoke(new ModInstallTask { Phase = "download", Done = done, Total = total, Percent = percent });
        });
        var size = File.Exists(target) ? new FileInfo(target).Length : 0;
        return (size, size);
    }

    private static readonly Dictionary<string, (string Title, string Slug)> ProjectCache = new();

    /// <summary>获取项目的显示名与 slug（用于判断前置是否已经装在 mods 目录里）</summary>
    private async Task<(string Title, string Slug)> ProjectInfoAsync(string projectId)
    {
        lock (ProjectCache)
        {
            if (ProjectCache.TryGetValue(projectId, out var cached)) return cached;
        }
        try
        {
            var node = await RequestAsync($"{Api}/project/{projectId}");
            var title = node?["title"]?.GetValue<string>() ?? projectId;
            var slug = node?["slug"]?.GetValue<string>() ?? title;
            var info = (title, slug);
            lock (ProjectCache) ProjectCache[projectId] = info;
            return info;
        }
        catch
        {
            return (projectId, projectId);
        }
    }

    private static bool HasInstalled(string modsDir, string slug)
    {
        if (!Directory.Exists(modsDir)) return false;
        foreach (var file in Directory.EnumerateFiles(modsDir, "*.jar"))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith(slug, StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(slug.Replace('-', '_'), StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(slug.Replace("-", ""), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public async Task<ModInstallResult> InstallAsync(string projectId, string mcVersion, string loader, string dir,
        Action<ModInstallTask>? onProgress, HashSet<string>? seen = null, int depth = 0,
        string? title = null, string? parentTitle = null, bool isDependency = false)
    {
        if (string.IsNullOrEmpty(projectId)) throw new Exception("缺少模组标识");
        if (string.IsNullOrEmpty(dir)) throw new Exception("缺少目标版本目录");
        var visited = seen ?? new HashSet<string>();
        if (visited.Contains(projectId)) return new ModInstallResult();
        visited.Add(projectId);

        // 统一补上项目信息，便于界面把每个前置单独显示成一条下载任务
        Action<ModInstallTask>? report = onProgress == null
            ? null
            : task =>
            {
                task.ProjectId = projectId;
                task.Title = title ?? "";
                task.ParentTitle = parentTitle ?? "";
                task.IsDependency = isDependency;
                onProgress(task);
            };
        report?.Invoke(new ModInstallTask { Phase = "resolve" });

        var query = new List<string>();
        if (!string.IsNullOrEmpty(mcVersion))
            query.Add("game_versions=" + Uri.EscapeDataString(new JsonArray(mcVersion).ToJsonString()));
        if (!string.IsNullOrEmpty(loader))
            query.Add("loaders=" + Uri.EscapeDataString(new JsonArray(loader).ToJsonString()));
        var url = $"{Api}/project/{projectId}/version" + (query.Count > 0 ? "?" + string.Join("&", query) : "");
        var versions = await RequestAsync(url) as JsonArray;
        if (versions == null || versions.Count == 0)
            throw new Exception("该模组没有匹配当前游戏版本与加载器的文件");
        var version = versions[0]!;
        var files = version["files"] as JsonArray ?? new JsonArray();
        var file = files.FirstOrDefault(f => f?["primary"]?.GetValue<bool>() == true) ?? files.FirstOrDefault();
        var fileUrl = file?["url"]?.GetValue<string>();
        if (string.IsNullOrEmpty(fileUrl)) throw new Exception("该模组版本没有可下载的文件");

        var modsDir = Path.Combine(dir, "mods");
        Directory.CreateDirectory(modsDir);
        var baseName = file?["filename"]?.GetValue<string>() ?? $"{projectId}.jar";
        try { baseName = Uri.UnescapeDataString(baseName); } catch { }
        var target = Path.Combine(modsDir, Path.GetFileName(baseName));

        var result = await DownloadToAsync(fileUrl!, target, report);

        var dependencies = new List<string>();
        var required = depth < 2
            ? (version["dependencies"] as JsonArray ?? new JsonArray())
                .Where(d => d?["dependency_type"]?.GetValue<string>() == "required")
                .ToList()
            : new List<JsonNode?>();
        foreach (var dep in required)
        {
            var depId = dep?["project_id"]?.GetValue<string>() ?? dep?["version_id"]?.GetValue<string>();
            if (string.IsNullOrEmpty(depId) || visited.Contains(depId!)) continue;
            try
            {
                var (depTitle, depSlug) = await ProjectInfoAsync(depId!);
                // 当前游戏版本里已经有这个前置，就不重复下载
                if (HasInstalled(modsDir, depSlug))
                {
                    dependencies.Add(depTitle);
                    continue;
                }
                var installed = await InstallAsync(depId!, mcVersion, loader, dir, onProgress, visited, depth + 1,
                    depTitle, title ?? projectId, true);
                if (!string.IsNullOrEmpty(installed.File)) dependencies.Add(installed.File);
            }
            catch
            {
                // 前置安装失败不阻塞主模组
            }
        }

        report?.Invoke(new ModInstallTask { Phase = "done", Done = result.Done, Total = result.Total, Percent = 100 });
        return new ModInstallResult
        {
            File = Path.GetFileName(target),
            Version = version["version_number"]?.GetValue<string>() ?? version["name"]?.GetValue<string>() ?? "",
            Size = result.Done,
            Dependencies = dependencies,
        };
    }

    public static void ConfigureModMenu(string dir, Dictionary<string, object> patch)
    {
        var file = Path.Combine(dir, "config", "modmenu.json");
        JsonObject config = new();
        try
        {
            if (File.Exists(file)) config = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new JsonObject();
        }
        catch
        {
            // 配置损坏时重新生成
        }
        foreach (var pair in patch)
        {
            // 不能用 JsonValue.Create(object)：.NET 10 里会因为没有 TypeInfoResolver 抛异常
            config[pair.Key] = pair.Value switch
            {
                null => null,
                bool b => JsonValue.Create(b),
                string s => JsonValue.Create(s),
                int i => JsonValue.Create(i),
                long l => JsonValue.Create(l),
                double d => JsonValue.Create(d),
                _ => JsonValue.Create(pair.Value.ToString()),
            };
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, config.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
