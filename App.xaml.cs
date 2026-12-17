using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using ZCL.Pages;
using ZCL.Services;

namespace ZCL;

public sealed class VersionSettingsState
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "resourcepacks";
    public List<ResourceItem> Items { get; set; } = new();
    public bool Loading { get; set; }
    public bool HasLoader { get; set; }
}

public partial class App : Application
{
    public static SettingsStore Store { get; private set; } = null!;
    public static JavaService JavaSvc { get; private set; } = null!;
    public static InstallerService Installer { get; private set; } = null!;
    public static LoaderService Loaders { get; private set; } = null!;
    public static LaunchService Launch { get; private set; } = null!;
    public static ModrinthService Modrinth { get; private set; } = null!;
    public static TrayIcon? Tray { get; private set; }
    public static MainWindow? Shell { get; set; }

    private static Mutex? _singleMutex;
    internal static void ClearTray() { Tray?.Dispose(); Tray = null; }

    /* ---------------- 运行时状态（对应 Electron 渲染层 state） ---------------- */
    public static List<VersionSummary> Versions { get; set; } = new();
    public static List<JavaInfo> Javas { get; set; } = new();
    public static GameManifest? Manifest { get; set; }
    public static bool ManifestLoading { get; set; }
    public static bool Running { get; set; }
    public static string RunningVersion { get; set; } = "";
    public static List<(string Level, string Line)> LogLines { get; } = new();
    public static readonly object LogLock = new();
    public static Dictionary<string, DownloadTask> Downloads { get; } = new();
    public static Dictionary<string, ModInstallTask> ModInstalls { get; } = new();

    /// <summary>下载/导出/导入任务有变化时触发（版本管理页、下载页都会订阅）</summary>
    public static event Action<string>? OnTaskChanged;
    public static ModState Mods { get; set; } = new();
    public static string VersionSearch { get; set; } = "";
    public static string DownloadSearch { get; set; } = "";
    public static string DownloadFilter { get; set; } = "release";
    public static string DownloadTab { get; set; } = "game";
    public static string Page { get; set; } = "home";
    public static VersionSettingsState? VersionSettings { get; set; }
    public static bool JavaPromptShown { get; set; }
    public static long TotalMemoryMb { get; set; } = 8192;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource> InstallCancels = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> InstallTokens = new();

    public static Settings Settings => Store.Data;

    public static event Action<string>? Changed;
    public static void Notify(string topic) => Changed?.Invoke(topic);

