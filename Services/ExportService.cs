using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace ZCL.Services;

/// <summary>版本导出/导入：离线导出（完整 zip，解压即玩）+ 最小导出（清单 + 用户文件，导入时自动补下载）</summary>
public static class ExportService
{
    public enum ExportMode { Offline, Minimal }

    public sealed class ExportProgress
    {
        public string Stage { get; set; } = "";
        public long Done { get; set; }
        public long Total { get; set; }
        public int FileIndex { get; set; }
        public int FileCount { get; set; }
        public double Percent => Total > 0 ? Done * 100.0 / Total : 0;
    }

    public sealed class ImportResult
    {
        public bool Ok { get; set; }
        public string VersionId { get; set; } = "";
        public string Message { get; set; } = "";
        public bool NeedsDownload { get; set; }
        public int FilesToDownload { get; set; }
    }

    /// <summary>
    /// 离线导出：打包 versions/id + 依赖 libraries + assets，解压即玩
    /// 最小导出：只打包版本目录 + 清单 json + mods/config，导入时自动下载缺失文件
    /// </summary>
    public static Task ExportAsync(string root, string versionId, string outZip, ExportMode mode,
        CancellationToken token, Action<ExportProgress>? onProgress = null)
    {
        return Task.Run(() =>
        {
            var versionDir = Path.Combine(root, "versions", versionId);
            if (!Directory.Exists(versionDir)) throw new Exception($"版本目录不存在：{versionDir}");
            var versionJsonPath = Path.Combine(versionDir, $"{versionId}.json");
            if (!File.Exists(versionJsonPath)) throw new Exception($"缺少 {versionId}.json");

            JsonObject versionJson;
            try { versionJson = JsonNode.Parse(File.ReadAllText(versionJsonPath)) as JsonObject ?? new JsonObject(); }
            catch { throw new Exception("版本 json 已损坏"); }

        // 准备临时目录（短名，避免 Windows MAX_PATH）
        var tmp = Path.Combine(AppPaths.CacheDir, "x-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            onProgress?.Invoke(new ExportProgress { Stage = "整理版本目录…" });

            /* -------- zip 根目录（exe / manifest / settings.json） -------- */
            var rootExe = LocateLauncherExe();
            if (!string.IsNullOrEmpty(rootExe) && File.Exists(rootExe))
            {
                var destExe = Path.Combine(tmp, "ZCL.exe");
                File.Copy(rootExe, destExe, true);
                onProgress?.Invoke(new ExportProgress { Stage = "已打包启动器 ZCL.exe" });
            }

            // 便携 settings.json（仅离线导出生成，最小导出不生成，让用户自己带）
            if (mode == ExportMode.Offline)
            {
                try
                {
                    var portableSettings = JsonNode.Parse(File.ReadAllText(AppPaths.SettingsFile)) as JsonObject;
                    if (portableSettings != null)
                    {
                        portableSettings["gameDir"] = "";
                        portableSettings["javaPath"] = "";
                        portableSettings["portable"] = true;
                        File.WriteAllText(Path.Combine(tmp, "settings.json"),
                            portableSettings.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    }
                }
                catch { }
            }

            /* -------- 游戏数据放到 .minecraft/ 子目录 -------- */
            var mcRoot = Path.Combine(tmp, ".minecraft");
            Directory.CreateDirectory(mcRoot);

            /* versions/<id> */
            var targetVersionDir = Path.Combine(mcRoot, "versions", versionId);
            Directory.CreateDirectory(targetVersionDir);
            CopyDirectory(versionDir, targetVersionDir);
            var marker = Path.Combine(targetVersionDir, ".zcl-installed");
            if (File.Exists(marker)) File.Delete(marker);

            // === 递归收集所有 inheritsFrom 链（Fabric/Forge/NeoForge 都依赖原版） ===
            var inheritedIds = new List<string>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { versionId };
            var cursor = versionJson["inheritsFrom"]?.GetValue<string>();
            while (!string.IsNullOrEmpty(cursor) && visited.Add(cursor))
            {
                inheritedIds.Add(cursor);
                var parentJsonPath = Path.Combine(root, "versions", cursor, $"{cursor}.json");
                if (File.Exists(parentJsonPath))
                {
                    try
                    {
                        var parentJson = JsonNode.Parse(File.ReadAllText(parentJsonPath)) as JsonObject;
                        cursor = parentJson?["inheritsFrom"]?.GetValue<string>();
                    }
                    catch { cursor = null; }
                }
                else cursor = null;
            }
            // 把继承链的版本目录也一起打进离线包（含 jar + json + 可能的 loader 配置）
            int inheritIndex = 0;
            foreach (var inheritedId in inheritedIds)
            {
                inheritIndex++;
                onProgress?.Invoke(new ExportProgress { Stage = $"复制继承版本 {inheritIndex}/{inheritedIds.Count}：{inheritedId}", Done = inheritIndex, Total = inheritedIds.Count + 1 });
                var inheritedDst = Path.Combine(mcRoot, "versions", inheritedId);
                Directory.CreateDirectory(inheritedDst);
                var inheritedSrc = Path.Combine(root, "versions", inheritedId);
                if (Directory.Exists(inheritedSrc))
                {
                    CopyDirectory(inheritedSrc, inheritedDst);
                    var inheritedMarker = Path.Combine(inheritedDst, ".zcl-installed");
                    if (File.Exists(inheritedMarker)) File.Delete(inheritedMarker);
                }
                else
                {
                    // 继承版本目录不存在 → 从 BMCLAPI 拉原版 json，再下原版 jar（保证真离线）
                    try
                    {
                        onProgress?.Invoke(new ExportProgress { Stage = $"下载继承版本 {inheritedId} 清单…" });
                        var versionJsonUrl = $"https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json";
                        string versionContent = "";
                        try { versionContent = Net.Client.GetStringAsync(versionJsonUrl).GetAwaiter().GetResult(); }
                        catch { }
                        string inheritedJarUrl = "";
                        if (!string.IsNullOrEmpty(versionContent))
                        {
                            var bmclManifest = JsonNode.Parse(versionContent);
                            if (bmclManifest is JsonObject mf)
                            {
                                var versions = mf["versions"] as JsonArray;
                                foreach (var vNode in versions ?? new JsonArray())
                                {
                                    if (vNode is JsonObject v && v["id"]?.GetValue<string>() == inheritedId)
                                    {
                                        var infoUrl = v["url"]?.GetValue<string>();
                                        if (!string.IsNullOrEmpty(infoUrl))
                                        {
                                            string infoContent = "";
                                            try { infoContent = Net.Client.GetStringAsync(infoUrl).GetAwaiter().GetResult(); }
                                            catch { }
                                            if (!string.IsNullOrEmpty(infoContent))
                                            {
                                                File.WriteAllText(Path.Combine(inheritedDst, $"{inheritedId}.json"), infoContent);
                                                var infoJson = JsonNode.Parse(infoContent) as JsonObject;
                                                inheritedJarUrl = infoJson?["downloads"]?["client"]?["url"]?.GetValue<string>() ?? "";
                                            }
                                        }
                                        break;
                                    }
                                }
                            }
                        }
                        if (!string.IsNullOrEmpty(inheritedJarUrl))
                        {
                            onProgress?.Invoke(new ExportProgress { Stage = $"下载继承版本 {inheritedId} 核心 jar…" });
                            var jarBytes = Net.Client.GetByteArrayAsync(inheritedJarUrl).GetAwaiter().GetResult();
                            File.WriteAllBytes(Path.Combine(inheritedDst, $"{inheritedId}.jar"), jarBytes);
                        }
                    }
                    catch { /* 失败就跳过，完整性校验会补 */ }
                }
                token.ThrowIfCancellationRequested();
            }

            if (mode == ExportMode.Minimal)
            {
                // 删 jar
                foreach (var jarFile in Directory.GetFiles(targetVersionDir, "*.jar", SearchOption.TopDirectoryOnly))
                    try { File.Delete(jarFile); } catch { }
                // 删 natives
                var nativesDir = Path.Combine(targetVersionDir, "natives");
                if (Directory.Exists(nativesDir)) try { Directory.Delete(nativesDir, true); } catch { }
            }

            /* ============================================================
               manifest 数据：纯 C# 对象构建，彻底绕开 JsonNode parent 管理
               ============================================================ */
            object? clientJarObj = null;
            var libEntries = new List<object>();
            object? assetsObj = null;       // 离线=List，最小=对象
            var assetIndexRefs = new List<object>(); // 离线专用，最小保持空

            if (mode == ExportMode.Offline)
            {
                /* -------- 离线导出：把 jar + libraries + assets 全部拷进 .minecraft/ -------- */

                // 收集"主 json + inheritsFrom 链上所有 json"的合并视图
                var allJsons = new List<(string id, JsonObject json)> { (versionId, versionJson) };
                var visitedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { versionId };
                var inheritedCursor = versionJson["inheritsFrom"]?.GetValue<string>();
                while (!string.IsNullOrEmpty(inheritedCursor) && visitedIds.Add(inheritedCursor))
                {
                    var parentJsonPath = Path.Combine(root, "versions", inheritedCursor, $"{inheritedCursor}.json");
                    if (File.Exists(parentJsonPath))
                    {
                        try
                        {
                            var parentJson = JsonNode.Parse(File.ReadAllText(parentJsonPath)) as JsonObject;
                            allJsons.Add((inheritedCursor, parentJson!));
                            inheritedCursor = parentJson!["inheritsFrom"]?.GetValue<string>();
                            continue;
                        }
                        catch { }
                    }
                    inheritedCursor = null;
                }

                /* client jar */
                JsonObject? jar = null;
                foreach (var (_, j) in allJsons)
                {
                    jar = j["downloads"]?["client"] as JsonObject;
                    if (jar != null) break;
                }
                if (jar != null)
                {
                    long? jarSize = null;
                    try { jarSize = jar["size"]?.GetValue<long>(); } catch { }
                    clientJarObj = new { url = jar["url"]?.GetValue<string>(), size = jarSize };
                }

                /* libraries */
                var totalBytes = 0L;
                var seenPaths = new HashSet<string>();
                var totalLibCount = allJsons.Sum(a => (a.json["libraries"] as JsonArray)?.Count ?? 0);
                var libIndex = 0;
                foreach (var (_, j) in allJsons)
                {
                    var libs = j["libraries"] as JsonArray ?? new JsonArray();
                    foreach (var libNode in libs)
                    {
                        if (libNode is not JsonObject lib) continue;
                        if (!InstallerService.LibAllowed(lib)) continue;

                        // 同时支持两种条目格式：
                        // 1) 原版 Minecraft profile： downloads.artifact.path / url / size
                        // 2) Fabric profile：         name + url，无 downloads.artifact
                        string path;
                        string libUrl;
                        long? lsize = null;
                        var artifact = lib["downloads"]?["artifact"] as JsonObject;
                        if (artifact != null)
                        {
                            path = artifact["path"]?.GetValue<string>() ?? "";
                            libUrl = artifact["url"]?.GetValue<string>() ?? lib["url"]?.GetValue<string>() ?? "";
                            try { lsize = artifact["size"]?.GetValue<long>(); } catch { }
                        }
                        else
                        {
                            // Fabric / Forge profile 格式：自己拼 path
                            var name = lib["name"]?.GetValue<string>() ?? "";
                            if (string.IsNullOrEmpty(name)) continue;
                            var parts = name.Split(':');
                            if (parts.Length < 3) continue;
                            path = $"{parts[0].Replace('.', '/')}/{parts[1]}/{parts[2]}/{parts[1]}-{parts[2]}.jar";
                            libUrl = lib["url"]?.GetValue<string>() ?? "";
                            // 有些 Fabric profile 的 url 是仓库地址，不带文件名
                            if (!string.IsNullOrEmpty(libUrl) && !libUrl.EndsWith('/')) libUrl += "/";
                        }
                        if (string.IsNullOrEmpty(path) || !seenPaths.Add(path)) continue;
                        var src = Path.Combine(root, "libraries", path.Replace('/', Path.DirectorySeparatorChar));
                        if (!File.Exists(src)) continue;
                        var dest = Path.Combine(mcRoot, "libraries", path.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        File.Copy(src, dest, true);
                        totalBytes += lsize ?? new FileInfo(src).Length;
                        libEntries.Add(new { path, url = libUrl, size = lsize });
                        libIndex++;
                        if (libIndex % 100 == 0)
                            onProgress?.Invoke(new ExportProgress { Stage = $"复制依赖库 {libIndex}/{totalLibCount}", Done = libIndex, Total = totalLibCount });
                        token.ThrowIfCancellationRequested();
                    }
                }

                /* assets */
                var seenAssetIndex = new HashSet<string>();
                var assetIndexEntries = new List<object>();
                long totalObjCount = 0;
                long copiedObjCount = 0;
                foreach (var (_, j) in allJsons)
                {
                    var ai = j["assetIndex"] as JsonObject;
                    if (ai == null) continue;
                    var idxId = ai["id"]?.GetValue<string>() ?? "legacy";
                    if (!seenAssetIndex.Add(idxId)) continue;
                    var indexPath = Path.Combine(root, "assets", "indexes", $"{idxId}.json");
                    string indexContent;
                    if (File.Exists(indexPath)) indexContent = File.ReadAllText(indexPath);
                    else
                    {
                        var idxUrl = ai["url"]?.GetValue<string>();
                        if (string.IsNullOrEmpty(idxUrl)) continue;
                        try { indexContent = Net.Client.GetStringAsync(idxUrl).GetAwaiter().GetResult(); }
                        catch { indexContent = ""; }
                    }
                    if (string.IsNullOrEmpty(indexContent)) continue;

                    var targetIndexPath = Path.Combine(mcRoot, "assets", "indexes", $"{idxId}.json");
                    Directory.CreateDirectory(Path.GetDirectoryName(targetIndexPath)!);
                    File.WriteAllText(targetIndexPath, indexContent);

                    var indexNode = JsonNode.Parse(indexContent) as JsonObject;
                    var objects = (indexNode?["objects"] as JsonObject)?.ToList() ?? new List<KeyValuePair<string, JsonNode?>>();
                    totalObjCount += objects.Count;

                    var objEntries = new List<object>();
                    foreach (var pair in objects)
                    {
                        var hash = pair.Value?["hash"]?.GetValue<string>();
                        if (string.IsNullOrEmpty(hash)) continue;
                        var size = pair.Value?["size"]?.GetValue<long>();
                        var objSrc = Path.Combine(root, "assets", "objects", hash.Substring(0, 2), hash);
                        if (!File.Exists(objSrc))
                        {
                            var cdnUrl = $"https://resources.download.minecraft.net/{hash.Substring(0, 2)}/{hash}";
                            try
                            {
                                var objBytes = Net.Client.GetByteArrayAsync(cdnUrl).GetAwaiter().GetResult();
                                Directory.CreateDirectory(Path.GetDirectoryName(objSrc)!);
                                File.WriteAllBytes(objSrc, objBytes);
                            }
                            catch { continue; }
                        }
                        var objDest = Path.Combine(mcRoot, "assets", "objects", hash.Substring(0, 2), hash);
                        Directory.CreateDirectory(Path.GetDirectoryName(objDest)!);
                        File.Copy(objSrc, objDest, true);
                        // 纯匿名对象，不碰 JsonNode
                        objEntries.Add(new { hash, size });
                        copiedObjCount++;
                        if (copiedObjCount % 500 == 0)
                            onProgress?.Invoke(new ExportProgress { Stage = $"复制资源对象 {copiedObjCount}/{totalObjCount}", Done = copiedObjCount, Total = totalObjCount });
                        totalBytes += size ?? new FileInfo(objSrc).Length;
                        token.ThrowIfCancellationRequested();
                    }
                    assetIndexEntries.Add(new { indexId = idxId, objects = objEntries });
                    assetIndexRefs.Add(new { id = idxId, url = ai["url"]?.GetValue<string>() });
                }
                assetsObj = assetIndexEntries;

                onProgress?.Invoke(new ExportProgress { Stage = "准备压缩", Done = totalBytes, Total = totalBytes });
            }
            else
            {
                /* -------- 最小导出：只存清单 + 用户文件 -------- */
                var libs = versionJson["libraries"] as JsonArray ?? new JsonArray();
                foreach (var libNode in libs)
                {
                    if (libNode is not JsonObject lib) continue;
                    if (!InstallerService.LibAllowed(lib)) continue;

                    string path;
                    string url;
                    long? lsize = null;
                    var artifact = lib["downloads"]?["artifact"] as JsonObject;
                    if (artifact != null)
                    {
                        path = artifact["path"]?.GetValue<string>() ?? "";
                        url = artifact["url"]?.GetValue<string>() ?? lib["url"]?.GetValue<string>() ?? "";
                        try { lsize = artifact["size"]?.GetValue<long>(); } catch { }
                    }
                    else
                    {
                        var name = lib["name"]?.GetValue<string>() ?? "";
                        if (string.IsNullOrEmpty(name)) continue;
                        var parts = name.Split(':');
                        if (parts.Length < 3) continue;
                        path = $"{parts[0].Replace('.', '/')}/{parts[1]}/{parts[2]}/{parts[1]}-{parts[2]}.jar";
                        url = lib["url"]?.GetValue<string>() ?? "";
                        if (!string.IsNullOrEmpty(url) && !url.EndsWith('/')) url += "/";
                        // 完整 URL = 仓库 + relative path
                        if (!string.IsNullOrEmpty(url)) url += path;
                    }
                    if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(url)) continue;
                    libEntries.Add(new { path, url, size = lsize });
                }

                // assets 清单
                var assetIndex = versionJson["assetIndex"] as JsonObject;
                if (assetIndex != null)
                {
                    var indexId = assetIndex["id"]?.GetValue<string>() ?? "legacy";
                    var indexPath = Path.Combine(root, "assets", "indexes", $"{indexId}.json");
                    string indexContent = "";
                    if (File.Exists(indexPath)) indexContent = File.ReadAllText(indexPath);
                    else
                    {
                        var mirrorUrl = assetIndex["url"]?.GetValue<string>();
                        if (!string.IsNullOrEmpty(mirrorUrl))
                            try { indexContent = Net.Client.GetStringAsync(mirrorUrl).GetAwaiter().GetResult(); } catch { }
                    }
                    assetsObj = new
                    {
                        indexId,
                        indexContent,
                        indexUrl = assetIndex["url"]?.GetValue<string>(),
                    };
                }

                // client jar
                var jar = versionJson["downloads"]?["client"] as JsonObject;
                if (jar != null)
                {
                    clientJarObj = new
                    {
                        url = jar["url"]?.GetValue<string>(),
                        size = jar["size"]?.GetValue<long>(),
                    };
                }

                // 删 .zcl-installed
                var minimalMarker = Path.Combine(targetVersionDir, ".zcl-installed");
                if (File.Exists(minimalMarker)) File.Delete(minimalMarker);

                onProgress?.Invoke(new ExportProgress { Stage = "准备压缩最小导出清单" });
            }

            /* -------- 写 manifest.json（纯 C# 对象 → JsonSerializer） -------- */
            var manifestObj = new
            {
                zclExport = new
                {
                    version = "1",
                    mode = mode == ExportMode.Offline ? "offline" : "minimal",
                    exportedAt = DateTimeOffset.Now.ToString("O"),
                    versionId,
                    rootDir = ".minecraft",
                },
                clientJar = clientJarObj,
                libraries = libEntries,
                assets = assetsObj,
                _assetIndexesReferenced = assetIndexRefs,
            };
            var jsonOpts = new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            };
            File.WriteAllText(Path.Combine(tmp, "manifest.json"),
                System.Text.Json.JsonSerializer.Serialize(manifestObj, jsonOpts));

            /* -------- 压缩 zip -------- */
            onProgress?.Invoke(new ExportProgress { Stage = "压缩 zip…" });
            token.ThrowIfCancellationRequested();
            if (File.Exists(outZip)) File.Delete(outZip);
            ZipFile.CreateFromDirectory(tmp, outZip, CompressionLevel.Optimal, includeBaseDirectory: false);
            onProgress?.Invoke(new ExportProgress { Stage = "完成" });
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }
        });
    }

