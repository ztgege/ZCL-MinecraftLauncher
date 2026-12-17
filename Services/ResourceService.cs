using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace ZCL.Services;

/// <summary>版本隔离的资源（资源包 / 地图 / 模组）管理</summary>
public static class ResourceService
{
    private sealed record KindConfig(string Dir, string Mode, string[]? Exts);

    private static readonly Dictionary<string, KindConfig> Kinds = new()
    {
        ["resourcepacks"] = new KindConfig("resourcepacks", "file", new[] { ".zip" }),
        ["saves"] = new KindConfig("saves", "dir", null),
        ["mods"] = new KindConfig("mods", "file", new[] { ".jar" }),
    };

    private static readonly Dictionary<string, ImageSource?> IconCache = new();
    private static readonly object IconLock = new();

    private static KindConfig Config(string kind)
        => Kinds.TryGetValue(kind, out var cfg) ? cfg : throw new Exception("未知的资源类型");

    public static string KindDir(string baseDir, string kind) => Path.Combine(baseDir, Config(kind).Dir);

    private static string SafeJoin(string dir, string name)
    {
        var basePath = Path.GetFullPath(dir);
        var target = Path.GetFullPath(Path.Combine(dir, name));
        if (target != basePath && !target.StartsWith(basePath + Path.DirectorySeparatorChar))
            throw new Exception("非法的文件路径");
        return target;
    }

    private static bool IsDisabled(string name) => Regex.IsMatch(name, "\\.disabled$", RegexOptions.IgnoreCase);

    private static long DirSize(string dir, int depth = 2)
    {
        long total = 0;
        try
        {
            foreach (var file in Directory.GetFiles(dir))
            {
                try { total += new FileInfo(file).Length; } catch { }
            }
            if (depth > 1)
            {
                foreach (var sub in Directory.GetDirectories(dir)) total += DirSize(sub, depth - 1);
            }
        }
        catch
        {
            return 0;
        }
        return total;
    }

    private static ImageSource? FromBytes(byte[] data)
    {
        if (data.Length == 0 || data.Length > 64 * 1024) return null;
        return ImageCache.FromBytes(data);
    }

    private static ImageSource? ZipIcon(string file, string[] candidates)
    {
        try
        {
            using var archive = ZipFile.OpenRead(file);
            foreach (var want in candidates)
            {
                var lower = want.ToLowerInvariant();
                var hit = archive.Entries.FirstOrDefault(e => e.Name.Length > 0 &&
                    e.FullName.ToLowerInvariant() == lower)
                    ?? archive.Entries.FirstOrDefault(e => e.Name.Length > 0 &&
                    e.FullName.ToLowerInvariant().EndsWith("/" + lower));
                if (hit == null) continue;
                using var stream = hit.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return FromBytes(memory.ToArray());
            }
        }
        catch
        {
            // 压缩包损坏
        }
        return null;
    }

    private static ImageSource? ModIcon(string file)
    {
        try
        {
            using var archive = ZipFile.OpenRead(file);
            foreach (var meta in new[] { "fabric.mod.json", "quilt.mod.json" })
            {
                var entry = archive.Entries.FirstOrDefault(e => e.FullName == meta);
                if (entry == null) continue;
                using var reader = new StreamReader(entry.Open());
                var json = JsonNode.Parse(reader.ReadToEnd()) as JsonObject;
                var icon = json?["icon"];
                string? rel = null;
                if (icon is JsonValue value) rel = value.GetValue<string>();
                else if (icon is JsonObject obj) rel = obj.Select(p => p.Value?.GetValue<string>()).FirstOrDefault(v => v != null);
                if (string.IsNullOrEmpty(rel) || Regex.IsMatch(rel!, "^https?:")) continue;
                var hit = archive.Entries.FirstOrDefault(e => e.FullName == rel);
                if (hit == null) continue;
                using var stream = hit.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return FromBytes(memory.ToArray());
            }
            var toml = archive.Entries.FirstOrDefault(e => Regex.IsMatch(e.FullName, "META-INF/mods\\.toml$", RegexOptions.IgnoreCase));
            if (toml != null)
            {
                using var reader = new StreamReader(toml.Open());
                var text = reader.ReadToEnd();
                var match = Regex.Match(text, "logoFile\\s*=\\s*\"([^\"]+)\"");
                if (match.Success)
                {
                    var hit = archive.Entries.FirstOrDefault(e => e.FullName == match.Groups[1].Value);
                    if (hit != null)
                    {
                        using var stream = hit.Open();
                        using var memory = new MemoryStream();
                        stream.CopyTo(memory);
                        return FromBytes(memory.ToArray());
                    }
                }
            }
        }
        catch
        {
            // 模组包解析失败
        }
        return null;
    }