    public static string JavaLabel
    {
        get
        {
            if (!string.IsNullOrEmpty(Settings.javaPath))
            {
                var hit = Javas.FirstOrDefault(j => j.Path == Settings.javaPath);
                return hit != null ? $"{hit.Vendor} {hit.Raw}" : "自定义路径";
            }
            if (Javas.Count == 0) return "未检测到 Java";
            var best = Javas.OrderByDescending(j => j.Major).First();
            return $"{best.Vendor} {best.Raw}";
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --- 单例运行 ---
        _singleMutex = new Mutex(true, "ZCL.Launcher.SingleInstance", out var first);
        if (!first)
        {
            MessageBox.Show("ZCL 启动器已经在运行。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) => LogCrash(args.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash(args.Exception);
            args.Handled = true;
            Shell?.Toast($"发生错误：{args.Exception.Message}", "error");
        };

        Store = new SettingsStore();
        // 第一次启动时 gameDir 为空 → SettingsStore.GameDir 会自动 fallback 到 RuntimeDir\.minecraft
        // 之后用户在设置页改了就保留，不强制覆盖
        JavaSvc = new JavaService();
        Installer = new InstallerService();
        Loaders = new LoaderService();
        Modrinth = new ModrinthService();
        Launch = new LaunchService(Store, JavaSvc);

        // --- 2.1 新增：日志滚动 + 清理残留 ---
        SettingsStore.RotateLog();
        SettingsStore.CleanupOrphanParts();

        // --- 2.1 新增：开机自启同步 ---
        try
        {
            if (AutoStartService.IsEnabled != Store.Data.autoLaunch)
                AutoStartService.SetEnabled(Store.Data.autoLaunch);
        }
        catch
        {
            // 注册表写入失败时忽略
        }

        TotalMemoryMb = DetectTotalMemory();

        Launch.Log += (level, line) =>
        {
            lock (LogLock)
            {
                LogLines.Add((level, line));
                if (LogLines.Count > 4000) LogLines.RemoveRange(0, LogLines.Count - 4000);
            }
            Shell?.AppendLog(level, line);
        };
        Launch.StateChanged += (running, versionId, code) =>
        {
            Running = running;
            RunningVersion = running ? versionId : "";
            Shell?.Dispatcher.BeginInvoke(() => Shell?.OnLaunchState(running, versionId, code));
        };

        ThemeManager.Apply(Store.Data.theme);
        Shell = new MainWindow();
        Shell.Show();
        _ = Shell.BootAsync();

        // --- 2.1 新增：后台完整性校验（选一个已装版本抽查 jar 是否完整） ---
        _ = Task.Run(async () =>
        {
            try
            {
                await Dispatcher.InvokeAsync(() => { }); // 等 UI 初始化完
                await Task.WhenAll(
                    TryAutoUpdateAsync(),
                    TryDiagnoseAndRepairAsync(),
                    RefreshModUpdatesAsync()
                );
            }
            catch
            {
                // 后台任务失败不影响启动
            }
        });
    }

    private static long DetectTotalMemory()
    {
        try
        {
            return (long)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024);
        }
        catch
        {
            return 8192;
        }
    }

    private static void LogCrash(Exception? err)
    {
        try
        {
            var dir = Path.Combine(AppPaths.RuntimeDir, "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "launcher.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {err}\n");
        }
        catch
        {
            // 忽略日志写入失败
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SaveUiState();
        try { Tray?.Dispose(); } catch { }
        try { _singleMutex?.ReleaseMutex(); _singleMutex?.Dispose(); } catch { }
        base.OnExit(e);
    }

    public static void SaveUiState()
    {
        try
        {
            Store.Data.uiState = new UiState
            {
                page = Page,
                versionSearch = VersionSearch,
                downloadTab = DownloadTab,
                downloadFilter = DownloadFilter,
                downloadSearch = DownloadSearch,
            };
            Store.Save();
        }
        catch
        {
            // 忽略保存失败
        }
    }

    /* ---------------- 数据加载 ---------------- */
    public static async Task LoadJavasAsync()
    {
        try
        {
            Javas = await Task.Run(() => JavaSvc.ListAsync(Store.GameDir, true));
        }
        catch
        {
            Javas = new List<JavaInfo>();
        }
        Notify("java");
    }

    public static async Task RefreshVersionsAsync(bool toast = false)
    {
        try
        {
            var root = Store.GameDir;
            var lastPlayed = new Dictionary<string, long>(Settings.lastPlayed);
            // 版本 JSON 解析较慢，放到后台线程，避免界面卡顿
            Versions = await Task.Run(() => VersionService.ListVersions(root, lastPlayed));
            if (Versions.Count > 0 && !Versions.Any(v => v.Id == Settings.selectedVersion))
            {
                Settings.selectedVersion = Versions[0].Id;
                Store.Save();
            }
            if (toast) Shell?.Toast($"已刷新，共 {Versions.Count} 个版本");
            Notify("versions");
        }
        catch (Exception err)
        {
            Shell?.Toast($"读取版本失败：{err.Message}", "error");
        }
    }

    public static VersionSummary? SelectedVersion
        => Versions.FirstOrDefault(v => v.Id == Settings.selectedVersion) ?? Versions.FirstOrDefault();

    public static async Task LoadManifestAsync(bool force = false)
    {
        if (ManifestLoading) return;
        ManifestLoading = true;
        try
        {
            Manifest = await Installer.GetManifestAsync(Settings.downloadSource, force);
        }
        catch (Exception err)
        {
            Shell?.Toast($"获取版本列表失败：{err.Message}", "error");
        }
        finally
        {
            ManifestLoading = false;
            if (Page == "download") Notify("download");
        }
    }

    /* ---------------- 日志 ---------------- */
    public static void AppendLog(string level, string line)
    {
        lock (LogLock)
        {
            LogLines.Add((level, line));
            if (LogLines.Count > 4000) LogLines.RemoveRange(0, LogLines.Count - 4000);
            try
            {
                var file = Path.Combine(AppPaths.RuntimeDir, "logs", "launcher.log");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
                if (new FileInfo(file).Length > 2 * 1024 * 1024)
                {
                    var keep = File.ReadAllLines(file);
                    File.WriteAllLines(file, keep.Skip(Math.Max(0, keep.Length - 4000)));
                }
            }
            catch
            {
                // 日志落盘失败不影响运行
            }
        }
        Shell?.Dispatcher.BeginInvoke(() => Shell?.AppendLog(level, line));
    }

    /* ---------------- 启动游戏 ---------------- */
    public static async Task LaunchAsync(string? versionId = null)
    {
        if (Running)
        {
            Shell?.Toast("游戏已经在运行中", "warn");
            return;
        }
        var id = string.IsNullOrEmpty(versionId) ? Settings.selectedVersion : versionId!;
        if (string.IsNullOrEmpty(id))
        {
            Shell?.Toast("请先在“下载”页面安装一个游戏版本", "warn");
            Shell?.Navigate("download");
            return;
        }
        try
        {
            EnsureModMenuConfig(id);
            // 文件不完整（上次安装被中断、jar 有了但资源没下完）时先补齐，否则游戏会因缺资源崩溃
            var baseId = id;
            try
            {
                var versionJson = Path.Combine(VersionService.VersionDir(Store.GameDir, id), $"{id}.json");
                if (File.Exists(versionJson))
                {
                    var inherit = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(versionJson))?["inheritsFrom"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(inherit)) baseId = inherit;
                }
            }
            catch
            {
                // 读取失败时按原 id 处理
            }
            // 自动补齐只对标准命名的正式版本生效：整合包 / 自定义命名的版本向 Mojang 查询必然 404
            if (!InstallerService.IsComplete(Store.GameDir, baseId) && LooksLikeMojangVersionId(baseId))
            {
                Shell?.Toast("检测到游戏文件不完整，正在自动补齐…");
                var repairId = $"{baseId}#repair{DateTimeOffset.Now.ToUnixTimeMilliseconds()}";
                await InstallVersionAsync(baseId, null, "", "", repairId, true);
                await RefreshVersionsAsync();
            }
            await Task.Run(() => Launch.StartAsync(id));
            Settings.selectedVersion = id;
            Store.Save();
            Notify("running");
        }
        catch (Exception err)
        {
            Shell?.Toast(err.Message, "error");
            AppendLog("error", $"[启动器] {err.Message}");
            if (Settings.showGameLog) Shell?.OpenLog();
            Notify("running");
        }
    }

    /// <summary>启动前确保 Mod Menu 把主菜单的 Realms 按钮换成模组列表</summary>
    private static void EnsureModMenuConfig(string versionId)
    {
        try
        {
            var dir = VersionService.VersionDir(Store.GameDir, versionId);
            var modsDir = Path.Combine(dir, "mods");
            // 版本隔离时目录在版本文件夹里，关闭隔离时在游戏根目录
            if (!Directory.Exists(modsDir) || !Directory.EnumerateFiles(modsDir, "modmenu-*.jar").Any())
            {
                dir = Store.GameDir;
                modsDir = Path.Combine(dir, "mods");
                if (!Directory.Exists(modsDir) || !Directory.EnumerateFiles(modsDir, "modmenu-*.jar").Any()) return;
            }
            ModrinthService.ConfigureModMenu(dir, new Dictionary<string, object>
            {
                ["mods_button_style"] = "replace_realms",
                ["modify_title_screen"] = true,
            });
            var written = "";
            try
            {
                written = System.Text.Json.Nodes.JsonNode
                    .Parse(File.ReadAllText(Path.Combine(dir, "config", "modmenu.json")))?["mods_button_style"]?.GetValue<string>() ?? "";
            }
            catch
            {
                // 回读失败时只记录写入动作
            }
            AppendLog("info", $"[启动器] 已设置 Mod Menu：mods_button_style={written}（目标 replace_realms）");
        }
        catch (Exception err)
        {
            AppendLog("warn", $"[启动器] 写入 Mod Menu 配置失败：{err.Message}");
        }
    }

    /* ---------------- 安装游戏版本 ---------------- */
    private static readonly Dictionary<string, DateTime> LastProgressAt = new();
    private static readonly object TaskLock = new();

    private static void UpdateTask(string taskId, string id, InstallProgress progress)
    {
        var now = DateTime.Now;
        lock (TaskLock)
        {
            if (LastProgressAt.TryGetValue(taskId, out var last) && (now - last).TotalMilliseconds < 60) return;
            LastProgressAt[taskId] = now;
        }
        Shell?.Dispatcher.BeginInvoke(() =>
        {
            if (!Downloads.TryGetValue(taskId, out var task))
            {
                task = new DownloadTask { TaskId = taskId, Id = id };
                Downloads[taskId] = task;
            }
            if (!string.IsNullOrEmpty(progress.Id)) task.Id = progress.Id!;
            task.Label = progress.Label;
            task.Done = progress.Done;
            task.Total = progress.Total;
            task.Phase = progress.Phase;
            Shell?.OnDownloadProgress(taskId);
            OnTaskChanged?.Invoke(taskId);
        });
    }

    /// <summary>给整合包导入专用的进度桥（公开，ModpackService 的回调直接喂）</summary>
    public static void UpdateImportTask(string taskId, ModpackService.ImportProgress p)
    {
        Shell?.Dispatcher.BeginInvoke(() =>
        {
            if (!Downloads.TryGetValue(taskId, out var task))
            {
                task = new DownloadTask { TaskId = taskId, Id = p.VersionId, Kind = "import" };
                Downloads[taskId] = task;
            }
            if (!string.IsNullOrEmpty(p.VersionId) && (string.IsNullOrEmpty(task.Id) || task.Id == "导入中…"))
                task.Id = p.VersionId;
            task.Label = p.Stage;
            task.Done = p.Done;
            task.Total = Math.Max(1, p.Total);
            task.Phase = p.Phase;
            task.Status = p.Phase switch
            {
                "done" => "done",
                "error" => "error",
                _ => "running"
            };
            Shell?.OnDownloadProgress(taskId);
            OnTaskChanged?.Invoke(taskId);
        });
    }

    public static async Task<string?> InstallVersionAsync(string id, string? url, string loaderType,
        string loaderVersion, string taskId, bool resume = false)
    {
        if (!InstallTokens.TryAdd(taskId, 0)) throw new Exception($"版本 {id} 正在安装中");
        var cts = new CancellationTokenSource();
        InstallCancels[taskId] = cts;

        Settings.pendingDownloads.RemoveAll(p => p.taskId == taskId);
        Settings.pendingDownloads.Add(new PendingDownload
        {
            taskId = taskId,
            id = id,
            url = url ?? "",
            loaderType = loaderType,
            loaderVersion = loaderVersion,
            startedAt = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
        });
        Store.Save();

        Shell?.Dispatcher.BeginInvoke(() =>
        {
            Downloads[taskId] = new DownloadTask { TaskId = taskId, Id = id, Label = "准备中…", Done = 0, Total = 1, Phase = "start" };
            Shell?.OnDownloadProgress(taskId);
        });

        var root = Store.GameDir;
        var completed = false;
        try
        {
            // 上次已完成加载器安装时直接跳过
            if (resume && (loaderType is "forge" or "fabric") && !string.IsNullOrEmpty(loaderVersion))
            {
                var expectedId = LoaderService.LoaderVersionId(id, loaderType, loaderVersion);
                var existing = VersionService.GetVersion(root, expectedId);
                if (existing != null && existing.JarExists)
                {
                    completed = true;
                    UpdateTask(taskId, expectedId, new InstallProgress("done", "该版本已安装完成", 1, 1) { Id = expectedId });
                    return expectedId;
                }
            }

            await Task.Run(() => Installer.InstallAsync(root, id, url, Settings.downloadSource, cts.Token, progress =>
                UpdateTask(taskId, id, progress)));
            cts.Token.ThrowIfCancellationRequested();

            var installedId = id;
            if (loaderType is "forge" or "fabric")
            {
                var detail = VersionService.GetVersion(root, id);
                var required = detail?.JavaMajor ?? VersionService.RequiredJavaVersion(null);
                var javas = await Task.Run(() => JavaSvc.ListAsync(root, true));
                var picked = JavaSvc.Pick(javas, required, Settings.javaPath);
                if (picked == null) throw new Exception($"未检测到 Java {required}，无法安装加载器");

                if (loaderType == "fabric")
                {
                    installedId = await Task.Run(() => Loaders.InstallFabricAsync(root, id, loaderVersion, cts.Token,
                        progress => UpdateTask(taskId, id, progress)));
                    var versionPath = VersionService.VersionDir(root, installedId);
                    var extras = new List<string>();

                    // 自动附带 Fabric API（绝大多数 Fabric 模组的前置）
                    try
                    {
                        var fabricApi = await Task.Run(() => Modrinth.InstallAsync("fabric-api", id, "fabric", versionPath, null));
                        extras.Add(string.IsNullOrEmpty(fabricApi.Version) ? "Fabric API" : $"Fabric API {fabricApi.Version}");
                    }
                    catch (Exception err)
                    {
                        AppendLog("warn", $"[启动器] Fabric API 下载失败：{err.Message}");
                    }

                    try
                    {
                        var modMenu = await Task.Run(() => Modrinth.InstallAsync("modmenu", id, "fabric", versionPath, null));
                        ModrinthService.ConfigureModMenu(versionPath, new Dictionary<string, object>
                        {
                            ["mods_button_style"] = "replace_realms",
                            ["modify_title_screen"] = true,
                        });
                        extras.Add(string.IsNullOrEmpty(modMenu.Version) ? "Mod Menu" : $"Mod Menu {modMenu.Version}");
                    }
                    catch (Exception err)
                    {
                        AppendLog("warn", $"[启动器] Mod Menu 下载失败：{err.Message}");
                    }

                    UpdateTask(taskId, id, new InstallProgress("loader",
                        extras.Count > 0 ? $"已附带 {string.Join(" + ", extras)}" : "Fabric 加载器安装完成", 1, 1));
                }
                else
                {
                    installedId = await Task.Run(() => Loaders.InstallForgeAsync(root, id, loaderVersion, picked.Path,
                        cts.Token, progress => UpdateTask(taskId, id, progress), line => AppendLog("debug", line)));
                }
                InstallerService.MarkComplete(root, installedId);
                UpdateTask(taskId, id, new InstallProgress("loader",
                    $"{(loaderType == "forge" ? "Forge" : "Fabric")} 加载器安装完成", 1, 1));
            }

            completed = true;
            UpdateTask(taskId, installedId, new InstallProgress("done", "安装完成", 1, 1) { Id = installedId });
            return installedId;
        }
        catch (OperationCanceledException)
        {
            throw new Exception("下载已取消");
        }
        finally
        {
            InstallTokens.TryRemove(taskId, out _);
            InstallCancels.TryRemove(taskId, out _);
            LastProgressAt.Remove(taskId);
            // 只有真正装完才清掉断点记录；崩溃 / 失败 / 中途关闭时保留，
            // 下次启动会继续把没装完的加载器（Forge / Fabric）补齐
            if (completed)
            {
                Settings.pendingDownloads.RemoveAll(p => p.taskId == taskId);
            }
            else
            {
                // 一点文件都没写出来（版本号不存在、404 等）说明不是中断而是无法安装，丢弃记录避免每次启动重试
                var dir = VersionService.VersionDir(Store.GameDir, id);
                var hasData = Directory.Exists(dir) &&
                              Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any();
                if (!hasData) Settings.pendingDownloads.RemoveAll(p => p.taskId == taskId);
            }
            Store.Save();
            Shell?.Dispatcher.BeginInvoke(() =>
            {
                Downloads.Remove(taskId);
                Shell?.OnDownloadProgress(taskId);
            });
        }
    }

    public static void CancelDownloads(string? taskId = null)
    {
        var keys = taskId != null ? new[] { taskId } : InstallCancels.Keys.ToArray();
        foreach (var key in keys)
        {
            if (InstallCancels.TryGetValue(key, out var cts))
            {
                try { cts.Cancel(); } catch { }
            }
            InstallTokens.TryRemove(key, out _);
            Settings.pendingDownloads.RemoveAll(p => p.taskId == key);
            Downloads.Remove(key);
        }
        Store.Save();
        Notify("download");
    }

    /// <summary>标准 Mojang 版本号（1.21.4 / 24w14a / 26.4 …）都以数字开头</summary>
    private static bool LooksLikeMojangVersionId(string id) =>
        !string.IsNullOrEmpty(id) && id[0] >= '0' && id[0] <= '9';

    public static async Task ResumeDownloadsAsync()
    {
        var list = Settings.pendingDownloads.ToList();
        foreach (var task in list)
        {
            // 整合包 / 自定义命名的版本无法向 Mojang 校验，这类残留记录直接丢弃
            if (!LooksLikeMojangVersionId(task.id) && string.IsNullOrEmpty(task.url))
            {
                Settings.pendingDownloads.RemoveAll(p => p.taskId == task.taskId);
                Store.Save();
                AppendLog("info", $"[启动器] 已跳过无法校验的版本记录：{task.id}");
                continue;
            }
            // 只有真正装完（安装完成标记存在）才跳过；上次中途关闭导致“原版有 jar 但资源没下完”时继续补齐
            if (string.IsNullOrEmpty(task.loaderType) && InstallerService.IsComplete(Store.GameDir, task.id))
            {
                Settings.pendingDownloads.RemoveAll(p => p.taskId == task.taskId);
                Store.Save();
                continue;
            }

            UpdateTask(task.taskId, task.id, new InstallProgress("resume", "继续未完成的安装…", 0, 1));
            try
            {
                await InstallVersionAsync(task.id, task.url, task.loaderType, task.loaderVersion, task.taskId, true);
            }
            catch (Exception err)
            {
                AppendLog("warn", $"[启动器] 恢复下载失败：{err.Message}");
                Settings.pendingDownloads.RemoveAll(p => p.taskId == task.taskId);
                Store.Save();
                Shell?.Toast($"恢复下载失败：{err.Message}", "error");
            }
        }

        // 继续上次没下完的模组（含自动前置）
        CleanupOrphanParts();
        foreach (var mod in Settings.pendingMods.ToList())
        {
            if (string.IsNullOrEmpty(mod.projectId) || ModInstalls.ContainsKey(mod.projectId)) continue;
            AppendLog("info", $"[启动器] 继续下载模组：{mod.title}（{mod.versionId}）");
            try
            {
                await InstallModAsync(mod.projectId, string.IsNullOrEmpty(mod.title) ? mod.projectId : mod.title, mod.versionId);
            }
            catch (Exception err)
            {
                AppendLog("warn", $"[启动器] 模组续传失败：{err.Message}");
            }
        }
    }

    private static bool IsTempDownloadName(string name)
    {
        if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) return true;
        var index = name.LastIndexOf(".seg", StringComparison.OrdinalIgnoreCase);
        return index >= 0 && name[(index + 4)..].All(char.IsDigit);
    }

    /// <summary>删除没有续传记录的残留临时文件（旧版本中断留下的 .part 之类）</summary>
    private static void CleanupOrphanParts()
    {
        try
        {
            var versionsDir = Path.Combine(Store.GameDir, "versions");
            if (!Directory.Exists(versionsDir)) return;
            var pending = new HashSet<string>(Settings.pendingMods.Select(p => p.versionId), StringComparer.OrdinalIgnoreCase);
            foreach (var dir in Directory.EnumerateDirectories(versionsDir))
            {
                var modsDir = Path.Combine(dir, "mods");
                if (!Directory.Exists(modsDir)) continue;
                // 这个版本还有没下完的模组，保留临时文件以便续传
                if (pending.Contains(Path.GetFileName(dir))) continue;
                foreach (var file in Directory.EnumerateFiles(modsDir).ToList())
                {
                    if (!IsTempDownloadName(Path.GetFileName(file))) continue;
                    try
                    {
                        File.Delete(file);
                        AppendLog("info", $"[启动器] 已清理未完成的临时文件：{Path.GetFileName(file)}");
                    }
                    catch
                    {
                        // 文件被占用时跳过
                    }
                }
            }
        }
        catch
        {
            // 清理失败不影响启动
        }
    }

    /* ---------------- 安装模组 ---------------- */
    public static async Task InstallModAsync(string projectId, string title, string? versionId = null)
    {
        if (string.IsNullOrEmpty(projectId) || ModInstalls.ContainsKey(projectId)) return;
        var target = !string.IsNullOrEmpty(versionId)
            ? versionId!
            : (string.IsNullOrEmpty(Mods.VersionId) ? Settings.selectedVersion : Mods.VersionId);
        if (string.IsNullOrEmpty(target))
        {
            Shell?.Toast("请先安装并选择一个游戏版本", "warn");
            return;
        }
        var summary = Versions.FirstOrDefault(v => v.Id == target);
        if (summary != null && string.IsNullOrEmpty(summary.Loader))
            Shell?.Toast("该版本没有安装模组加载器，模组可能无法加载", "warn");

        // 记下未完成的模组安装，关闭启动器后下次继续
        Settings.pendingMods.RemoveAll(p => p.projectId == projectId && p.versionId == target);
        Settings.pendingMods.Add(new PendingMod { versionId = target, projectId = projectId, title = title });
        Store.Save();

        ModInstalls[projectId] = new ModInstallTask { ProjectId = projectId, Title = title, Phase = "resolve" };
        Notify("mods");
        try
        {
            var detail = VersionService.GetVersion(Store.GameDir, target);
            var mcVersion = detail?.Json["inheritsFrom"]?.GetValue<string>() ?? target;
            var loader = ModrinthService.LoaderKey(detail?.Loader);
            var baseDir = VersionService.VersionDir(Store.GameDir, target);
            var result = await Modrinth.InstallAsync(projectId, mcVersion, loader, baseDir, task =>
            {
                // 前置模组单独作为一条下载任务显示
                var key = task.IsDependency ? $"dep:{task.ProjectId}" : projectId;
                if (task.IsDependency && task.Phase == "done")
                {
                    ModInstalls.Remove(key);
                    Shell?.OnModProgress(key);
                    return;
                }
                if (!ModInstalls.TryGetValue(key, out var entry))
                {
                    entry = new ModInstallTask
                    {
                        ProjectId = task.ProjectId,
                        Title = task.IsDependency
                            ? $"{task.Title}（{task.ParentTitle} 的前置，必须安装）"
                            : title,
                        IsDependency = task.IsDependency,
                    };
                    ModInstalls[key] = entry;
                }
                entry.Phase = task.Phase;
                entry.Done = task.Done;
                entry.Total = task.Total;
                entry.Percent = task.Percent;
                Shell?.OnModProgress(key);
            });
            var depCount = result.Dependencies.Count;
            Settings.pendingMods.RemoveAll(p => p.projectId == projectId && p.versionId == target);
            Store.Save();
            Shell?.Toast($"已安装 {result.File} 到 {target}{(depCount > 0 ? $"（含 {depCount} 个前置）" : "")}");
        }
        catch (Exception err)
        {
            // 有残留 .part 说明是下载中断，保留记录下次继续；前置不兼容等硬失败则丢弃
            var keep = false;
            try
            {
                var modsDir = Path.Combine(VersionService.VersionDir(Store.GameDir, target), "mods");
                keep = Directory.Exists(modsDir) && Directory.EnumerateFiles(modsDir, "*.part").Any();
            }
            catch
            {
                keep = false;
            }
            if (!keep)
            {
                Settings.pendingMods.RemoveAll(p => p.projectId == projectId && p.versionId == target);
                Store.Save();
            }
            Shell?.Toast($"安装失败：{err.Message}", "error");
        }
        finally
        {
            ModInstalls.Remove(projectId);
            foreach (var key in ModInstalls.Keys.Where(k => k.StartsWith("dep:")).ToList()) ModInstalls.Remove(key);
            Notify("mods");
        }
    }

    /* ---------------- 2.1 新增：托盘 ---------------- */
    public static void InitTray()
    {
        if (Tray != null || Shell == null) return;
        Tray = new TrayIcon(
            onShow: () => Shell.Dispatcher.BeginInvoke(() =>
            {
                Shell.Show(); Shell.WindowState = WindowState.Normal; Shell.Activate();
            }),
            onMenu: () => Shell.Dispatcher.BeginInvoke(() =>
            {
                // 用 WPF 弹一个 ContextMenu；托盘的 Shell_NotifyIcon 返回点击时我们自己弹
                Shell.ShowTrayMenu();
            }),
            onQuit: () => Shell.Dispatcher.BeginInvoke(() =>
            {
                Shell.ForceCloseRequested = true;
                Shell.Close();
            })
        );
        Tray.Install("ZCL 启动器");
    }

    /* ---------------- 2.1 新增：后台完整性诊断 ---------------- */
    private static async Task TryDiagnoseAndRepairAsync()
    {
        if (Store.Data.skipIntegrityCheck) return;
        if (Versions.Count == 0) return;
        var target = SelectedVersion ?? Versions.FirstOrDefault(v => v.JarExists);
        if (target == null || !LooksLikeMojangVersionId(target.Id)) return;
        if (!InstallerService.IsComplete(Store.GameDir, target.Id)) return;

        try
        {
            await RepairWithTaskAsync(target.Id, CancellationToken.None);
            await RefreshVersionsAsync();
        }
        catch (Exception err)
        {
            AppendLog("warn", $"[启动器] 完整性校验异常：{err.Message}");
        }
    }

    /// <summary>带 Downloads 任务桥接的完整性修复（后台自动 + 手动都共用）</summary>
    private static Task<int> RepairWithTaskAsync(string versionId, CancellationToken token = default)
    {
        var taskId = "repair-" + Guid.NewGuid().ToString("N");
        Shell?.Dispatcher.BeginInvoke(() =>
        {
            Downloads[taskId] = new DownloadTask
            {
                TaskId = taskId, Id = versionId, Kind = "repair",
                Label = "检查完整性…", Phase = "check",
                Done = 0, Total = 1, Status = "running"
            };
            Shell?.OnDownloadProgress(taskId);
            OnTaskChanged?.Invoke(taskId);
        });
        var tcs = new TaskCompletionSource<int>();
        _ = Task.Run(async () =>
        {
            try
            {
                var diag = await IntegrityService.DiagnoseAsync(Store.GameDir, versionId, token);
                if (!diag.NeedsRepair)
                {
                    Shell?.Dispatcher.BeginInvoke(() =>
                    {
                        Downloads.Remove(taskId);
                        OnTaskChanged?.Invoke(taskId);
                        Shell?.Toast("版本完整，无需修复");
                    });
                    tcs.SetResult(0);
                    return;
                }
                AppendLog("warn", $"[启动器] 完整性诊断：{diag.Message}");
                int done = await IntegrityService.RepairAsync(Store.GameDir, versionId, Store.Data.downloadSource, token,
                    onLog: line => AppendLog("info", line),
                    onProgress: (d, t) =>
                    {
                        Shell?.Dispatcher.BeginInvoke(() =>
                        {
                            if (Downloads.TryGetValue(taskId, out var task))
                            {
                                task.Label = $"补全文件 {(int)d}/{(int)t}";
                                task.Done = (long)d;
                                task.Total = Math.Max(1, (long)t);
                                Shell?.OnDownloadProgress(taskId);
                                OnTaskChanged?.Invoke(taskId);
                            }
                        });
                    });
                Shell?.Dispatcher.BeginInvoke(() =>
                {
                    if (Downloads.TryGetValue(taskId, out var task))
                    {
                        task.Label = done > 0 ? $"已补全 {done} 个文件" : "修复完成";
                        task.Status = "done"; task.Phase = "done";
                        OnTaskChanged?.Invoke(taskId);
                        _ = Task.Delay(2500).ContinueWith(_ => Shell?.Dispatcher.BeginInvoke(() => Downloads.Remove(taskId)));
                    }
                });
                tcs.SetResult(done);
            }
            catch (Exception err)
            {
                Shell?.Dispatcher.BeginInvoke(() =>
                {
                    if (Downloads.TryGetValue(taskId, out var task))
                    {
                        task.Label = "修复失败：" + err.Message;
                        task.Status = "error"; task.Phase = "error";
                        OnTaskChanged?.Invoke(taskId);
                    }
                });
                tcs.SetException(err);
            }
        }, token);
        return tcs.Task;
    }

    /* ---------------- 2.1 新增：自更新后台检查 ---------------- */
    private static async Task TryAutoUpdateAsync()
    {
        if (!Store.Data.checkUpdateOnStartup) return;
        try
        {
            var info = await UpdateService.CheckAsync(CancellationToken.None);
            if (info.Available)
            {
                Shell?.Dispatcher.BeginInvoke(() => Shell?.Toast(
                    $"发现新版本 {info.LatestVersion}（当前 {info.CurrentVersion}），可在“更多”页面手动更新",
                    "warn"));
            }
        }
        catch (Exception err)
        {
            AppendLog("debug", $"[启动器] 更新检查异常：{err.Message}");
        }
    }

    /* ---------------- 2.1 新增：模组更新检测 ---------------- */
    private static async Task RefreshModUpdatesAsync()
    {
        if (Store.Data.installedMods.Count == 0) return;
        var summary = SelectedVersion;
        if (summary == null) return;
        try
        {
            var mcVersion = summary.InheritsFrom != null && summary.InheritsFrom != "" ? summary.InheritsFrom : summary.Id;
            foreach (var mod in Store.Data.installedMods.Where(m => !string.IsNullOrEmpty(m.projectId)).Take(8))
            {
                var latest = await Modrinth.GetLatestVersionAsync(mod.projectId, mcVersion, ModrinthService.LoaderKey(summary.Loader), CancellationToken.None);
                if (!string.IsNullOrEmpty(latest) && latest != mod.versionId)
                {
                    Shell?.Dispatcher.BeginInvoke(() => Shell?.Toast(
                        $"模组 {mod.title} 有新版本（当前 {mod.versionId}）",
                        "warn"));
                }
            }
        }
        catch
        {
            // 忽略模组更新检测网络错误
        }
    }

    /* ---------------- 2.1 新增：暂停 / 恢复下载 ---------------- */
    public static IEnumerable<string> PauseAllDownloads()
    {
        var keys = InstallCancels.Keys.ToArray();
        foreach (var key in keys)
        {
            if (InstallCancels.TryGetValue(key, out var cts))
            {
                try { cts.Cancel(); } catch { }
            }
        }
        return keys;
    }

    /* ---------------- 2.2 新增：版本导出 ---------------- */
    public static async Task<long> ExportVersionAsync(string versionId, string outZip, bool offlineMode,
        IProgress<ExportService.ExportProgress>? progress = null)
    {
        var taskId = "export-" + Guid.NewGuid().ToString("N");
        // 先塞占位
        Shell?.Dispatcher.BeginInvoke(() =>
        {
            Downloads[taskId] = new DownloadTask
            {
                TaskId = taskId, Id = versionId, Kind = "export",
                Label = "准备导出…", Phase = "start", Done = 0, Total = 1, Status = "running"
            };
            Shell?.OnDownloadProgress(taskId);
        });

        long bytes = 0;
        await ExportService.ExportAsync(Store.GameDir, versionId, outZip,
            offlineMode ? ExportService.ExportMode.Offline : ExportService.ExportMode.Minimal,
            CancellationToken.None, p =>
            {
                bytes = p.Done;
                progress?.Report(p);
                AppendLog("info", $"[导出] {p.Stage}");
                // 桥接进度
                Shell?.Dispatcher.BeginInvoke(() =>
                {
                    if (Downloads.TryGetValue(taskId, out var t))
                    {
                        t.Label = p.Stage;
                        t.Done = p.Done;
                        t.Total = Math.Max(1, p.Total);
                        t.Phase = t.Done >= t.Total ? "done" : "exporting";
                        Shell?.OnDownloadProgress(taskId);
                        OnTaskChanged?.Invoke(taskId);
                    }
                });
            });
        var info = new FileInfo(outZip);
        AppendLog("info", $"[导出] 完成：{info.FullName}（{Fmt.Size(info.Length)}）");

        // 收尾
        Shell?.Dispatcher.BeginInvoke(() =>
        {
            if (Downloads.TryGetValue(taskId, out var t))
            {
                t.Label = "导出完成";
                t.Status = "done";
                t.Phase = "done";
                Shell?.Toast($"已导出 {versionId}");
                OnTaskChanged?.Invoke(taskId);
                _ = Task.Delay(2000).ContinueWith(_ => Shell?.Dispatcher.BeginInvoke(() => Downloads.Remove(taskId)));
            }
        });
        return info.Length;
    }

    public static async Task<ExportService.ImportResult> ImportVersionAsync(string zipPath,
        IProgress<ExportService.ExportProgress>? progress = null)
    {
        return await ImportAnyAsync(zipPath, progress);
    }

    /* ---------------- 2.2 统一导入入口：嗅探 zip 内容路由到正确服务 ---------------- */
    public static async Task<ExportService.ImportResult> ImportAnyAsync(string zipPath,
        IProgress<ExportService.ExportProgress>? progress = null)
    {
        // 先嗅探 zip 顶层文件决定格式：
        //   modrinth.index.json     → Modrinth mrpack（走 ModpackService）
        //   manifest.json + minecraft.files → CurseForge（走 ModpackService）
        //   manifest.json + zclExport  → ZCL 离线/最小导出包（走 ExportService）
        //   只有 mods/config/…     → 通用整合包（走 ModpackService）
        string kind = "generic";
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var names = archive.Entries.Select(e => e.FullName).ToList();
            if (names.Any(n => n.EndsWith("modrinth.index.json"))) kind = "mrpack";
            else if (names.Any(n => n.EndsWith("manifest.json")))
            {
                var manifestEntry = archive.Entries.First(e => e.FullName.EndsWith("manifest.json"));
                using var sr = new StreamReader(manifestEntry.Open());
                var content = sr.ReadToEnd();
                if (content.Contains("zclExport") && content.Contains("\"mode\"")) kind = "zcl";
                else if (content.Contains("minecraft") && content.Contains("files")) kind = "curseforge";
                else kind = "curseforge"; // 当成通用 CurseForge
            }
        }
        catch
        {
            // 打不开当普通 zip
            kind = "generic";
        }

        if (kind == "zcl")
        {
            // 也先塞占位 DownloadTask 让 UI 有东西可显示
            var zclTaskId = "import-" + Guid.NewGuid().ToString("N");
            Shell?.Dispatcher.BeginInvoke(() =>
            {
                Downloads[zclTaskId] = new DownloadTask
                {
                    TaskId = zclTaskId,
                    Id = "读取导入包…",
                    Kind = "import",
                    Label = "准备导入…",
                    Phase = "extract",
                    Done = 0, Total = 1, Status = "running"
                };
                Shell?.OnDownloadProgress(zclTaskId);
            });
            try
            {
                var zresult = await ExportService.ImportAsync(Store.GameDir, zipPath, CancellationToken.None,
                    p =>
                    {
                        // 同时桥接到 Downloads
                        Shell?.Dispatcher.BeginInvoke(() =>
                        {
                            if (Downloads.TryGetValue(zclTaskId, out var t))
                            {
                                t.Label = p.Stage;
                                if (p.Total > 0) t.Done = p.Done;
                                if (p.Total > 0) t.Total = p.Total;
                                if (p.Stage.Contains("完成")) { t.Status = "done"; t.Phase = "done"; }
                                Shell?.OnDownloadProgress(zclTaskId);
                                OnTaskChanged?.Invoke(zclTaskId);
                            }
                        });
                        progress?.Report(p);
                    });
                Shell?.Dispatcher.BeginInvoke(() =>
                {
                    if (Downloads.TryGetValue(zclTaskId, out var t))
                    {
                        t.Label = "导入完成";
                        t.Status = "done"; t.Phase = "done";
                        OnTaskChanged?.Invoke(zclTaskId);
                        _ = Task.Delay(2500).ContinueWith(_ => Shell?.Dispatcher.BeginInvoke(() => Downloads.Remove(zclTaskId)));
                    }
                });
                return zresult;
            }
            catch (Exception err)
            {
                Shell?.Dispatcher.BeginInvoke(() =>
                {
                    if (Downloads.TryGetValue(zclTaskId, out var t)) { t.Label = "导入失败：" + err.Message; t.Status = "error"; t.Phase = "error"; OnTaskChanged?.Invoke(zclTaskId); }
                });
                throw;
            }
        }

        // mrpack / curseforge / generic 都走 ModpackService
        var taskId = "import-" + Guid.NewGuid().ToString("N");
        // 先塞一个占位 DownloadTask 让 UI 有东西可显示
        Shell?.Dispatcher.BeginInvoke(() =>
        {
            Downloads[taskId] = new DownloadTask
            {
                TaskId = taskId,
                Id = "解析中…",
                Kind = "import",
                Label = "正在读取整合包…",
                Phase = "extract",
                Done = 0,
                Total = 1,
                Status = "running"
            };
            Shell?.OnDownloadProgress(taskId);
        });
        var mresult = new ModpackService.ImportResult { Ok = false };
        try
        {
            mresult = await ModpackService.ImportAsync(Store.GameDir, zipPath, CancellationToken.None,
                line => AppendLog("info", $"[导入] {line}"),
                p =>
                {
                    // 桥接到下载任务池
                    UpdateImportTask(taskId, p);
                    progress?.Report(new ExportService.ExportProgress
                    {
                        Stage = $"{p.Stage}",
                        Done = (long)p.Done,
                        Total = (long)p.Total,
                    });
                });
        }
        catch (Exception err)
        {
            AppendLog("error", $"[导入] 异常：{err.Message}");
            mresult.Ok = false;
            mresult.Message = err.Message;
        }
        // 清理/收尾任务
        Shell?.Dispatcher.BeginInvoke(() =>
        {
            if (Downloads.TryGetValue(taskId, out var task))
            {
                task.Status = mresult.Ok ? "done" : "error";
                task.Label = mresult.Ok ? "导入完成" : $"导入失败：{mresult.Message}";
                task.Phase = mresult.Ok ? "done" : "error";
                if (mresult.Ok && !string.IsNullOrEmpty(mresult.VersionId))
                {
                    task.Id = mresult.VersionId;
                    Shell?.Toast($"已导入 {mresult.VersionId}");
                }
                // 2 秒后清理任务
                _ = Task.Delay(2000).ContinueWith(_ =>
                {
                    Shell?.Dispatcher.BeginInvoke(() => Downloads.Remove(taskId));
                });
            }
        });
        if (mresult.Ok) _ = RefreshVersionsAsync();
        return new ExportService.ImportResult
        {
            Ok = mresult.Ok,
            VersionId = mresult.VersionId,
            Message = mresult.Message,
        };
    }

