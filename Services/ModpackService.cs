using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace ZCL.Services;

/// <summary>整合包导入（CurseForge / Modrinth zip → 独立版本目录）</summary>
public static class ModpackService
{
    public sealed class ImportResult
    {
        public bool Ok { get; set; }
        public string VersionId { get; set; } = "";
        public string Message { get; set; } = "";
        public int ModsCopied { get; set; }
    }

    /// <summary>整合包导入进度（用于接入下载任务池）</summary>
    public sealed class ImportProgress
    {
        /// <summary>整体阶段：extract / vanilla / files / overrides / loader / done / error</summary>
        public string Phase { get; set; } = "";
        public string Stage { get; set; } = "";
        public double Done { get; set; }
        public double Total { get; set; } = 1;
        /// <summary>解析出来的版本 Id（尽早给 UI 插占位）</summary>
        public string VersionId { get; set; } = "";
    }

    /// <summary>从 zip 解压到临时目录，解析清单，合并到版本目录，生成 version.json</summary>
    public static async Task<ImportResult> ImportAsync(string root, string zipPath,
        CancellationToken token, Action<string>? onLog = null, Action<ImportProgress>? onProgress = null)
    {
        var ext = Path.GetExtension(zipPath).ToLowerInvariant();
        if (ext == ".mrpack")
            return await ImportMrpackAsync(root, zipPath, token, onLog, onProgress);
        if (ext == ".zip")
            return await ImportZipAsync(root, zipPath, token, onLog, onProgress);
        return new ImportResult { Ok = false, Message = $"不支持的文件类型：{ext}" };
    }

    private static async Task<ImportResult> ImportZipAsync(string root, string zipPath,
        CancellationToken token, Action<string>? onLog, Action<ImportProgress>? onProgress)
    {
        var tmp = Path.Combine(AppPaths.CacheDir, "m-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            onProgress?.Invoke(new ImportProgress { Phase = "extract", Stage = "解压中…", Done = 0, Total = 1 });
            ZipFile.ExtractToDirectory(zipPath, tmp);
            onLog?.Invoke("[整合包] 解压完成，读取清单…");
            onProgress?.Invoke(new ImportProgress { Phase = "extract", Stage = "解压完成", Done = 1, Total = 1 });

            var manifest = FindFile(tmp, "manifest.json");
            if (manifest != null) return await BuildFromCurseForgeAsync(root, tmp, manifest, token, onLog, onProgress);
            return BuildGeneric(root, tmp, Path.GetFileNameWithoutExtension(zipPath), onLog, onProgress);
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }
    }

    private static async Task<ImportResult> ImportMrpackAsync(string root, string zipPath,
        CancellationToken token, Action<string>? onLog, Action<ImportProgress>? onProgress)
    {
        var tmp = Path.Combine(AppPaths.CacheDir, "m-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            onProgress?.Invoke(new ImportProgress { Phase = "extract", Stage = "解压中…", Done = 0, Total = 1 });
            ZipFile.ExtractToDirectory(zipPath, tmp);
            onProgress?.Invoke(new ImportProgress { Phase = "extract", Stage = "解压完成", Done = 1, Total = 1 });
            var index = FindFile(tmp, "modrinth.index.json");
            if (index == null) return new ImportResult { Ok = false, Message = "mrpack 内缺少 modrinth.index.json" };
            return await BuildFromModrinthAsync(root, tmp, index, token, onLog, onProgress);
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
        }
    }

