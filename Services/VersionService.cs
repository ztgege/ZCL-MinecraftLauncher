using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZCL.Services;

/// <summary>版本扫描、JSON 继承合并、加载器识别</summary>
public static class VersionService
{
    public static JsonObject? ReadJson(string file)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    public static string VersionDir(string root, string id)
    {
        var name = id ?? "";
        if (name == "" || Regex.IsMatch(name, "[\\\\/:*?\"<>|]") || name.Contains(".."))
            throw new Exception("非法的版本标识");
        return Path.Combine(root, "versions", name);
    }

    public static string JsonPathOf(string root, string id) => Path.Combine(VersionDir(root, id), $"{id}.json");

    private static string LibKey(JsonNode lib)
    {
        var artifact = lib?["downloads"]?["artifact"];
        var path = artifact?["path"]?.GetValue<string>();
        if (!string.IsNullOrEmpty(path)) return path;
        return lib?["name"]?.GetValue<string>() ?? lib?.ToJsonString() ?? Guid.NewGuid().ToString();
    }

    private static JsonArray MergeLibraries(JsonArray? parent, JsonArray? child)
    {
        var result = new JsonArray();
        var map = new Dictionary<string, JsonNode?>();
        var order = new List<string>();
        foreach (var lib in parent ?? new JsonArray())
        {
            if (lib == null) continue;
            var key = LibKey(lib);
            if (!map.ContainsKey(key)) order.Add(key);
            map[key] = lib.DeepClone();
        }
        foreach (var lib in child ?? new JsonArray())
        {
            if (lib == null) continue;
            var key = LibKey(lib);
            if (!map.ContainsKey(key)) order.Add(key);
            map[key] = lib.DeepClone();
        }
        foreach (var key in order) result.Add(map[key]);
        return result;
    }

    private static JsonArray MergeArrays(JsonArray? a, JsonArray? b)
    {
        var result = new JsonArray();
        foreach (var item in a ?? new JsonArray()) result.Add(item?.DeepClone());
        foreach (var item in b ?? new JsonArray()) result.Add(item?.DeepClone());
        return result;
    }

    private static JsonObject MergeJson(JsonObject parent, JsonObject child)
    {
        var merged = parent.DeepClone().AsObject();
        foreach (var pair in child)
        {
            merged[pair.Key] = pair.Value?.DeepClone();
        }
        merged["id"] = child["id"]?.GetValue<string>() ?? parent["id"]?.GetValue<string>();
        merged["libraries"] = MergeLibraries(parent["libraries"] as JsonArray, child["libraries"] as JsonArray);

        var parentArgs = parent["arguments"] as JsonObject;
        var childArgs = child["arguments"] as JsonObject;
        if (parentArgs != null || childArgs != null)
        {
            merged["arguments"] = new JsonObject
            {
                ["game"] = MergeArrays(parentArgs?["game"] as JsonArray, childArgs?["game"] as JsonArray),
                ["jvm"] = MergeArrays(parentArgs?["jvm"] as JsonArray, childArgs?["jvm"] as JsonArray),
            };
        }
        if (child["assetIndex"] == null && parent["assetIndex"] != null) merged["assetIndex"] = parent["assetIndex"]?.DeepClone();
        if (child["downloads"] == null && parent["downloads"] != null) merged["downloads"] = parent["downloads"]?.DeepClone();
        if (child["javaVersion"] == null && parent["javaVersion"] != null) merged["javaVersion"] = parent["javaVersion"]?.DeepClone();
        if (child["logging"] == null && parent["logging"] != null) merged["logging"] = parent["logging"]?.DeepClone();
        return merged;
    }

    public static JsonObject? LoadFullJson(string root, string id, HashSet<string>? seen = null)
    {
        seen ??= new HashSet<string>();
        if (!seen.Add(id)) return null;
        var json = ReadJson(JsonPathOf(root, id));
        if (json == null) return null;
        var inherit = json["inheritsFrom"]?.GetValue<string>();
        if (string.IsNullOrEmpty(inherit)) return json;
        var parent = LoadFullJson(root, inherit, seen);
        if (parent == null) return json;
        return MergeJson(parent, json);
    }

    public static (string Loader, string Version) DetectLoader(JsonArray? libraries)
    {
        var names = (libraries ?? new JsonArray())
            .Select(lib => lib?["name"]?.GetValue<string>()?.ToLowerInvariant() ?? "")
            .ToList();
        string? Find(string needle) => names.FirstOrDefault(n => n.Contains(needle));

        var hit = Find("net.minecraftforge:forge");
        if (hit != null) return ("Forge", PartOf(hit));
        hit = Find("net.neoforged:neoforge") ?? Find("net.neoforged:forge");
        if (hit != null) return ("NeoForge", PartOf(hit));
        hit = Find("net.fabricmc:fabric-loader");
        if (hit != null) return ("Fabric", PartOf(hit));
        hit = Find("org.quiltmc:quilt-loader");
        if (hit != null) return ("Quilt", PartOf(hit));
        hit = Find("optifine:optifine") ?? Find("optifine");
        if (hit != null) return ("OptiFine", PartOf(hit));
        hit = Find("com.mumfrey:liteloader");
        if (hit != null) return ("LiteLoader", PartOf(hit));
        return ("", "");
    }

