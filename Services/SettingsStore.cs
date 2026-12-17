using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZCL.Services;

public static class AppPaths
{
    /// <summary>便携化运行目录：单文件/目录版取 exe 所在目录</summary>
    public static string RuntimeDir { get; } = ResolveRuntimeDir();

    private static string ResolveRuntimeDir()
    {
        // 单文件自包含 exe 下 AppContext.BaseDirectory 会是临时解压目录，优先用 exe 所在目录
        try
        {
            var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrEmpty(exe))
            {
                var exeDir = Path.GetDirectoryName(exe);
                if (!string.IsNullOrEmpty(exeDir)) return exeDir;
            }
        }
        catch { }
        var portable = Environment.GetEnvironmentVariable("PORTABLE_EXECUTABLE_DIR");
        if (!string.IsNullOrEmpty(portable)) return portable;
        return AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    }

    public static string GameDirDefault => Path.Combine(RuntimeDir, ".minecraft");
    public static string SettingsFile => Path.Combine(RuntimeDir, "settings.json");
    public static string CacheDir => Path.Combine(RuntimeDir, "cache");
    public static string UpdateDir => Path.Combine(CacheDir, "update");
    public static string UserDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZCL");
    public static string LogDir => Path.Combine(RuntimeDir, "logs");
    public static string LogFile => Path.Combine(LogDir, "launcher.log");
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public Settings Data { get; private set; } = new();
    public string FilePath { get; private set; } = AppPaths.SettingsFile;
    private readonly string _fallbackFile = Path.Combine(AppPaths.UserDataDir, "settings.json");

    public SettingsStore()
    {
        MigrateLegacySettings();
        Load();
        FirstRunBootstrap();
    }

    /// <summary>新版本首次运行时：让 gameDir fallback 到 exe 所在目录的 .minecraft</summary>
    private void FirstRunBootstrap()
    {
        // 2.1.0 起引入这个标记
        const string marker = "2.1.0-portable";
        if (Data._bootstrapMarker == marker) return;
        Data._bootstrapMarker = marker;
        // 强制清空 gameDir（别用旧 PCL2 的 AppData 路径）
        if (!string.IsNullOrEmpty(Data.gameDir))
        {
            // 只有当它明显不是当前 RuntimeDir 下的路径时才重置
            var currentMc = AppPaths.GameDirDefault;
            if (!string.Equals(Path.GetFullPath(Data.gameDir), Path.GetFullPath(currentMc), StringComparison.OrdinalIgnoreCase))
            {
                Data.gameDir = "";
            }
        }
        Save();
    }

    private void MigrateLegacySettings()
    {
        try
        {
            if (File.Exists(FilePath)) return;
            var candidates = new[]
            {
                _fallbackFile,
                Path.Combine(AppPaths.UserDataDir, "settings.json"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Plain Craft Launcher 2", "settings.json"),
            };
            foreach (var candidate in candidates)
            {
                if (!File.Exists(candidate)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.Copy(candidate, FilePath, true);
                break;
            }
        }
        catch
        {
            // 迁移失败时按全新配置启动
        }
    }

    public void Load()
    {
        try
        {
            var raw = File.ReadAllText(FilePath);
            var parsed = JsonSerializer.Deserialize<Settings>(raw, JsonOptions);
            if (parsed == null) return;
            parsed.account ??= new Account();
            parsed.lastPlayed ??= new Dictionary<string, long>();
            parsed.pendingDownloads ??= new List<PendingDownload>();
            parsed.pendingMods ??= new List<PendingMod>();
            parsed.uiState ??= new UiState();
            parsed.windowBounds ??= new WindowBounds();
            parsed.installedMods ??= new List<ModRecord>();
            Data = parsed;
        }
        catch
        {
            Data = new Settings();
        }
    }

    public void Save()
    {
        var json = JsonSerializer.Serialize(Data, JsonOptions);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            AtomicWrite(FilePath, json);
        }
        catch
        {
            try
            {
                FilePath = _fallbackFile;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                AtomicWrite(FilePath, json);
            }
            catch
            {
                // 忽略保存失败
            }
        }
    }

    /// <summary>原子写入：先写临时文件，再覆盖目标（避免写一半崩溃丢配置）</summary>
    private static void AtomicWrite(string target, string content)
    {
        var tmp = target + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, target, true);
    }

    /// <summary>清理孤儿 .part / .segN 文件，避免每次启动触发无意义重试</summary>
    public static void CleanupOrphanParts()
    {
        try
        {
            var root = string.IsNullOrEmpty(App.Store?.GameDir) ? AppPaths.GameDirDefault : App.Store.GameDir;
            // 下载器留下的 .part 只放在 cache 或版本目录里，不影响游戏运行
            foreach (var part in Directory.EnumerateFiles(root, "*.part", SearchOption.AllDirectories))
            {
                try { File.Delete(part); } catch { }
            }
            foreach (var seg in Directory.EnumerateFiles(root, "*.seg*", SearchOption.AllDirectories))
            {
                try { File.Delete(seg); } catch { }
            }
        }
        catch
        {
            // 忽略清理失败
        }
    }

    /// <summary>日志滚动：超过 5MB 时把当前 log 改名成 .bak，保留 3 份</summary>
    public static void RotateLog()
    {
        try
        {
            if (!File.Exists(AppPaths.LogFile)) return;
            var info = new FileInfo(AppPaths.LogFile);
            if (info.Length < 5 * 1024 * 1024) return;

            for (var i = 2; i >= 1; i--)
            {
                var src = $"{AppPaths.LogFile}.bak{i}";
                var dst = $"{AppPaths.LogFile}.bak{i + 1}";
                if (File.Exists(src))
                {
                    if (File.Exists(dst)) File.Delete(dst);
                    File.Move(src, dst);
                }
            }
            if (File.Exists($"{AppPaths.LogFile}.bak3")) File.Delete($"{AppPaths.LogFile}.bak3");
            File.Move(AppPaths.LogFile, $"{AppPaths.LogFile}.bak1");
        }
        catch
        {
            // 忽略日志滚动失败
        }
    }

    public string GameDir
    {
        get => string.IsNullOrEmpty(Data.gameDir) ? AppPaths.GameDirDefault : Data.gameDir;
        set
        {
            Data.gameDir = value;
            Save();
        }
    }
}
