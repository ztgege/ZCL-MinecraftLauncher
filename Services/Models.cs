using System.Text.Json.Serialization;

namespace ZCL.Services;

public sealed class Account
{
    public string type { get; set; } = "offline";
    public string name { get; set; } = "Steve";
    public string uuid { get; set; } = "";
    public string accessToken { get; set; } = "";
    public string refreshToken { get; set; } = "";
    public string xuid { get; set; } = "";
    public long expiresAt { get; set; }
}

public sealed class UiState
{
    public string page { get; set; } = "home";
    public string versionSearch { get; set; } = "";
    public string downloadTab { get; set; } = "game";
    public string downloadFilter { get; set; } = "release";
    public string downloadSearch { get; set; } = "";
}

public sealed class WindowBounds
{
    public double width { get; set; } = 1000;
    public double height { get; set; } = 620;
    public double? x { get; set; }
    public double? y { get; set; }
    public bool maximized { get; set; }
}

public sealed class PendingMod
{
    public string versionId { get; set; } = "";
    public string projectId { get; set; } = "";
    public string title { get; set; } = "";
}

public sealed class PendingDownload
{
    public string taskId { get; set; } = "";
    public string id { get; set; } = "";
    public string url { get; set; } = "";
    public string loaderType { get; set; } = "none";
    public string loaderVersion { get; set; } = "";
    public long startedAt { get; set; }
    public int attempts { get; set; }
}

public sealed class ModRecord
{
    public string projectId { get; set; } = "";
    public string versionId { get; set; } = "";
    public string title { get; set; } = "";
    public string slug { get; set; } = "";
    public string loader { get; set; } = "";
    public string mcVersion { get; set; } = "";
    public string installedFileName { get; set; } = "";
    public long installedAt { get; set; }
    public string iconUrl { get; set; } = "";
}

public sealed class Settings
{
    public string selectedVersion { get; set; } = "";
    public string gameDir { get; set; } = "";
    public string javaPath { get; set; } = "";
    public int memoryMin { get; set; } = 1024;
    public int memoryMax { get; set; } = 4096;
    public string jvmArgs { get; set; } = "";
    public string gameArgs { get; set; } = "";
    public bool fullscreen { get; set; }
    public int windowWidth { get; set; } = 1024;
    public int windowHeight { get; set; } = 576;
    public string theme { get; set; } = "pink";
    public string downloadSource { get; set; } = "official";
    public bool showGameLog { get; set; } = true;
    public string msaClientId { get; set; } = "";
    public Account account { get; set; } = new();
    public Dictionary<string, long> lastPlayed { get; set; } = new();
    public List<PendingDownload> pendingDownloads { get; set; } = new();
    public List<PendingMod> pendingMods { get; set; } = new();

    /// <summary>内部标记：用于识别是否已经执行过 2.1.0 首次启动修正</summary>
    public string _bootstrapMarker { get; set; } = "";
    public UiState uiState { get; set; } = new();
    public WindowBounds windowBounds { get; set; } = new();
    public Dictionary<string, string> versionJavaPaths { get; set; } = new();

    /* -------- 2.1 新增 -------- */
    public int downloadConcurrency { get; set; } = 24;
    public string gcPreset { get; set; } = "";
    public bool minimizeToTray { get; set; }
    public bool autoLaunch { get; set; }
    public List<ModRecord> installedMods { get; set; } = new();
    public string skinUrl { get; set; } = "";
    public string offlineSkinPath { get; set; } = "";
    public bool checkUpdateOnStartup { get; set; } = true;
    public bool skipIntegrityCheck { get; set; }
}

public sealed class VersionSummary
{    public string Id { get; set; } = "";
    public string Type { get; set; } = "release";
    public string TypeLabel { get; set; } = "正式版";
    public string Loader { get; set; } = "";
    public string LoaderVersion { get; set; } = "";
    public string ReleaseTime { get; set; } = "";
    public string InheritsFrom { get; set; } = "";
    public long LastPlayed { get; set; }
    public int JavaMajor { get; set; } = 8;
    public bool JarExists { get; set; }
    public string MainClass { get; set; } = "";
    public string Path { get; set; } = "";
}

public sealed class VersionDetail
{
    public string Id { get; set; } = "";
    public System.Text.Json.Nodes.JsonObject Json { get; set; } = new();
    public string Loader { get; set; } = "";
    public string LoaderVersion { get; set; } = "";
    public string Type { get; set; } = "release";
    public string TypeLabel { get; set; } = "正式版";
    public int JavaMajor { get; set; } = 8;
    public string AssetIndex { get; set; } = "legacy";
    public bool JarExists { get; set; }
}

public sealed class JavaInfo
{
    public string Path { get; set; } = "";
    public string Raw { get; set; } = "";
    public int Major { get; set; }
    public int Bits { get; set; } = 64;
    public string Vendor { get; set; } = "Java";
}

public sealed class ManifestEntry
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "release";
    public string ReleaseTime { get; set; } = "";
    public string Url { get; set; } = "";
}

public sealed class GameManifest
{
    public List<ManifestEntry> Versions { get; set; } = new();
    public string LatestRelease { get; set; } = "";
    public string LatestSnapshot { get; set; } = "";
}

/// <summary>安装/下载进度</summary>
public sealed class InstallProgress
{
    public string Phase { get; set; } = "";
    public string Label { get; set; } = "";
    public double Done { get; set; }
    public double Total { get; set; }
    public string? Id { get; set; }
    public double Percent { get; set; }

    public InstallProgress() { }

    public InstallProgress(string phase, string label, double done, double total)
    {
        Phase = phase;
        Label = label;
        Done = done;
        Total = total;
    }
}

public sealed class DownloadTask
{
    public string TaskId { get; set; } = "";
    public string Id { get; set; } = "";
    public string Label { get; set; } = "准备中…";
    public double Done { get; set; }
    public double Total { get; set; } = 1;
    public string Phase { get; set; } = "start";
    /// <summary>任务种类：install / import / mod / update</summary>
    public string Kind { get; set; } = "install";
    /// <summary>状态：running / done / error</summary>
    public string Status { get; set; } = "running";
}

public sealed class ModHit
{
    public string Id { get; set; } = "";
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public string Author { get; set; } = "";
    public long Downloads { get; set; }
    public List<string> Categories { get; set; } = new();
    public string LatestGameVersion { get; set; } = "";
}

public sealed class ModState
{
    public string Query { get; set; } = "";
    public string McVersion { get; set; } = "";
    public string Loader { get; set; } = "";
    public string VersionId { get; set; } = "";
    public List<ModHit> Hits { get; set; } = new();
    public long Total { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; } = 24;
    public bool Loading { get; set; }
    public string Error { get; set; } = "";
    public int Seq { get; set; }
}

public sealed class ModInstallTask
{
    public string ProjectId { get; set; } = "";
    public string Title { get; set; } = "";
    public string ParentTitle { get; set; } = "";
    public bool IsDependency { get; set; }
    public string Phase { get; set; } = "resolve";
    public double Done { get; set; }
    public double Total { get; set; }
    public double Percent { get; set; }
}

public sealed class ResourceItem
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Disabled { get; set; }
    public long Size { get; set; }
    public long MTime { get; set; }
    public System.Windows.Media.ImageSource? Icon { get; set; }
    public bool IsSelected { get; set; }

    /* 2.1：mods 专用元数据（从 fabric.mod.json / mods.toml 解析出来） */
    public string ProjectId { get; set; } = "";
    public string CurrentVersionId { get; set; } = "";
    public string LatestVersionId { get; set; } = "";
    public string LatestVersionLabel { get; set; } = "";
}
