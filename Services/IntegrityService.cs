using System.IO;
using System.Text.Json.Nodes;

namespace ZCL.Services;

/// <summary>完整性校验 + 一键修复：对比 jar/libraries/assets 是否齐全</summary>
public static class IntegrityService
{
    public sealed class DiagnosisResult
    {
        public int MissingJar { get; set; }
        public int MissingLibs { get; set; }
        public int BrokenAssets { get; set; }
        public string Message { get; set; } = "";
        public bool NeedsRepair => MissingJar + MissingLibs + BrokenAssets > 0;
    }

    public static async Task<DiagnosisResult> DiagnoseAsync(string root, string versionId, CancellationToken token)
    {
        var result = new DiagnosisResult();
        var dir = VersionService.VersionDir(root, versionId);
        var jsonPath = Path.Combine(dir, $"{versionId}.json");
        if (!File.Exists(jsonPath))
        {
            result.Message = $"未找到 {versionId}.json，无法诊断";
            return result;
        }

        JsonObject json;
        try { json = JsonNode.Parse(await File.ReadAllTextAsync(jsonPath, token)) as JsonObject ?? new JsonObject(); }
        catch
        {
            result.Message = "版本 json 已损坏";
            return result;
        }

        // 客户端 jar
        var jarPath = Path.Combine(dir, $"{versionId}.jar");
        long? jarSize = null;
        try { jarSize = json["downloads"]?["client"]?["size"]?.GetValue<long>(); } catch { }
        if (!File.Exists(jarPath) || new FileInfo(jarPath).Length == 0 ||
            (jarSize.HasValue && new FileInfo(jarPath).Length != jarSize.Value))
            result.MissingJar = 1;

        // 依赖库
        var libs = new List<(JsonObject Lib, string Path, long? Size, string Url)>();
        foreach (var libNode in json["libraries"] as JsonArray ?? new JsonArray())
        {
            if (libNode is not JsonObject lib) continue;
            if (!InstallerService.LibAllowed(lib)) continue;
            var artifact = lib["downloads"]?["artifact"] as JsonObject;
            if (artifact == null) continue;
            var path = artifact["path"]?.GetValue<string>() ?? "";
            if (string.IsNullOrEmpty(path)) continue;
            var url = artifact["url"]?.GetValue<string>() ?? "";
            long? size = null;
            try { size = artifact["size"]?.GetValue<long>(); } catch { }
            var dest = Path.Combine(root, "libraries", path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(dest) || new FileInfo(dest).Length == 0 ||
                (size.HasValue && new FileInfo(dest).Length != size.Value))
            {
                libs.Add((lib, path, size, url));
            }
        }
        result.MissingLibs = libs.Count;

        // 资源
        var assetIndex = json["assetIndex"] as JsonObject;
        if (assetIndex != null)
        {
            var indexId = assetIndex["id"]?.GetValue<string>() ?? "legacy";
            var indexPath = Path.Combine(root, "assets", "indexes", $"{indexId}.json");
            if (!File.Exists(indexPath))
            {
                var mirror = InstallerService.BmclApi;
                var official = assetIndex["url"]?.GetValue<string>() ?? "";
                var urls = new List<string?> { official, $"{mirror}/assets/indexes/{indexId}.json" };
                try
                {
                    await Net.DownloadFileAsync(urls, indexPath, token);
                }
                catch
                {
                    result.Message = "资源索引无法下载";
                    return result;
                }
            }

            var index = JsonNode.Parse(await File.ReadAllTextAsync(indexPath, token)) as JsonObject ?? new JsonObject();
            var objects = (index["objects"] as JsonObject)?.ToList() ?? new List<KeyValuePair<string, JsonNode?>>();
            var needRepair = 0;
            foreach (var pair in objects)
            {
                var hash = pair.Value?["hash"]?.GetValue<string>();
                if (string.IsNullOrEmpty(hash)) continue;
                var size = pair.Value?["size"]?.GetValue<long>();
                var dest = Path.Combine(root, "assets", "objects", hash.Substring(0, 2), hash);
                if (!File.Exists(dest)) { needRepair++; continue; }
                if (size.HasValue && new FileInfo(dest).Length != size.Value) needRepair++;
            }
            result.BrokenAssets = needRepair;
        }

        result.Message = result.NeedsRepair
            ? $"发现 {result.MissingJar} 个核心文件、{result.MissingLibs} 个依赖、{result.BrokenAssets} 个资源需要修复"
            : $"版本 {versionId} 完整";
        return result;
    }

