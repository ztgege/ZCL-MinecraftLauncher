using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZCL.Services;

public sealed class LoaderVersion
{
    public string Version { get; set; } = "";
    public bool Recommended { get; set; }
    public bool Latest { get; set; }
    public bool? Stable { get; set; }
}

/// <summary>Forge / Fabric 加载器安装</summary>
public class LoaderService
{
    private const string ForgeMaven = "https://maven.minecraftforge.net/net/minecraftforge/forge";
    private const string ForgeMavenMirror = "https://bmclapi2.bangbang93.com/maven/net/minecraftforge/forge";
    private const string ForgePromos = "https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json";
    private const string FabricMeta = "https://meta.fabricmc.net/v2/versions/loader";

    private static int CompareVersionsDesc(string a, string b)
    {
        var pa = a.Split('.', '-').Select(n => int.TryParse(n, out var v) ? v : 0).ToArray();
        var pb = b.Split('.', '-').Select(n => int.TryParse(n, out var v) ? v : 0).ToArray();
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var diff = (i < pb.Length ? pb[i] : 0) - (i < pa.Length ? pa[i] : 0);
            if (diff != 0) return diff;
        }
        return 0;
    }

    private static string? MavenRelative(string name)
    {
        var clean = (name ?? "").Split('@')[0];
        var parts = clean.Split(':');
        if (parts.Length < 3 || parts.Any(string.IsNullOrEmpty)) return null;
        var file = $"{parts[1]}-{parts[2]}{(parts.Length > 3 ? "-" + parts[3] : "")}.jar";
        return $"{parts[0].Replace('.', '/')}/{parts[1]}/{parts[2]}/{file}";
    }

    public async Task<List<LoaderVersion>> ListForgeAsync(string mc)
    {
        var promotions = new Dictionary<string, string>();
        try
        {
            var promo = await Net.GetJsonAsync(ForgePromos, 15000);
            var source = (promo["promos"] ?? promo["promotions"]) as JsonObject;
            if (source != null)
            {
                foreach (var pair in source)
                {
                    promotions[pair.Key] = pair.Value?.GetValue<string>() ?? "";
                }
            }
        }
        catch
        {
            // 无网络促销信息时仅返回版本列表
        }

        var xml = await Net.GetTextAsync($"{ForgeMaven}/maven-metadata.xml", 25000);
        var versions = new SortedSet<string>(Comparer<string>.Create((a, b) => CompareVersionsDesc(a, b)));
        foreach (Match match in Regex.Matches(xml, "<version>([^<]+)</version>"))
        {
            var full = match.Groups[1].Value;
            if (!full.StartsWith($"{mc}-")) continue;
            var rest = full.Substring(mc.Length + 1);
            if (!Regex.IsMatch(rest, @"^\d+(\.\d+)+$")) continue;
            versions.Add(rest);
        }
        promotions.TryGetValue($"{mc}-recommended", out var recommended);
        promotions.TryGetValue($"{mc}-latest", out var latest);
        return versions.Take(80).Select(v => new LoaderVersion
        {
            Version = v,
            Recommended = v == recommended,
            Latest = v == latest,
        }).ToList();
    }

    public async Task<List<LoaderVersion>> ListFabricAsync(string mc)
    {
        var data = await Net.GetJsonAsync($"{FabricMeta}/{Uri.EscapeDataString(mc)}", 20000);
        if (data is not JsonArray array) return new List<LoaderVersion>();
        var result = new List<LoaderVersion>();
        foreach (var item in array)
        {
            var version = item?["loader"]?["version"]?.GetValue<string>();
            if (string.IsNullOrEmpty(version)) continue;
            result.Add(new LoaderVersion { Version = version, Stable = item?["loader"]?["stable"]?.GetValue<bool>() });
        }
        return result;
    }

    private static void EnsureLauncherProfiles(string root)
    {
        var file = Path.Combine(root, "launcher_profiles.json");
        if (File.Exists(file)) return;
        File.WriteAllText(file, new JsonObject
        {
            ["profiles"] = new JsonObject(),
            ["settings"] = new JsonObject(),
            ["version"] = 3,
        }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private static string? FindInstalledVersion(string root, string mc, string keyword)
    {
        var dir = Path.Combine(root, "versions");
        if (!Directory.Exists(dir)) return null;
        var candidates = new List<(string Id, DateTime Time)>();
        foreach (var path in Directory.GetDirectories(dir))
        {
            var id = Path.GetFileName(path);
            if (!id.ToLowerInvariant().Contains(keyword)) continue;
            if (!id.StartsWith(mc)) continue;
            var json = Path.Combine(path, $"{id}.json");
            if (!File.Exists(json)) continue;
            candidates.Add((id, File.GetLastWriteTime(json)));
        }
        return candidates.OrderByDescending(c => c.Time).Select(c => c.Id).FirstOrDefault();
    }

    private static string ConsoleJava(string javaPath)
    {
        if (javaPath.EndsWith("javaw.exe", StringComparison.OrdinalIgnoreCase))
        {
            var candidate = Regex.Replace(javaPath, "javaw\\.exe$", "java.exe", RegexOptions.IgnoreCase);
            if (File.Exists(candidate)) return candidate;
        }
        return javaPath;
    }

    private static async Task RunInstallerAsync(string javaPath, string jarPath, string root, CancellationToken token,
        Action<string> onLog, Action<InstallProgress> onProgress)
    {
        var psi = new ProcessStartInfo(ConsoleJava(javaPath))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = root,
        };
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(jarPath);
        psi.ArgumentList.Add("--installClient");
        psi.ArgumentList.Add(root);
        psi.Environment["JAVA_TOOL_OPTIONS"] = "";

        using var process = new Process { StartInfo = psi };
        var tail = new Queue<string>();
        var gate = new object();
        void Handle(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (gate)
            {
                tail.Enqueue(line);
                while (tail.Count > 12) tail.Dequeue();
            }
            onLog(line);
            onProgress(new InstallProgress("loader", line.Length > 110 ? line.Substring(0, 110) : line, 0, 0));
        }
        process.OutputDataReceived += (_, e) => Handle(e.Data);
        process.ErrorDataReceived += (_, e) => Handle(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var registration = token.Register(() =>
        {
            try { process.Kill(true); } catch { }
        });
        await process.WaitForExitAsync(token);
        if (token.IsCancellationRequested) throw new OperationCanceledException("已取消安装");
        if (process.ExitCode != 0)
        {
            var detail = string.Join(" | ", tail.TakeLast(3));
            throw new Exception($"Forge 安装器退出（代码 {process.ExitCode}）：{(string.IsNullOrEmpty(detail) ? "无输出" : detail)}");
        }
    }

    public static string LoaderVersionId(string mc, string loader, string version) => $"{mc}-{loader}{version}";

    public string RenameVersion(string root, string oldId, string newId)
    {
        if (string.IsNullOrEmpty(oldId) || string.IsNullOrEmpty(newId) || oldId == newId) return oldId;
        var dir = Path.Combine(root, "versions");
        var from = Path.Combine(dir, oldId);
        var to = Path.Combine(dir, newId);
        if (!Directory.Exists(from)) return oldId;

        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "saves", "mods", "resourcepacks", "shaderpacks", "config", "options.txt", "logs", "crash-reports", "screenshots",
        };
        try
        {
            if (Directory.Exists(to))
            {
                foreach (var path in Directory.GetFileSystemEntries(from))
                {
                    var name = Path.GetFileName(path);
                    if (keep.Contains(name)) continue;
                    var dest = Path.Combine(to, name);
                    try
                    {
                        if (Directory.Exists(dest)) Directory.Delete(dest, true);
                        else if (File.Exists(dest)) File.Delete(dest);
                        if (Directory.Exists(path)) Directory.Move(path, dest);
                        else File.Move(path, dest);
                    }
                    catch
                    {
                        // 单项移动失败不影响其它文件
                    }
                }
                Directory.Delete(from, true);
            }
            else
            {
                Directory.Move(from, to);
            }
        }
        catch
        {
            return oldId;
        }

        var oldJson = Path.Combine(to, $"{oldId}.json");
        var newJson = Path.Combine(to, $"{newId}.json");
        if (File.Exists(oldJson))
        {
            try
            {
                var json = JsonNode.Parse(File.ReadAllText(oldJson)) as JsonObject;
                if (json != null)
                {
                    json["id"] = newId;
                    File.WriteAllText(newJson, json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    if (oldJson != newJson) File.Delete(oldJson);
                }
            }
            catch
            {
                // 忽略重写失败
            }
        }
        var oldJar = Path.Combine(to, $"{oldId}.jar");
        if (File.Exists(oldJar))
        {
            try { File.Move(oldJar, Path.Combine(to, $"{newId}.jar"), true); } catch { }
        }
        return newId;
    }

    public async Task<string> InstallForgeAsync(string root, string mc, string forgeVersion, string javaPath,
        CancellationToken token, Action<InstallProgress> onProgress, Action<string> onLog)
    {
        var baseName = $"{mc}-{forgeVersion}";
        var fileName = $"forge-{baseName}-installer.jar";
        var cacheDir = Path.Combine(root, "versions", ".loader-cache");
        Directory.CreateDirectory(cacheDir);
        var target = Path.Combine(cacheDir, fileName);

        if (!File.Exists(target))
        {
            onProgress(new InstallProgress("loader", $"下载 Forge 安装器 {forgeVersion}", 0, 0));
            await Net.DownloadFileAsync(new[]
            {
                $"{ForgeMaven}/{baseName}/{fileName}",
                $"{ForgeMavenMirror}/{baseName}/{fileName}",
            }, target, token, (done, total) => onProgress(new InstallProgress("loader", "下载 Forge 安装器", done, total)));
        }

        EnsureLauncherProfiles(root);
        onProgress(new InstallProgress("loader", $"运行 Forge 安装器（{forgeVersion}）", 0, 0));
        await RunInstallerAsync(javaPath, target, root, token, onLog, onProgress);

        var installed = FindInstalledVersion(root, mc, "forge");
        if (installed == null) throw new Exception("Forge 安装器执行完成，但未找到生成的版本文件夹");
        var finalId = RenameVersion(root, installed, LoaderVersionId(mc, "forge", forgeVersion));
        var jarPath = Path.Combine(root, "versions", finalId, $"{finalId}.jar");
        var vanillaJar = Path.Combine(root, "versions", mc, $"{mc}.jar");
        if (!File.Exists(jarPath) && File.Exists(vanillaJar)) File.Copy(vanillaJar, jarPath, true);
        try { File.Delete(target); } catch { }
        return finalId;
    }

    public async Task<string> InstallFabricAsync(string root, string mc, string loaderVersion, CancellationToken token,
        Action<InstallProgress> onProgress)
    {
        var url = $"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(mc)}/" +
                  $"{Uri.EscapeDataString(loaderVersion)}/profile/json";
        var profile = await Net.GetJsonAsync(url, 30000, token) as JsonObject
                      ?? throw new Exception("Fabric 返回的安装配置无效");
        var libraries = profile["libraries"] as JsonArray;
        if (libraries == null) throw new Exception("Fabric 返回的安装配置无效");

        var id = LoaderVersionId(mc, "fabric", loaderVersion);
        var dir = Path.Combine(root, "versions", id);
        Directory.CreateDirectory(dir);
        profile["id"] = id;
        File.WriteAllText(Path.Combine(dir, $"{id}.json"),
            profile.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

        var vanillaJar = Path.Combine(root, "versions", mc, $"{mc}.jar");
        var jarPath = Path.Combine(dir, $"{id}.jar");
        if (!File.Exists(jarPath) && File.Exists(vanillaJar)) File.Copy(vanillaJar, jarPath, true);

        var indexDir = Path.Combine(root, "assets", "indexes");
        var vanillaIndex = Path.Combine(indexDir, $"{mc}.json");
        var aliasIndex = Path.Combine(indexDir, $"{id}.json");
        if (File.Exists(vanillaIndex) && !File.Exists(aliasIndex))
        {
            try { File.Copy(vanillaIndex, aliasIndex, true); } catch { }
        }

        var done = 0;
        foreach (var libNode in libraries)
        {
            token.ThrowIfCancellationRequested();
            if (libNode is JsonObject lib)
            {
                var name = lib["name"]?.GetValue<string>() ?? "";
                var libUrl = lib["url"]?.GetValue<string>();
                var relative = MavenRelative(name);
                if (relative != null && !string.IsNullOrEmpty(libUrl))
                {
                    var dest = Path.Combine(root, "libraries", relative.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(dest))
                    {
                        var baseUrl = libUrl!.EndsWith('/') ? libUrl : libUrl + "/";
                        await Net.DownloadFileAsync(new[] { baseUrl + relative }, dest, token);
                    }
                }
            }
            done += 1;
            onProgress(new InstallProgress("loader", $"Fabric 依赖库 {done}/{libraries.Count}", done, libraries.Count));
        }
        return id;
    }
}