    private static ImageSource? ItemIcon(string kind, string full, bool isDir)
    {
        try
        {
            switch (kind)
            {
                case "resourcepacks":
                    return ZipIcon(full, new[] { "pack.png", "pack.jpg" });
                case "mods":
                    return ModIcon(full);
                case "saves":
                    if (isDir)
                    {
                        var icon = Path.Combine(full, "icon.png");
                        if (File.Exists(icon)) return FromBytes(File.ReadAllBytes(icon));
                    }
                    break;
            }
        }
        catch
        {
            // 图标读取失败
        }
        return null;
    }

    public static List<ResourceItem> List(string baseDir, string kind)
    {
        var cfg = Config(kind);
        var dir = KindDir(baseDir, kind);
        Directory.CreateDirectory(dir);
        var items = new List<ResourceItem>();
        foreach (var entry in Directory.GetFileSystemEntries(dir))
        {
            var name = Path.GetFileName(entry);
            if (name.StartsWith('.')) continue;
            // 未下完的临时文件（.part / .segN / .disabled.part）不作为资源显示
            if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(name, "\\.seg\\d+$", RegexOptions.IgnoreCase)) continue;
            FileSystemInfo info = Directory.Exists(entry) ? new DirectoryInfo(entry) : new FileInfo(entry);
            var isDir = Directory.Exists(entry);
            if (cfg.Mode == "file" && isDir) continue;
            if (cfg.Mode == "dir" && !isDir) continue;
            var cacheKey = $"{entry}|{info.LastWriteTimeUtc.Ticks}";
            ImageSource? icon;
            lock (IconLock)
            {
                IconCache.TryGetValue(cacheKey, out icon);
            }
            if (icon == null)
            {
                icon = ItemIcon(kind, entry, isDir);
                lock (IconLock)
                {
                    if (IconCache.Count > 800) IconCache.Clear();
                    IconCache[cacheKey] = icon;
                }
            }
            items.Add(new ResourceItem
            {
                Name = name,
                Label = Regex.Replace(name, "\\.disabled$", "", RegexOptions.IgnoreCase),
                Disabled = IsDisabled(name),
                Size = isDir ? DirSize(entry) : new FileInfo(entry).Length,
                MTime = new DateTimeOffset(info.LastWriteTime).ToUnixTimeMilliseconds(),
                Icon = icon,
            });
        }