    /* ---------------- 2.1 新增：手动完整性修复（UI 入口） ---------------- */
    public static async Task<int> RunIntegrityRepairAsync(string versionId)
    {
        return await RepairWithTaskAsync(versionId, CancellationToken.None);
    }

    /* ---------------- 2.1 新增：整合包导入（UI 入口） ---------------- */
    public static async Task<ModpackService.ImportResult> ImportModpackAsync(string zipPath,
        Action<string>? onLog = null)
    {
        onLog ??= line => AppendLog("info", line);
        using var cts = new CancellationTokenSource();
        var result = await ModpackService.ImportAsync(Store.GameDir, zipPath, cts.Token, onLog);
        await RefreshVersionsAsync();
        return result;
    }

    /* ---------------- 2.1 新增：手动检查更新 ---------------- */
    public static async Task<UpdateService.UpdateInfo> CheckUpdateNowAsync() => await UpdateService.CheckAsync(CancellationToken.None);

    /* ---------------- 2.1 新增：应用更新 ---------------- */
    public static async Task<bool> ApplyUpdateAsync(UpdateService.UpdateInfo info)
    {
        return await UpdateService.DownloadAndApplyAsync(info, CancellationToken.None,
            (done, total) => Shell?.Dispatcher.BeginInvoke(() => Shell?.Toast($"下载更新 {done}/{total}")));
    }

