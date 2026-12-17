using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ZCL.Services;

/// <summary>Java 检测、挑选与 Mojang 运行时下载</summary>
public class JavaService
{
    private const string RuntimeAllUrl =
        "https://launchermeta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";

    private string? _cacheRoot;
    private List<JavaInfo> _cacheList = new();
    private DateTime _cacheTime = DateTime.MinValue;

    public static string? BinaryOf(string dir)
    {
        foreach (var name in new[] { "javaw.exe", "java.exe" })
        {
            var path = Path.Combine(dir, "bin", name);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static IEnumerable<string> SubDirs(string dir)
    {
        try
        {
            return Directory.GetDirectories(dir);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public static async Task<JavaInfo?> ReadJavaVersionAsync(string exe)
    {
        try
        {
            // javaw 没有控制台输出，检测版本时改用同目录的 java.exe
            var query = exe;
            if (exe.EndsWith("javaw.exe", StringComparison.OrdinalIgnoreCase))
            {
                var console = Regex.Replace(exe, "javaw\\.exe$", "java.exe", RegexOptions.IgnoreCase);
                if (File.Exists(console)) query = console;
            }
            var psi = new ProcessStartInfo(query, "-version")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process == null) return null;
            var stderr = await process.StandardError.ReadToEndAsync();
            var stdout = await process.StandardOutput.ReadToEndAsync();
            var waitTask = process.WaitForExitAsync();
            if (await Task.WhenAny(waitTask, Task.Delay(6000)) != waitTask)
            {
                try { process.Kill(); } catch { }
                return null;
            }
            var text = stderr + stdout;
            var match = Regex.Match(text, "version \"([^\"]+)\"");
            if (!match.Success) return null;
            var raw = match.Groups[1].Value;
            var legacy = Regex.Match(raw, "^1\\.(\\d+)");
            var major = legacy.Success ? int.Parse(legacy.Groups[1].Value) : ParseMajor(raw);
            var vendor = text.Contains("Microsoft") ? "Microsoft"
                : Regex.IsMatch(text, "Temurin|Adoptium|Eclipse") ? "Adoptium"
                : text.Contains("Oracle") ? "Oracle"
                : text.Contains("Zulu") ? "Zulu"
                : text.Contains("Corretto") ? "Corretto"
                : text.Contains("OpenJDK") ? "OpenJDK"
                : "Java";
            return new JavaInfo
            {
                Path = exe,
                Raw = raw,
                Major = major,
                Bits = text.Contains("64-Bit") ? 64 : 32,
                Vendor = vendor,
            };
        }
        catch
        {
            return null;
        }
    }

    private static int ParseMajor(string raw)
    {
        var match = Regex.Match(raw, "^\\d+");
        return match.Success ? int.Parse(match.Value) : 0;
    }

    private static IEnumerable<string> FindMojangRuntimes(string root)
    {
        var result = new List<string>();
        var baseDir = Path.Combine(root, "runtime");
        void Walk(string dir, int depth)
        {
            if (depth > 4) return;
            var exe = BinaryOf(dir);
            if (exe != null)
            {
                result.Add(exe);
                return;
            }
            foreach (var sub in SubDirs(dir)) Walk(sub, depth + 1);
        }
        Walk(baseDir, 0);
        return result;
    }

    private static void WalkJavas(string dir, int depth, List<string> result)
    {
        if (depth > 5) return;
        var exe = BinaryOf(dir);
        if (exe != null)
        {
            result.Add(exe);
            return;
        }
        foreach (var sub in SubDirs(dir)) WalkJavas(sub, depth + 1, result);
    }

    private static IEnumerable<string> FindCommonJavas()
    {
        var roots = new List<string>
        {
            @"C:\Program Files\Java",
            @"C:\Program Files\Eclipse Adoptium",
            @"C:\Program Files\Eclipse Foundation",
            @"C:\Program Files\Microsoft",
            @"C:\Program Files\Zulu",
            @"C:\Program Files\Amazon Corretto",
            @"C:\Program Files\BellSoft",
            @"C:\Program Files\Semeru",
            @"C:\Program Files (x86)\Java",
            @"C:\Program Files (x86)\Eclipse Adoptium",
        };
        var profile = Environment.GetEnvironmentVariable("USERPROFILE");
        if (!string.IsNullOrEmpty(profile)) roots.Add(Path.Combine(profile, ".jdks"));

        var result = new List<string>();
        foreach (var root in roots)
        {
            foreach (var dir in SubDirs(root))
            {
                var exe = BinaryOf(dir);
                if (exe != null)
                {
                    result.Add(exe);
                    continue;
                }
                foreach (var nested in SubDirs(dir))
                {
                    var nestedExe = BinaryOf(nested);
                    if (nestedExe != null) result.Add(nestedExe);
                }
            }
        }

        var localPrograms = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!string.IsNullOrEmpty(localPrograms))
        {
            var programs = Path.Combine(localPrograms, "Programs");
            foreach (var dir in SubDirs(programs))
            {
                var exe = BinaryOf(dir);
                if (exe != null)
                {
                    result.Add(exe);
                    continue;
                }
                foreach (var nested in SubDirs(dir))
                {
                    var nestedExe = BinaryOf(nested);
                    if (nestedExe != null) result.Add(nestedExe);
                }
            }
        }

        var appData = Environment.GetEnvironmentVariable("APPDATA");
        if (!string.IsNullOrEmpty(appData))
        {
            foreach (var rel in new[] { @".minecraft\runtime", @".hmcl\java", @".minecraft\jre" })
            {
                WalkJavas(Path.Combine(appData, rel), 0, result);
            }
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\JavaSoft");
            if (key != null)
            {
                foreach (var subName in key.GetSubKeyNames())
                {
                    using var sub = key.OpenSubKey(subName);
                    var home = sub?.GetValue("JavaHome") as string;
                    if (string.IsNullOrEmpty(home)) continue;
                    var exe = BinaryOf(home);
                    if (exe != null) result.Add(exe);
                }
            }
        }
        catch
        {
            // 注册表无 JavaSoft 信息
        }

        return result;
    }

    public async Task<List<JavaInfo>> ListAsync(string root, bool force = false)
    {
        if (!force && _cacheRoot == root && DateTime.Now - _cacheTime < TimeSpan.FromSeconds(60))
            return _cacheList;

        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var exe in FindMojangRuntimes(root)) candidates.Add(exe);

        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(javaHome))
        {
            var exe = BinaryOf(javaHome);
            if (exe != null) candidates.Add(exe);
        }
        foreach (var exe in FindCommonJavas()) candidates.Add(exe);

        try
        {
            var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var part in pathVar.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(part)) continue;
                var exe = Path.Combine(part.Trim(), "java.exe");
                if (!File.Exists(exe)) continue;
                var javaw = Path.Combine(Path.GetDirectoryName(exe)!, "javaw.exe");
                candidates.Add(File.Exists(javaw) ? javaw : exe);
            }
        }
        catch
        {
            // 无 PATH Java
        }

        var infos = await Task.WhenAll(candidates.Select(ReadJavaVersionAsync));
        var result = new List<JavaInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in infos)
        {
            if (info == null) continue;
            if (!seen.Add(info.Path)) continue;
            result.Add(info);
        }
        result = result.OrderByDescending(j => j.Major).ThenByDescending(j => j.Bits).ToList();
        _cacheRoot = root;
        _cacheList = result;
        _cacheTime = DateTime.Now;
        return result;
    }

    public JavaInfo? Pick(List<JavaInfo> list, int requiredMajor, string preferredPath)
    {
        if (!string.IsNullOrEmpty(preferredPath))
        {
            var hit = list.FirstOrDefault(j => string.Equals(j.Path, preferredPath, StringComparison.OrdinalIgnoreCase));
            if (hit != null && (requiredMajor == 0 || hit.Major >= requiredMajor)) return hit;
            if (hit == null && File.Exists(preferredPath))
                return new JavaInfo { Path = preferredPath, Raw = "自定义", Major = requiredMajor, Bits = 64, Vendor = "自定义" };
        }
        if (list.Count == 0) return null;
        var exact = list.FirstOrDefault(j => j.Major == requiredMajor);
        if (exact != null) return exact;
        var above = list.Where(j => j.Major > requiredMajor).OrderBy(j => j.Major).FirstOrDefault();
        if (above != null) return above;
        if (requiredMajor > 0) return null;
        return list[0];
    }

    /// <summary>下载 Mojang 官方运行时（javaVersion.component）</summary>
    public async Task<string?> EnsureRuntimeAsync(string root, System.Text.Json.Nodes.JsonObject versionJson,
        Action<int, int>? onProgress = null)
    {
        var javaVersion = versionJson["javaVersion"] as System.Text.Json.Nodes.JsonObject;
        var component = javaVersion?["component"]?.GetValue<string>();
        if (string.IsNullOrEmpty(component)) return null;
        var majorRequired = javaVersion?["majorVersion"]?.GetValue<int>() ?? 0;
        var platform = Environment.Is64BitOperatingSystem ? "windows-x64" : "windows-x86";

        var existing = FindMojangRuntimes(root).ToList();
        if (existing.Count > 0)
        {
            var infos = await Task.WhenAll(existing.Select(ReadJavaVersionAsync));
            var hit = infos.Where(i => i != null && i.Major >= majorRequired).OrderByDescending(i => i!.Major).FirstOrDefault();
            if (hit != null) return hit.Path;
        }

        var all = await Net.GetJsonAsync(RuntimeAllUrl, 30000);
        var entries = all[platform]?[component] as System.Text.Json.Nodes.JsonArray;
        var manifestUrl = entries?[0]?["manifest"]?["url"]?.GetValue<string>();
        if (string.IsNullOrEmpty(manifestUrl)) throw new Exception($"Mojang 未提供 {component}（{platform}）运行时");

        var manifest = await Net.GetJsonAsync(manifestUrl, 30000);
        var files = (manifest["files"] as System.Text.Json.Nodes.JsonObject) ?? new System.Text.Json.Nodes.JsonObject();
        var baseDir = Path.Combine(root, "runtime", component, platform, component);
        var done = 0;
        var total = files.Count;
        onProgress?.Invoke(done, total);
        foreach (var pair in files)
        {
            var relative = pair.Key.Replace('/', Path.DirectorySeparatorChar);
            var target = Path.Combine(baseDir, relative);
            var file = pair.Value;
            var type = file?["type"]?.GetValue<string>();
            if (type == "directory")
            {
                Directory.CreateDirectory(target);
            }
            else
            {
                var url = file?["downloads"]?["raw"]?["url"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(url) && !File.Exists(target))
                {
                    await Net.DownloadFileAsync(new[] { url }, target, CancellationToken.None);
                }
            }
            done += 1;
            if (done % 15 == 0 || done == total) onProgress?.Invoke(done, total);
        }

        var exe = BinaryOf(baseDir);
        if (exe == null) throw new Exception("运行时下载完成但未找到 java 可执行文件");
        return exe;
    }
}