    private static string PartOf(string name)
    {
        var parts = name.Split(':');
        return parts.Length > 2 ? parts[2] : "";
    }

    public static int RequiredJavaVersion(JsonObject? json)
    {
        var major = json?["javaVersion"]?["majorVersion"]?.GetValue<int>();
        if (major.HasValue && major.Value > 0) return major.Value;
        var id = json?["id"]?.GetValue<string>() ?? "";
        var match = Regex.Match(id, @"^(\d+)\.(\d+)(?:\.(\d+))?");
        if (match.Success)
        {
            var majorPart = int.Parse(match.Groups[1].Value);
            var minor = int.Parse(match.Groups[2].Value);
            var patch = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0;
            if ((majorPart >= 1 && minor > 20) || (minor == 20 && patch >= 5)) return 21;
            if (minor >= 18) return 17;
            if (minor == 17) return 16;
        }
        return 8;
    }

    public static string TypeLabel(string? type) => type switch
    {
        "release" => "正式版",
        "snapshot" => "快照",
        "old_beta" => "远古 Beta",
        "old_alpha" => "远古 Alpha",
        _ => string.IsNullOrEmpty(type) ? "未知" : type,
    };

    public static bool HasClientJar(string root, string id, JsonObject? original)
    {
        var own = Path.Combine(VersionDir(root, id), $"{id}.jar");
        if (File.Exists(own)) return true;
        var inherit = original?["inheritsFrom"]?.GetValue<string>();
        if (!string.IsNullOrEmpty(inherit))
        {
            var parentJar = Path.Combine(VersionDir(root, inherit), $"{inherit}.jar");
            return File.Exists(parentJar);
        }
        return false;
    }

    public static List<VersionSummary> ListVersions(string root, Dictionary<string, long>? lastPlayed)
    {
        var dir = Path.Combine(root, "versions");
        if (!Directory.Exists(dir)) return new List<VersionSummary>();
        var result = new List<VersionSummary>();
        foreach (var entry in Directory.GetDirectories(dir))
        {
            var id = Path.GetFileName(entry);
            var original = ReadJson(JsonPathOf(root, id));
            var json = LoadFullJson(root, id);
            if (json == null) continue;
            var (loader, loaderVersion) = DetectLoader(json["libraries"] as JsonArray);
            var releaseTime = json["releaseTime"]?.GetValue<string>() ?? json["time"]?.GetValue<string>() ?? "";
            result.Add(new VersionSummary
            {
                Id = id,
                Type = json["type"]?.GetValue<string>() ?? "release",
                TypeLabel = TypeLabel(json["type"]?.GetValue<string>()),
                Loader = loader,
                LoaderVersion = loaderVersion,
                ReleaseTime = releaseTime,
                InheritsFrom = original?["inheritsFrom"]?.GetValue<string>() ?? "",
                LastPlayed = lastPlayed != null && lastPlayed.TryGetValue(id, out var ts) ? ts : 0,
                JavaMajor = RequiredJavaVersion(json),
                JarExists = HasClientJar(root, id, original),
                MainClass = json["mainClass"]?.GetValue<string>() ?? "",
                Path = entry,
            });
        }
        return result
            .OrderByDescending(v => ParseTime(v.ReleaseTime))
            .ToList();
    }

    private static long ParseTime(string value)
    {
        if (DateTimeOffset.TryParse(value, out var time)) return time.ToUnixTimeMilliseconds();
        return 0;
    }

    public static VersionDetail? GetVersion(string root, string id)
    {
        var json = LoadFullJson(root, id);
        if (json == null) return null;
        var (loader, loaderVersion) = DetectLoader(json["libraries"] as JsonArray);
        var original = ReadJson(JsonPathOf(root, id));
        return new VersionDetail
        {
            Id = id,
            Json = json,
            Loader = loader,
            LoaderVersion = loaderVersion,
            Type = json["type"]?.GetValue<string>() ?? "release",
            TypeLabel = TypeLabel(json["type"]?.GetValue<string>()),
            JavaMajor = RequiredJavaVersion(json),
            AssetIndex = json["assetIndex"]?["id"]?.GetValue<string>() ?? json["assets"]?.GetValue<string>() ?? "legacy",
            JarExists = HasClientJar(root, id, original),
        };
    }

    public static string EnsureMergedJson(string root, string id)
    {
        var original = ReadJson(JsonPathOf(root, id)) ?? throw new Exception($"版本 {id} 的 JSON 文件不存在");
        var merged = LoadFullJson(root, id) ?? throw new Exception($"版本 {id} 的 JSON 文件无法解析");
        var target = Path.Combine(VersionDir(root, id), $"{id}.merged.json");
        if (original["inheritsFrom"] != null)
        {
            File.WriteAllText(target, merged.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            return target;
        }
        return JsonPathOf(root, id);
    }

    public static void DeleteVersion(string root, string id)
    {
        var dir = Path.GetFullPath(VersionDir(root, id));
        var expected = Path.GetFullPath(Path.Combine(root, "versions"));
        if (!dir.StartsWith(expected + Path.DirectorySeparatorChar)) throw new Exception("非法的版本路径");
        if (!Directory.Exists(dir)) throw new Exception("版本目录不存在");
        Directory.Delete(dir, true);
    }
}