    /// <summary>一键修复：重下损坏/缺失的文件</summary>
    public static async Task<int> RepairAsync(string root, string versionId, string source, CancellationToken token,
        Action<string>? onLog = null, Action<double, double>? onProgress = null)
    {
        var dir = VersionService.VersionDir(root, versionId);
        var jsonPath = Path.Combine(dir, $"{versionId}.json");
        if (!File.Exists(jsonPath))
        {
            onLog?.Invoke($"[修复] 未找到 {versionId}.json");
            return 0;
        }
        JsonObject json = JsonNode.Parse(await File.ReadAllTextAsync(jsonPath, token)) as JsonObject ?? new JsonObject();

        var todo = new List<(string Label, List<string?> Urls, string Dest, long? Size)>();

        // Jar
        var jar = json["downloads"]?["client"] as JsonObject;
        if (jar != null)
        {
            var jarUrl = jar["url"]?.GetValue<string>() ?? "";
            long? jarSize = null;
            try { jarSize = jar["size"]?.GetValue<long>(); } catch { }
            var jarPath = Path.Combine(dir, $"{versionId}.jar");
            if (!File.Exists(jarPath) || new FileInfo(jarPath).Length != jarSize)
            {
                var urls = new List<string?> { jarUrl, $"{InstallerService.BmclApi}/version/{versionId}/client" };
                todo.Add(("客户端核心", urls.Where(u => !string.IsNullOrEmpty(u)).ToList(), jarPath, jarSize));
            }
        }

        // Libs
        foreach (var libNode in json["libraries"] as JsonArray ?? new JsonArray())
        {
            if (libNode is not JsonObject lib || !InstallerService.LibAllowed(lib)) continue;
            var artifact = lib["downloads"]?["artifact"] as JsonObject;
            if (artifact == null) continue;
            var path = artifact["path"]?.GetValue<string>() ?? "";
            if (string.IsNullOrEmpty(path)) continue;
            var url = artifact["url"]?.GetValue<string>();
            long? size = null;
            try { size = artifact["size"]?.GetValue<long>(); } catch { }
            var dest = Path.Combine(root, "libraries", path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(dest) || new FileInfo(dest).Length != size)
            {
                var urls = new List<string?> { url, InstallerService.MirrorLibraryUrl(url) };
                todo.Add(($"依赖 {Path.GetFileName(path)}", urls.Where(u => !string.IsNullOrEmpty(u)).ToList(), dest, size));
            }
        }

        // Assets
        var assetIndex = json["assetIndex"] as JsonObject;
        if (assetIndex != null)
        {
            var indexId = assetIndex["id"]?.GetValue<string>() ?? "legacy";
            var indexPath = Path.Combine(root, "assets", "indexes", $"{indexId}.json");
            JsonObject index;
            if (!File.Exists(indexPath))
            {
                await Net.DownloadFileAsync(new[] { assetIndex["url"]?.GetValue<string>(), $"{InstallerService.BmclApi}/assets/indexes/{indexId}.json" },
                    indexPath, token);
            }
            index = JsonNode.Parse(await File.ReadAllTextAsync(indexPath, token)) as JsonObject ?? new JsonObject();
            foreach (var pair in (index["objects"] as JsonObject)?.ToList() ?? new List<KeyValuePair<string, JsonNode?>>())
            {
                var hash = pair.Value?["hash"]?.GetValue<string>();
                if (string.IsNullOrEmpty(hash)) continue;
                long? size = null;
                try { size = pair.Value?["size"]?.GetValue<long>(); } catch { }
                var dest = Path.Combine(root, "assets", "objects", hash.Substring(0, 2), hash);
                if (!File.Exists(dest) || new FileInfo(dest).Length != size)
                {
                    var urls = InstallerService.AssetObjectUrlsPublic(hash, source);
                    todo.Add(($"资源 {hash[..6]}", urls! as List<string?>, dest, size));
                }
            }
        }

        var done = 0;
        onProgress?.Invoke(0, todo.Count);
        foreach (var (label, urls, dest, _) in todo)
        {
            token.ThrowIfCancellationRequested();
            onLog?.Invoke($"[修复] 下载 {label}…");
            try { await Net.DownloadFileAsync(urls, dest, token); }
            catch (Exception err) { onLog?.Invoke($"[修复] {label} 失败：{err.Message}"); }
            done++;
            onProgress?.Invoke(done, todo.Count);
        }
        InstallerService.MarkComplete(root, versionId);
        onLog?.Invoke($"[修复] 完成，共 {done} 个文件");
        return done;
    }
}