    /// <summary>导入 zip：离线模式直接解压；最小模式解压后触发完整性校验 + 自动补下载</summary>
    public static async Task<ImportResult> ImportAsync(string root, string zipPath,
        CancellationToken token, Action<ExportProgress>? onProgress = null)
    {
        var tmp = Path.Combine(AppPaths.CacheDir, "i-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            onProgress?.Invoke(new ExportProgress { Stage = "解压导入包…" });
            await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, tmp));

            var manifestPath = Path.Combine(tmp, "manifest.json");
            if (!File.Exists(manifestPath))
                return new ImportResult { Ok = false, Message = "缺少 manifest.json，不是有效的 ZCL 导出包" };

            var manifest = JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject;
            var exportInfo = manifest?["zclExport"] as JsonObject;
            if (exportInfo == null)
                return new ImportResult { Ok = false, Message = "manifest.json 格式不正确" };

            var modeStr = exportInfo["mode"]?.GetValue<string>() ?? "offline";
            var versionId = exportInfo["versionId"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(zipPath);
            var rootDir = exportInfo["rootDir"]?.GetValue<string>() ?? ""; // 新结构是 ".minecraft"，旧结构空 = 根直接就是游戏数据
            var mcPrefix = string.IsNullOrEmpty(rootDir) ? "" : rootDir;
            var mode = modeStr == "minimal" ? ExportMode.Minimal : ExportMode.Offline;

            /* versions */
            var srcVersionDir = Path.Combine(tmp, mcPrefix, "versions", versionId);
            var dstVersionDir = Path.Combine(root, "versions", versionId);
            if (!Directory.Exists(srcVersionDir))
                return new ImportResult { Ok = false, Message = $"缺少 versions/{versionId}" };

            Directory.CreateDirectory(Path.GetDirectoryName(dstVersionDir)!);
            MergeDirectory(srcVersionDir, dstVersionDir);

            if (mode == ExportMode.Offline)
            {
                /* libraries / assets 在 mcPrefix 下 */
                var libDir = Path.Combine(tmp, mcPrefix, "libraries");
                if (Directory.Exists(libDir)) MergeDirectory(libDir, Path.Combine(root, "libraries"));
                var assetsDir = Path.Combine(tmp, mcPrefix, "assets");
                if (Directory.Exists(assetsDir)) MergeDirectory(assetsDir, Path.Combine(root, "assets"));

                InstallerService.MarkComplete(root, versionId);
                return new ImportResult { Ok = true, VersionId = versionId, Message = "离线包已导入" };
            }
            else
            {
                onProgress?.Invoke(new ExportProgress { Stage = "正在补下载依赖（最小导出模式）…" });
                var needed = await CalcNeededAsync(root, versionId, manifest, token);
                var result = new ImportResult
                {
                    Ok = true, VersionId = versionId,
                    Message = needed == 0 ? "已是完整版本" : $"需要补下载 {needed} 个文件",
                    NeedsDownload = needed > 0, FilesToDownload = needed,
                };
                if (needed > 0)
                {
                    var done = await IntegrityService.RepairAsync(root, versionId, "official", token,
                        onLog: line => onProgress?.Invoke(new ExportProgress { Stage = line }),
                        onProgress: (d, t) => onProgress?.Invoke(new ExportProgress { Stage = $"补下载 {d}/{t}", Done = (long)d, Total = (long)t }));
                    result.Message = $"导入完成，已补下载 {done} 个文件";
                }
                InstallerService.MarkComplete(root, versionId);
                return result;
            }
        }
        catch (Exception err)
        {
            return new ImportResult { Ok = false, Message = $"导入失败：{err.Message}" };
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }
    }

    private static async Task<int> CalcNeededAsync(string root, string versionId, JsonObject manifest, CancellationToken token)
    {
        var versionDir = Path.Combine(root, "versions", versionId);
        var jarPath = Path.Combine(versionDir, $"{versionId}.jar");
        int needed = 0;
        if (!File.Exists(jarPath)) needed++;

        // libraries
        if (manifest["libraries"] is JsonArray libs)
        {
            foreach (var l in libs)
            {
                var path = l?["path"]?.GetValue<string>();
                if (string.IsNullOrEmpty(path)) continue;
                var dest = Path.Combine(root, "libraries", path.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(dest)) needed++;
            }
        }
        // assets（最小导出带了 indexContent 就让 IntegrityService 自己比对）
        return needed;
    }

    /* -------- helpers -------- */

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
        }
        foreach (var dir in Directory.GetDirectories(from))
        {
            CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }

    /// <summary>返回当前正在运行的 ZCL.exe 路径（导出时打包进导出包）</summary>
    private static string? LocateLauncherExe()
    {
        return System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
    }

    private static void MergeDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            var dest = Path.Combine(to, Path.GetFileName(file));
            if (!File.Exists(dest)) File.Copy(file, dest);
        }
        foreach (var dir in Directory.GetDirectories(from))
        {
            MergeDirectory(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }
}