    /* ---------------- 2.1 新增：版本克隆 ---------------- */
    public static string CloneVersion(string sourceId, string newId)
    {
        var root = Store.GameDir;
        var src = VersionService.VersionDir(root, sourceId);
        var dst = VersionService.VersionDir(root, newId);
        if (!Directory.Exists(src)) throw new Exception($"源版本不存在：{sourceId}");
        if (Directory.Exists(dst)) throw new Exception($"目标版本已存在：{newId}");

        Directory.CreateDirectory(dst);
        // 复制版本目录内容：mods/config/resourcepacks/saves 等（不复制 .jar 和 .zcl-installed 标记）
        foreach (var item in Directory.GetFileSystemEntries(src))
        {
            var name = Path.GetFileName(item);
            if (name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.StartsWith(".zcl-installed")) continue;
            if (Directory.Exists(item)) Directory.CreateDirectory(Path.Combine(dst, name));
        }
        foreach (var dirName in new[] { "mods", "config", "resourcepacks", "shaderpacks", "saves" })
        {
            var srcDir = Path.Combine(src, dirName);
            var dstDir = Path.Combine(dst, dirName);
            if (Directory.Exists(srcDir)) CopyTree(srcDir, dstDir);
        }
        // 生成 version.json：inheritsFrom = sourceId，loader 沿用 source
        var srcJsonPath = Path.Combine(src, $"{sourceId}.json");
        var newJsonPath = Path.Combine(dst, $"{newId}.json");
        string inheritsFrom = sourceId, loader = "";
        if (File.Exists(srcJsonPath))
        {
            var node = JsonNode.Parse(File.ReadAllText(srcJsonPath)) as JsonObject;
            if (node != null)
            {
                inheritsFrom = node["inheritsFrom"]?.GetValue<string>() ?? sourceId;
                loader = node["loader"]?.GetValue<string>() ?? "";
            }
        }
        var cloneJson = new JsonObject
        {
            ["id"] = newId,
            ["type"] = "custom",
            ["inheritsFrom"] = inheritsFrom,
            ["time"] = DateTimeOffset.Now.ToString("O"),
            ["releaseTime"] = DateTimeOffset.Now.ToString("O"),
            ["source"] = "clone",
        };
        if (!string.IsNullOrEmpty(loader)) cloneJson["loader"] = loader;
        File.WriteAllText(newJsonPath, cloneJson.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

        _ = RefreshVersionsAsync();
        return newId;
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            try { File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true); } catch { }
        }
        foreach (var dir in Directory.GetDirectories(from))
        {
            CopyTree(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }

    /* ---------------- 2.1 新增：游戏语言设置 ---------------- */
    public static void SetGameLanguage(string language)
    {
        var options = Path.Combine(Store.GameDir, "options.txt");
        if (!File.Exists(options)) Directory.CreateDirectory(Path.GetDirectoryName(options)!);
        var dict = new Dictionary<string, string>();
        if (File.Exists(options))
        {
            foreach (var line in File.ReadAllLines(options))
            {
                var idx = line.IndexOf(':');
                if (idx <= 0) continue;
                var key = line[..idx];
                var val = line[(idx + 1)..];
                dict[key] = val;
            }
        }
        dict["lang"] = language;
        var lines = dict.Select(kv => $"{kv.Key}:{kv.Value}").ToList();
        File.WriteAllLines(options, lines);
    }
}