    private static ImportResult BuildGeneric(string root, string tmp, string suggestedId, Action<string>? onLog,
        Action<ImportProgress>? onProgress)
    {
        var id = SanitizeId(suggestedId);
        onProgress?.Invoke(new ImportProgress { Phase = "overrides", Stage = "复制文件…", VersionId = id, Done = 0, Total = 1 });
        var versionDir = VersionService.VersionDir(root, id);
        Directory.CreateDirectory(versionDir);
        var modsCopied = 0;

        foreach (var folder in new[] { "mods", "config", "resourcepacks", "shaderpacks", "saves", "options.txt" })
        {
            var src = Path.Combine(tmp, folder);
            if (!Directory.Exists(src) && !File.Exists(src)) continue;
            var dst = Path.Combine(versionDir, folder);
            try
            {
                if (Directory.Exists(src))
                {
                    Directory.CreateDirectory(dst);
                    foreach (var file in Directory.GetFileSystemEntries(src))
                    {
                        var name = Path.GetFileName(file);
                        var target = Path.Combine(dst, name);
                        if (Directory.Exists(file))
                        {
                            if (Directory.Exists(target)) Directory.Delete(target, true);
                            Directory.Move(file, target);
                        }
                        else
                        {
                            if (File.Exists(target)) File.Delete(target);
                            File.Move(file, target);
                        }
                    }
                }
                else
                {
                    File.Copy(src, dst, true);
                }
            }
            catch (Exception err)
            {
                onLog?.Invoke($"[整合包] 复制 {folder} 失败：{err.Message}");
            }
            if (folder == "mods") modsCopied = Directory.GetFiles(dst, "*.jar").Length;
        }

        onLog?.Invoke($"[整合包] 已复制 {modsCopied} 个模组到 {versionDir}");
        onProgress?.Invoke(new ImportProgress { Phase = "done", Stage = "导入完成", VersionId = suggestedId, Done = 1, Total = 1 });
        return new ImportResult { Ok = true, VersionId = suggestedId, ModsCopied = modsCopied };
    }

