using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZCL.Services;

/// <summary>构建启动参数并拉起游戏进程</summary>
public class LaunchService
{
    private readonly SettingsStore _store;
    private readonly JavaService _java;
    private Process? _process;

    public bool Running { get; private set; }
    public string VersionId { get; private set; } = "";

    public event Action<string, string>? Log;
    public event Action<bool, string, int?>? StateChanged;

    public LaunchService(SettingsStore store, JavaService java)
    {
        _store = store;
        _java = java;
    }

    private static List<string> BuildClasspath(string root, JsonObject json, string versionId)
    {
        var result = new List<string>();
        var jar = Path.Combine(root, "versions", versionId, $"{versionId}.jar");
        if (File.Exists(jar)) result.Add(jar);
        var libDir = Path.Combine(root, "libraries");
        foreach (var libNode in json["libraries"] as JsonArray ?? new JsonArray())
        {
            if (libNode is not JsonObject lib) continue;
            var artifactPath = lib["downloads"]?["artifact"]?["path"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(artifactPath))
            {
                var file = Path.Combine(libDir, artifactPath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(file)) result.Add(file);
                continue;
            }
            var name = lib["name"]?.GetValue<string>();
            if (string.IsNullOrEmpty(name)) continue;
            var parts = name!.Split('@')[0].Split(':');
            if (parts.Length < 3) continue;
            var file2 = Path.Combine(libDir, parts[0].Replace('.', '/'), parts[1], parts[2],
                $"{parts[1]}-{parts[2]}{(parts.Length > 3 ? "-" + parts[3] : "")}.jar");
            if (File.Exists(file2)) result.Add(file2);
        }
        return result;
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

    private static bool CleanupBrokenJson(string file)
    {
        try
        {
            if (!File.Exists(file)) return false;
            if (IsValidJson(file)) return false;
            File.Delete(file);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static (string Canonical, bool Repaired) RepairAssetIndex(string root, string versionId, JsonObject merged)
    {
        var indexDir = Path.Combine(root, "assets", "indexes");
        var canonical = merged["assetIndex"]?["id"]?.GetValue<string>() ?? merged["assets"]?.GetValue<string>() ?? versionId;
        var canonicalPath = Path.Combine(indexDir, $"{canonical}.json");
        var aliasPath = Path.Combine(indexDir, $"{versionId}.json");
        var repaired = CleanupBrokenJson(canonicalPath);
        if (CleanupBrokenJson(aliasPath)) repaired = true;
        if (!File.Exists(aliasPath) && File.Exists(canonicalPath))
        {
            try { File.Copy(canonicalPath, aliasPath, true); } catch { }
        }
        return (canonical, repaired);
    }

    private static List<string> SplitArgs(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text)) return result;
        foreach (Match match in Regex.Matches(text!, "\"([^\"]*)\"|(\\S+)"))
        {
            result.Add(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
        }
        return result;
    }

    private static string Redact(string line)
    {
        line = Regex.Replace(line, @"(--accessToken\s+)\S+", "$1<已隐藏>");
        line = Regex.Replace(line, @"(Bearer\s+)[A-Za-z0-9._-]+", "$1<已隐藏>");
        return line;
    }

    private static string LevelOf(string line)
    {
        if (Regex.IsMatch(line, @"/ERROR|\[ERROR\]|Exception|Error:|错误|崩溃")) return "error";
        if (Regex.IsMatch(line, @"/WARN|\[WARN\]|警告")) return "warn";
        if (line.StartsWith("[启动器]")) return "info";
        return "info";
    }

    private static void EnsureChineseLanguage(string versionDir)
    {
        var file = Path.Combine(versionDir, "options.txt");
        try
        {
            if (!File.Exists(file))
            {
                File.WriteAllText(file, "lang:zh_cn\n", new UTF8Encoding(false));
                return;
            }
            var lines = File.ReadAllLines(file).ToList();
            var index = lines.FindIndex(line => line.StartsWith("lang:"));
            if (index == -1)
            {
                lines.Add("lang:zh_cn");
            }
            else if (Regex.IsMatch(lines[index], @"^lang:\s*(en_us)?\s*$"))
            {
                lines[index] = "lang:zh_cn";
            }
            else
            {
                return;
            }
            File.WriteAllText(file, string.Join("\n", lines), new UTF8Encoding(false));
        }
        catch
        {
            // 无法写入 options.txt 时忽略
        }
    }

    private static bool RuleAllows(JsonObject rule)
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

    private static bool ArgAllowed(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            var rules = obj["rules"] as JsonArray;
            if (rules == null || rules.Count == 0) return true;
            var allowed = false;
            foreach (var ruleNode in rules)
            {
                if (ruleNode is not JsonObject rule) continue;
                if (RuleAllows(rule)) allowed = rule["action"]?.GetValue<string>() == "allow";
            }
            return allowed;
        }
        return true;
    }

    private static void AppendArgValues(List<string> target, JsonNode? node, Dictionary<string, string> vars)
    {
        if (node == null) return;
        if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item == null) continue;
                if (item is JsonObject obj)
                {
                    if (!ArgAllowed(obj)) continue;
                    AppendArgValues(target, obj["value"], vars);
                }
                else
                {
                    var text = item.GetValue<string>();
                    foreach (var pair in vars) text = text.Replace("${" + pair.Key + "}", pair.Value);
                    target.Add(text);
                }
            }
        }
        else if (node is JsonObject obj2)
        {
            if (!ArgAllowed(obj2)) return;
            AppendArgValues(target, obj2["value"], vars);
        }
        else
        {
            var text = node.GetValue<string>();
            foreach (var pair in vars) text = text.Replace("${" + pair.Key + "}", pair.Value);
            target.Add(text);
        }
    }

    public async Task<object> StartAsync(string versionId)
    {
        if (Running) throw new Exception("游戏已经在运行中");
        var root = _store.GameDir;
        var version = VersionService.GetVersion(root, versionId) ?? throw new Exception($"未找到版本 {versionId} 的配置文件");
        if (!version.JarExists)
            throw new Exception($"版本 {versionId} 缺少客户端核心文件，请先在“下载”页面重新安装");

        var versionDir = Path.Combine(root, "versions", versionId);
        Directory.CreateDirectory(versionDir);
        EnsureChineseLanguage(versionDir);

        var javas = await _java.ListAsync(root, true);
        /* 2.1：优先使用版本独立的 Java 路径（如果有） */
        var versionJava = _store.Data.versionJavaPaths.TryGetValue(versionId, out var vj) ? vj : "";
        var picked = _java.Pick(javas, version.JavaMajor,
            !string.IsNullOrEmpty(versionJava) ? versionJava : _store.Data.javaPath);
        if (picked == null || (version.JavaMajor > 0 && picked.Major < version.JavaMajor))
        {
            Log?.Invoke("warn", $"[启动器] 未找到 Java {(version.JavaMajor > 0 ? version.JavaMajor : "所需")}，尝试自动下载 Mojang 官方运行时…（首次启动会稍慢）");
            try
            {
                var runtime = await _java.EnsureRuntimeAsync(root, version.Json, (done, total) =>
                {
                    if (done % 30 == 0 || done == total)
                        Log?.Invoke("debug", $"[启动器] 下载运行时文件 {done}/{total}");
                });
                if (runtime != null)
                {
                    javas = await _java.ListAsync(root, true);
                    picked = _java.Pick(javas, version.JavaMajor, "");
                    Log?.Invoke("info", $"[启动器] 已准备运行时：{runtime}");
                }
            }
            catch (Exception err)
            {
                Log?.Invoke("warn", $"[启动器] 运行时下载失败：{err.Message}");
            }
        }
        if (picked == null)
            throw new Exception($"该版本需要 Java {(version.JavaMajor > 0 ? version.JavaMajor : "未知")}，本机未检测到，请安装后在设置中指定 Java 路径");
        if (version.JavaMajor > 0 && picked.Major < version.JavaMajor)
            throw new Exception($"该版本需要 Java {version.JavaMajor}，当前只找到 Java {picked.Major}，请在设置中指定更高版本的 Java");

        var account = _store.Data.account;
        var mergedJsonPath = VersionService.EnsureMergedJson(root, versionId);
        var merged = JsonNode.Parse(File.ReadAllText(mergedJsonPath)) as JsonObject ?? version.Json;
        var indexFix = RepairAssetIndex(root, versionId, merged);
        if (indexFix.Repaired) Log?.Invoke("warn", "[启动器] 检测到损坏的资源索引，已清理并重新下载");

        var memoryMin = Math.Max(512, Math.Min(_store.Data.memoryMin, _store.Data.memoryMax));
        var memoryMax = Math.Max(512, _store.Data.memoryMax);

        var nativesDir = Path.Combine(versionDir, "natives");
        Directory.CreateDirectory(nativesDir);

        var classpath = BuildClasspath(root, merged, versionId);
        if (classpath.Count == 0) throw new Exception("依赖库文件缺失，请重新安装该版本");

        var authorization = AuthService.AuthorizationOf(account);
        var vars = new Dictionary<string, string>
        {
            ["auth_player_name"] = account.name,
            ["version_name"] = versionId,
            ["game_directory"] = versionDir,
            ["assets_root"] = Path.Combine(root, "assets"),
            ["game_assets"] = Path.Combine(root, "assets"),
            ["assets_index_name"] = indexFix.Canonical,
            ["auth_uuid"] = authorization.uuid,
            ["auth_access_token"] = authorization.accessToken,
            ["auth_session"] = authorization.accessToken,
            ["clientid"] = authorization.uuid,
            ["auth_xuid"] = string.IsNullOrEmpty(account.xuid) ? "0" : account.xuid,
            ["user_type"] = account.type == "microsoft" ? "msa" : "legacy",
            ["version_type"] = version.Type,
            ["natives_directory"] = nativesDir,
            ["launcher_name"] = "ZCL",
            ["launcher_version"] = "2.0.0",
            ["classpath"] = string.Join(";", classpath),
            ["library_directory"] = Path.Combine(root, "libraries"),
            ["classpath_separator"] = ";",
        };

        var jvmArgs = new List<string>
        {
            $"-Xms{memoryMin}M",
            $"-Xmx{memoryMax}M",
            "-Djava.library.path=" + nativesDir,
            "-Dminecraft.launcher.brand=${launcher_name}",
            "-Dminecraft.launcher.version=${launcher_version}",
        };
        // 2.1: GC 预设（用户没填自定义 jvmArgs 或明确指定预设时）
        var preset = _store.Data.gcPreset;
        var userJvm = SplitArgs(_store.Data.jvmArgs);
        if (!string.IsNullOrEmpty(preset) && !userJvm.Any(a => a.StartsWith("-XX:+Use")))
        {
            var gcArgs = preset switch
            {
                "ZGC" => new[] { "-XX:+UseZGC", "-XX:+ZGenerational", "-XX:ZAllocationSpikeTolerance=2" },
                "Shenandoah" => new[] { "-XX:+UseShenandoahGC", "-XX:ShenandoahGCHeuristics=Adaptive" },
                "Parallel" => new[] { "-XX:+UseParallelGC", "-XX:+UseParallelOldGC" },
                "Serial" => new[] { "-XX:+UseSerialGC" },
                _ => null,
            };
            if (gcArgs != null) jvmArgs.AddRange(gcArgs);
        }
        jvmArgs.AddRange(SplitArgs(_store.Data.jvmArgs));
        AppendArgValues(jvmArgs, merged["arguments"]?["jvm"], vars);
        jvmArgs.Add("-cp");
        jvmArgs.Add(string.Join(";", classpath));

        var gameArgs = new List<string>();
        var argumentsGame = merged["arguments"]?["game"];
        if (argumentsGame != null)
        {
            AppendArgValues(gameArgs, argumentsGame, vars);
        }
        else
        {
            var legacy = merged["minecraftArguments"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(legacy)) gameArgs.AddRange(SplitArgs(legacy).Select(a =>
            {
                var text = a;
                foreach (var pair in vars) text = text.Replace("${" + pair.Key + "}", pair.Value);
                return text;
            }));
        }
        gameArgs.Add("--width");
        gameArgs.Add((_store.Data.windowWidth > 0 ? _store.Data.windowWidth : 1024).ToString());
        gameArgs.Add("--height");
        gameArgs.Add((_store.Data.windowHeight > 0 ? _store.Data.windowHeight : 576).ToString());
        if (_store.Data.fullscreen) gameArgs.Add("--fullscreen");
        gameArgs.AddRange(SplitArgs(_store.Data.gameArgs));

        var mainClass = merged["mainClass"]?.GetValue<string>() ?? throw new Exception("版本 JSON 缺少主类");
        var finalJvm = jvmArgs.Select(a =>
        {
            var text = a;
            foreach (var pair in vars) text = text.Replace("${" + pair.Key + "}", pair.Value);
            return text;
        }).ToList();

        var psi = new ProcessStartInfo(picked.Path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = versionDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in finalJvm) psi.ArgumentList.Add(arg);
        psi.ArgumentList.Add(mainClass);
        foreach (var arg in gameArgs) psi.ArgumentList.Add(arg);

        Running = true;
        VersionId = versionId;
        StateChanged?.Invoke(true, versionId, null);

        Log?.Invoke("info", $"[启动器] 使用 Java：{picked.Path}（{picked.Raw}）");
        Log?.Invoke("info", $"[启动器] 版本隔离目录：{versionDir}");
        Log?.Invoke("info", $"[启动器] 正在启动 {versionId} …");

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => EmitLine(e.Data);
        process.ErrorDataReceived += (_, e) => EmitLine(e.Data);
        process.Exited += (_, _) =>
        {
            var code = 0;
            try { code = process.ExitCode; } catch { }
            Running = false;
            _process = null;
            Log?.Invoke(code == 0 ? "info" : "warn", $"[启动器] 游戏进程已退出（代码 {code}）");

            /* ---------------- 2.1：崩溃自动归档 ---------------- */
            if (code != 0)
            {
                try
                {
                    var crashDir = Path.Combine(_store.GameDir, "crash-reports");
                    var archiveDir = Path.Combine(AppPaths.LogDir, "crashes");
                    Directory.CreateDirectory(archiveDir);
                    if (Directory.Exists(crashDir))
                    {
                        var latest = Directory.GetFiles(crashDir)
                            .Select(f => new FileInfo(f))
                            .OrderByDescending(f => f.LastWriteTimeUtc)
                            .FirstOrDefault();
                        if (latest != null && latest.LastWriteTimeUtc > DateTime.UtcNow.AddMinutes(-5))
                        {
                            var dest = Path.Combine(archiveDir, $"{versionId}-{DateTime.Now:yyyyMMdd-HHmmss}{latest.Extension}");
                            File.Copy(latest.FullName, dest, true);
                            Log?.Invoke("info", $"[启动器] 已归档崩溃日志：{dest}");
                        }
                    }
                }
                catch { /* 忽略归档失败 */ }
            }

            try
            {
                var cfg = Path.Combine(versionDir, "config", "modmenu.json");
                if (File.Exists(cfg))
                {
                    var style = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(cfg))?["mods_button_style"]?.GetValue<string>() ?? "?";
                    Log?.Invoke("info", $"[启动器] 游戏退出后 Mod Menu 按钮样式：{style}");
                }
            }
            catch
            {
                // 读取配置失败忽略
            }
            StateChanged?.Invoke(false, versionId, code);
            try
            {
                _store.Data.lastPlayed[versionId] = DateTimeOffset.Now.ToUnixTimeMilliseconds();
                _store.Save();
            }
            catch
            {
                // 忽略保存失败
            }
        };

        try
        {
            process.Start();
        }
        catch (Exception err)
        {
            Running = false;
            StateChanged?.Invoke(false, versionId, -1);
            Log?.Invoke("error", $"[启动器] 启动失败：{err.Message}");
            throw;
        }
        _process = process;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        return new { versionId, java = picked.Path };
    }

    private void EmitLine(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        foreach (var line in raw.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            Log?.Invoke(LevelOf(line), Redact(line.TrimEnd('\r')));
        }
    }

    public bool Stop()
    {
        if (!Running || _process == null) return false;
        try
        {
            var pid = _process.Id;
            Process.Start(new ProcessStartInfo("taskkill", $"/pid {pid} /T /F")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            });
        }
        catch
        {
            // 忽略结束失败
        }
        Log?.Invoke("warn", "[启动器] 已请求结束游戏进程");
        return true;
    }
}
