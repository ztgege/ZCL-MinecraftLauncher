using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;

namespace ZCL.Services;

/// <summary>启动器自更新：查 GitHub Releases → 下载 exe → 覆盖自身</summary>
public static class UpdateService
{
    private const string Owner = "ZCL-MC"; // TODO: 替换为实际仓库
    private const string Repo = "ZCL";
    private const string ReleasesApi = $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";

    public sealed class UpdateInfo
    {
        public bool Available { get; set; }
        public string LatestVersion { get; set; } = "";
        public string CurrentVersion { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string ReleaseNotes { get; set; } = "";
        public string Error { get; set; } = "";
    }

    public static string CurrentVersion => "2.1.0";

    public static async Task<UpdateInfo> CheckAsync(CancellationToken token)
    {
        var info = new UpdateInfo { CurrentVersion = CurrentVersion };
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(15000);
            using var res = await Net.Client.GetAsync(ReleasesApi, cts.Token);
            if (!res.IsSuccessStatusCode)
            {
                info.Error = $"更新检查失败 HTTP {(int)res.StatusCode}";
                return info;
            }
            var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(cts.Token)) as JsonObject;
            if (json == null) { info.Error = "返回内容无法解析"; return info; }
            var tag = json["tag_name"]?.GetValue<string>() ?? "";
            info.LatestVersion = tag.TrimStart('v');
            info.ReleaseNotes = json["body"]?.GetValue<string>() ?? "";
            var assets = json["assets"] as JsonArray ?? new JsonArray();
            // 优先取 win-x64 自包含单文件 exe
            foreach (var asset in assets)
            {
                if (asset is not JsonObject a) continue;
                var name = a["name"]?.GetValue<string>() ?? "";
                if (name.Contains("ZCL") && name.Contains("win-x64"))
                {
                    info.DownloadUrl = a["browser_download_url"]?.GetValue<string>() ?? "";
                    break;
                }
            }
            if (string.IsNullOrEmpty(info.DownloadUrl) && assets.Count > 0)
                info.DownloadUrl = assets[0]?["browser_download_url"]?.GetValue<string>() ?? "";
            info.Available = CompareVersions(info.LatestVersion, CurrentVersion) > 0;
        }
        catch (Exception err)
        {
            info.Error = err.Message;
        }
        return info;
    }

    /// <summary>下载新 exe 到 cache/update/ZCL.new.exe，覆盖自身</summary>
    public static async Task<bool> DownloadAndApplyAsync(UpdateInfo info, CancellationToken token,
        Action<long, long>? progress = null)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.UpdateDir);
            var currentExe = Process.GetCurrentProcess().MainModule?.FileName ?? AppContext.BaseDirectory.TrimEnd('\\', '/') + "\\ZCL.exe";
            var newExe = Path.Combine(AppPaths.UpdateDir, "ZCL.new.exe");
            await Net.DownloadFileAsync(new[] { info.DownloadUrl }, newExe, token, progress);

            // 写一个 bat，等当前 exe 退出后覆盖并重启
            var batPath = Path.Combine(AppPaths.UpdateDir, "apply_update.bat");
            var tmp = Path.Combine(AppPaths.UpdateDir, "ZCL.tmp.exe");
            var dir = Path.GetDirectoryName(currentExe) ?? "";
            await File.WriteAllTextAsync(batPath, $@"
@echo off
chcp 65001 > nul
echo 等待启动器退出...
timeout /t 2 /nobreak > nul
if exist ""{currentExe}"" del /f /q ""{currentExe}""
if exist ""{newExe}"" move /y ""{newExe}"" ""{currentExe}""
start """" ""{currentExe}""
del ""%~f0""
", token);
            return true;
        }
        catch { return false; }
    }

    public static int CompareVersions(string a, string b)
    {
        var pa = a.Split('.').Select(n => int.TryParse(n, out var v) ? v : 0).ToArray();
        var pb = b.Split('.').Select(n => int.TryParse(n, out var v) ? v : 0).ToArray();
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var diff = (i < pa.Length ? pa[i] : 0) - (i < pb.Length ? pb[i] : 0);
            if (diff != 0) return diff > 0 ? 1 : -1;
        }
        return 0;
    }
}