        /* 2.1：给 mods 列表填充 jar 元数据（modId + version） */
        if (kind == "mods")
        {
            foreach (var item in items.Where(i => !i.Disabled))
            {
                var full = KindDir(baseDir, "mods");
                if (!File.Exists(Path.Combine(full, item.Name))) continue;
                try
                {
                    using var archive = ZipFile.OpenRead(Path.Combine(full, item.Name));
                    /* Fabric / Quilt：fabric.mod.json */
                    var fabric = archive.Entries.FirstOrDefault(e => e.FullName == "fabric.mod.json");
                    if (fabric != null)
                    {
                        using var sr = new StreamReader(fabric.Open());
                        var json = JsonNode.Parse(sr.ReadToEnd()) as JsonObject;
                        item.Label = json?["name"]?.GetValue<string>() ?? item.Label;
                        item.CurrentVersionId = json?["version"]?.GetValue<string>() ?? "";
                        item.ProjectId = json?["icon"]?.GetValue<string>()?.Split('/').FirstOrDefault() ?? "";
                        // Modrinth 的 slug 一般等于 modId
                        var modId = json?["modId"]?.GetValue<string>() ?? "";
                        if (!string.IsNullOrEmpty(modId)) item.ProjectId = modId;
                        continue;
                    }
                    /* Forge 1.13+：META-INF/mods.toml */
                    var toml = archive.Entries.FirstOrDefault(e =>
                        Regex.IsMatch(e.FullName, "META-INF/mods\\.toml$", RegexOptions.IgnoreCase));
                    if (toml != null)
                    {
                        using var sr = new StreamReader(toml.Open());
                        var text = sr.ReadToEnd();
                        var modIdM = Regex.Match(text, "modId\\s*=\\s*\"([^\"]+)\"");
                        var versionM = Regex.Match(text, "version\\s*=\\s*\"([^\"]+)\"");
                        var nameM = Regex.Match(text, "displayName\\s*=\\s*\"([^\"]+)\"");
                        if (modIdM.Success) item.ProjectId = modIdM.Groups[1].Value;
                        if (versionM.Success) item.CurrentVersionId = versionM.Groups[1].Value;
                        if (nameM.Success) item.Label = nameM.Groups[1].Value;
                    }
                }
                catch { /* jar 损坏 */ }
            }
        }
        return items
            .OrderBy(i => i.Disabled ? 1 : 0)
            .ThenBy(i => i.Label, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), true))
            .ToList();
    }

    public static string Toggle(string baseDir, string kind, string name)
    {
        var dir = KindDir(baseDir, kind);
        var from = SafeJoin(dir, name);
        if (!File.Exists(from) && !Directory.Exists(from)) throw new Exception("文件不存在");
        var disabled = IsDisabled(name);
        var targetName = disabled ? Regex.Replace(name, "\\.disabled$", "", RegexOptions.IgnoreCase) : name + ".disabled";
        var to = SafeJoin(dir, targetName);
        if (File.Exists(to) || Directory.Exists(to)) throw new Exception("目标文件已存在");
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
        return targetName;
    }

    public static void Remove(string baseDir, string kind, string name)
    {
        var dir = KindDir(baseDir, kind);
        var target = SafeJoin(dir, name);
        if (!File.Exists(target) && !Directory.Exists(target)) throw new Exception("文件不存在");
        if (Directory.Exists(target)) Directory.Delete(target, true);
        else File.Delete(target);
    }

    private static string UniqueName(string dir, string fileName)
    {
        var ext = Path.GetExtension(fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var name = fileName;
        var index = 1;
        while (File.Exists(Path.Combine(dir, name)) || Directory.Exists(Path.Combine(dir, name)))
        {
            name = $"{stem} ({index}){ext}";
            index += 1;
        }
        return name;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        }
        foreach (var dir in Directory.GetDirectories(source))
        {
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    public static int ImportFiles(string baseDir, string kind, IEnumerable<string> paths)
    {
        var cfg = Config(kind);
        var dir = KindDir(baseDir, kind);
        Directory.CreateDirectory(dir);
        var count = 0;
        foreach (var source in paths)
        {
            if (cfg.Mode == "file")
            {
                if (!File.Exists(source)) continue;
                if (cfg.Exts != null && !cfg.Exts.Contains(Path.GetExtension(source).ToLowerInvariant())) continue;
                File.Copy(source, Path.Combine(dir, UniqueName(dir, Path.GetFileName(source))), true);
            }
            else
            {
                if (!Directory.Exists(source)) continue;
                CopyDirectory(source, Path.Combine(dir, UniqueName(dir, Path.GetFileName(source))));
            }
            count += 1;
        }
        return count;
    }
}