    private static async Task<ImportResult> BuildFromCurseForgeAsync(string root, string tmp,
        string manifestPath, CancellationToken token, Action<string>? onLog, Action<ImportProgress>? onProgress)
    {
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject;
        if (manifest == null) return new ImportResult { Ok = false, Message = "manifest.json 无法解析" };

        var mcVersion = manifest["minecraft"]?["version"]?.GetValue<string>() ?? "1.20.1";
        var loaderId = manifest["minecraft"]?["modLoaders"]?[0]?["id"]?.GetValue<string>() ?? "";
        var projectName = manifest["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(tmp);
        var files = manifest["files"] as JsonArray ?? new JsonArray();

        var id = SanitizeId($"{mcVersion}-curseforge-{projectName}");

        onLog?.Invoke($"[整合包] {projectName}（MC {mcVersion}，加载器 {loaderId}）");
        onProgress?.Invoke(new ImportProgress { Phase = "start", Stage = $"准备导入 {projectName}…", VersionId = id, Done = 0, Total = 1 });

        var versionDir = VersionService.VersionDir(root, id);
        Directory.CreateDirectory(versionDir);
        var fileIndex = 0;
        onProgress?.Invoke(new ImportProgress { Phase = "files", Stage = $"下载依赖 0/{files.Count}", VersionId = id, Done = 0, Total = Math.Max(1, files.Count) });
        foreach (var fileNode in files)
        {
            token.ThrowIfCancellationRequested();
            if (fileNode is not JsonObject file) continue;
            var fileId = file["fileID"]?.GetValue<string>() ?? "";
            var target = file["path"]?.GetValue<string>() ?? "";
            var fileName = file["fileName"]?.GetValue<string>() ?? "";
            var required = file["required"]?.GetValue<bool>() ?? true;
            if (!required || string.IsNullOrEmpty(target)) continue;

            var url = $"https://edge.forgecdn.net/files/{fileId.Substring(0, Math.Max(4, fileId.Length - 2))}/{fileId}/{fileName}";
            var dest = Path.Combine(versionDir, target.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            try { await Net.DownloadFileAsync(new[] { url }, dest, token); }
            catch (Exception err) { onLog?.Invoke($"[整合包] 跳过 {fileName}：{err.Message}"); }
            fileIndex++;
            onProgress?.Invoke(new ImportProgress { Phase = "files", Stage = $"下载依赖 {fileIndex}/{files.Count}", VersionId = id, Done = fileIndex, Total = Math.Max(1, files.Count) });
        }

        // 复制 overrides 里的文件到版本目录
        var overrides = manifest["overrides"]?.GetValue<string>() ?? "overrides";
        var overrideDir = Path.Combine(tmp, overrides);
        if (Directory.Exists(overrideDir))
        {
            onProgress?.Invoke(new ImportProgress { Phase = "overrides", Stage = "复制 overrides/…", VersionId = id, Done = 0, Total = 1 });
            CopyTree(overrideDir, versionDir);
        }

        /* 拆分 loaderId（如 "forge-47.2.0" → forge / 47.2.0） */
        string cfLoaderKey = "", cfLoaderVer = "";
        if (!string.IsNullOrEmpty(loaderId))
        {
            var dash = loaderId.IndexOf('-');
            if (dash > 0) { cfLoaderKey = loaderId[..dash].ToLowerInvariant(); cfLoaderVer = loaderId[(dash + 1)..]; }
            else cfLoaderKey = loaderId.ToLowerInvariant();
        }
        await GenerateVersionJsonAsync(root, id, mcVersion, cfLoaderKey, cfLoaderVer, "curseforge", token, onLog, onProgress);
        onProgress?.Invoke(new ImportProgress { Phase = "done", Stage = "导入完成", VersionId = id, Done = 1, Total = 1 });
        return new ImportResult { Ok = true, VersionId = id, Message = $"整合包已导入：{id}" };
    }

    private static async Task<ImportResult> BuildFromModrinthAsync(string root, string tmp,
        string indexPath, CancellationToken token, Action<string>? onLog, Action<ImportProgress>? onProgress)
    {
        var index = JsonNode.Parse(File.ReadAllText(indexPath)) as JsonObject;
        if (index == null) return new ImportResult { Ok = false, Message = "modrinth.index.json 无法解析" };

        var game = index["game"]?.GetValue<string>() ?? "";
        if (game != "minecraft") return new ImportResult { Ok = false, Message = "mrpack 不是 Minecraft 整合包" };
        var mcVersion = index["dependencies"]?["minecraft"]?.GetValue<string>() ?? "1.20.1";
        var loader = index["dependencies"]?["fabric-loader"]?.GetValue<string>()
                   ?? index["dependencies"]?["forge"]?.GetValue<string>()
                   ?? index["dependencies"]?["neoforge"]?.GetValue<string>() ?? "";
        var loaderKey = index["dependencies"]?["fabric-loader"] != null ? "fabric"
                        : index["dependencies"]?["forge"] != null ? "forge"
                        : index["dependencies"]?["neoforge"] != null ? "neoforge" : "";
        var files = index["files"] as JsonArray ?? new JsonArray();
        var name = index["name"]?.GetValue<string>() ?? "modpack";

        var id = SanitizeId($"{mcVersion}-modrinth-{name}");
        onLog?.Invoke($"[整合包] {name}（MC {mcVersion}，加载器 {loaderKey} {loader}）");
        onProgress?.Invoke(new ImportProgress { Phase = "start", Stage = $"准备导入 {name}…", VersionId = id, Done = 0, Total = 1 });

        var versionDir = VersionService.VersionDir(root, id);
        Directory.CreateDirectory(versionDir);

        var fileIndex = 0;
        onProgress?.Invoke(new ImportProgress { Phase = "files", Stage = $"下载依赖 0/{files.Count}", VersionId = id, Done = 0, Total = Math.Max(1, files.Count) });
        foreach (var fileNode in files)
        {
            token.ThrowIfCancellationRequested();
            if (fileNode is not JsonObject file) continue;
            var target = file["path"]?.GetValue<string>() ?? "";
            var urls = file["downloads"] as JsonArray ?? new JsonArray();
            if (string.IsNullOrEmpty(target) || urls.Count == 0) continue;

            var dest = Path.Combine(versionDir, target.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var downloadUrls = urls.Select(u => u?.GetValue<string>() ?? "").Where(u => !string.IsNullOrEmpty(u)).ToList();
            try { await Net.DownloadFileAsync(downloadUrls, dest, token); }
            catch (Exception err) { onLog?.Invoke($"[整合包] 跳过 {Path.GetFileName(target)}：{err.Message}"); }
            fileIndex++;
            onProgress?.Invoke(new ImportProgress { Phase = "files", Stage = $"下载依赖 {fileIndex}/{files.Count}", VersionId = id, Done = fileIndex, Total = Math.Max(1, files.Count) });
        }

        /* -------- 复制 overrides/ 目录 -------- */
        var overridesDir = Path.Combine(tmp, "overrides");
        if (Directory.Exists(overridesDir))
        {
            onProgress?.Invoke(new ImportProgress { Phase = "overrides", Stage = "复制 overrides/…", VersionId = id, Done = 0, Total = 1 });
            CopyTree(overridesDir, versionDir);
        }
        var clientOverrides = Path.Combine(tmp, "client-overrides");
        if (Directory.Exists(clientOverrides))
        {
            onProgress?.Invoke(new ImportProgress { Phase = "overrides", Stage = "复制 client-overrides/…", VersionId = id, Done = 0, Total = 1 });
            CopyTree(clientOverrides, versionDir);
        }

        /* -------- 生成 version.json -------- */
        await GenerateVersionJsonAsync(root, id, mcVersion, loaderKey, loader, source: "modrinth", token, onLog, onProgress);
        onProgress?.Invoke(new ImportProgress { Phase = "done", Stage = "导入完成", VersionId = id, Done = 1, Total = 1 });
        return new ImportResult { Ok = true, VersionId = id, Message = $"整合包已导入：{id}" };
    }

    /// <summary>生成可启动的 version.json：Fabric 从 meta.fabricmc.net 拉完整 profile；Forge/NeoForge 写最小结构 + loader 字段</summary>
    private static async Task GenerateVersionJsonAsync(string root, string id, string mcVersion,
        string loaderKey, string loaderVersion, string source, CancellationToken token, Action<string>? onLog,
        Action<ImportProgress>? onProgress)
    {
        var dir = VersionService.VersionDir(root, id);
        Directory.CreateDirectory(dir);

        /* -------- 先确保 inheritsFrom 对应的原版版本已下载 -------- */
        var vanillaJarPath = Path.Combine(root, "versions", mcVersion, $"{mcVersion}.jar");
        if (!File.Exists(vanillaJarPath))
        {
            onProgress?.Invoke(new ImportProgress { Phase = "vanilla", Stage = $"下载原版 Minecraft {mcVersion}…", VersionId = id, Done = 0, Total = 1 });
            try
            {
                await App.Installer.InstallAsync(root, mcVersion, null, App.Settings.downloadSource, token,
                    p => onProgress?.Invoke(new ImportProgress
                    {
                        Phase = "vanilla",
                        Stage = $"原版 {mcVersion}：{p.Label}",
                        VersionId = id,
                        Done = p.Done,
                        Total = p.Total,
                    }));
            }
            catch (Exception err)
            {
                onLog?.Invoke($"[整合包] 下载原版 {mcVersion} 失败：{err.Message}");
                throw;
            }
        }

        if (loaderKey == "fabric" && !string.IsNullOrEmpty(loaderVersion))
        {
            try
            {
                onProgress?.Invoke(new ImportProgress { Phase = "loader", Stage = $"获取 Fabric {loaderVersion} 配置…", VersionId = id, Done = 0, Total = 1 });
                var url = $"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(mcVersion)}/" +
                          $"{Uri.EscapeDataString(loaderVersion)}/profile/json";
                var profile = await Net.GetJsonAsync(url, 30000, token) as JsonObject;
                if (profile != null)
                {
                    profile["id"] = id;
                    File.WriteAllText(Path.Combine(dir, $"{id}.json"),
                        profile.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

                    var libs = profile["libraries"] as JsonArray ?? new JsonArray();
                    var done = 0;
                    onProgress?.Invoke(new ImportProgress { Phase = "loader", Stage = $"下载 Fabric 依赖 0/{libs.Count}", VersionId = id, Done = 0, Total = Math.Max(1, libs.Count) });
                    foreach (var libNode in libs)
                    {
                        token.ThrowIfCancellationRequested();
                        if (libNode is not JsonObject lib) continue;
                        var name = lib["name"]?.GetValue<string>() ?? "";
                        var libUrl = lib["url"]?.GetValue<string>();
                        var parts = name.Split(':');
                        if (parts.Length < 3 || string.IsNullOrEmpty(libUrl)) continue;
                        var relative = $"{parts[0].Replace('.', '/')}/{parts[1]}/{parts[2]}/{parts[1]}-{parts[2]}.jar";
                        var dest = Path.Combine(root, "libraries", relative.Replace('/', Path.DirectorySeparatorChar));
                        if (!File.Exists(dest))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                            var baseUrl = libUrl!.EndsWith('/') ? libUrl : libUrl + "/";
                            try { await Net.DownloadFileAsync(new[] { baseUrl + relative }, dest, token); }
                            catch (Exception err) { onLog?.Invoke($"[整合包] Fabric 库下载失败 {name}：{err.Message}"); }
                        }
                        done++;
                        onProgress?.Invoke(new ImportProgress { Phase = "loader", Stage = $"下载 Fabric 依赖 {done}/{libs.Count}", VersionId = id, Done = done, Total = Math.Max(1, libs.Count) });
                    }

                    var vanillaJar = Path.Combine(root, "versions", mcVersion, $"{mcVersion}.jar");
                    var jarPath = Path.Combine(dir, $"{id}.jar");
                    if (!File.Exists(jarPath) && File.Exists(vanillaJar)) File.Copy(vanillaJar, jarPath, true);
                    return;
                }
            }
            catch (Exception err)
            {
                onLog?.Invoke($"[整合包] 获取 Fabric 配置失败：{err.Message}，回退到最小结构");
            }
        }

        /* Forge / NeoForge / 无加载器：写最小 version.json + loader 字段 + libraries 条目 */
        var json = new JsonObject
        {
            ["id"] = id,
            ["type"] = "custom",
            ["inheritsFrom"] = mcVersion,
            ["time"] = DateTimeOffset.Now.ToString("O"),
            ["releaseTime"] = DateTimeOffset.Now.ToString("O"),
            ["source"] = source,
        };
        if (!string.IsNullOrEmpty(loaderKey))
        {
            json["loader"] = loaderKey;
            json["loaderVersion"] = loaderVersion;
            /* 在 libraries 里加一个占位条目，让 VersionService.DetectLoader 能识别 */
            var libName = loaderKey switch
            {
                "forge" => $"net.minecraftforge:forge:{mcVersion}-{loaderVersion}",
                "neoforge" => $"net.neoforged:neoforge:{loaderVersion}",
                _ => $"net.fabricmc:fabric-loader:{loaderVersion}",
            };
            json["libraries"] = new JsonArray
            {
                new JsonObject { ["name"] = libName }
            };
        }
        File.WriteAllText(Path.Combine(dir, $"{id}.json"),
            json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private static string? FindFile(string root, string name)
    {
        foreach (var f in Directory.EnumerateFiles(root, name, SearchOption.AllDirectories)) return f;
        return null;
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            var dest = Path.Combine(to, Path.GetFileName(file));
            try { File.Copy(file, dest, true); } catch { }
        }
        foreach (var dir in Directory.GetDirectories(from))
        {
            var dest = Path.Combine(to, Path.GetFileName(dir));
            try { CopyTree(dir, dest); } catch { }
        }
    }

    private static string SanitizeId(string id)
    {
        var chars = id.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '-').ToArray();
        var result = new string(chars).Trim('-').Trim('_');
        if (result.Length == 0) result = "modpack";
        // Windows MAX_PATH 260，版本目录嵌套后要留空间，这里截断到 60 字符
        const int MaxLen = 60;
        if (result.Length <= MaxLen) return result;
        // 前 45 字符 + 12 字符哈希后缀（保证唯一）
        var hash = System.BitConverter.ToString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(result)))
            .Replace("-", "")[..12].ToLowerInvariant();
        return result[..45] + "-" + hash;
    }
}
