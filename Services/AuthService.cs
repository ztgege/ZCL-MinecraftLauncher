using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ZCL.Services;

public sealed class Authorization
{
    public string accessToken { get; set; } = "";
    public string clientToken { get; set; } = "";
    public string uuid { get; set; } = "";
    public string name { get; set; } = "";
}

/// <summary>离线 / 微软账户认证</summary>
public static class AuthService
{
    private const string Scope = "XboxLive.signin offline_access";
    private const string OAuth = "https://login.microsoftonline.com/consumers/oauth2/v2.0";

    public static string OfflineUuid(string name)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes($"OfflinePlayer:{name}"));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        var hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    public static Account OfflineAccount(string name)
    {
        var clean = string.IsNullOrWhiteSpace(name) ? "Steve" : name.Trim();
        return new Account
        {
            type = "offline",
            name = clean,
            uuid = OfflineUuid(clean),
            accessToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            refreshToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
        };
    }

    public static Authorization AuthorizationOf(Account account)
    {
        if (account.type == "microsoft")
        {
            return new Authorization
            {
                accessToken = account.accessToken,
                clientToken = account.uuid,
                uuid = account.uuid,
                name = account.name,
            };
        }
        var offline = OfflineAccount(account.name);
        return new Authorization
        {
            accessToken = account.accessToken != "" ? account.accessToken : offline.accessToken,
            clientToken = offline.refreshToken,
            uuid = string.IsNullOrEmpty(account.uuid) ? offline.uuid : account.uuid,
            name = account.name,
        };
    }

    public static bool IsExpired(Account account)
        => account.type == "microsoft" && account.expiresAt > 0 && account.expiresAt < DateTimeOffset.Now.ToUnixTimeMilliseconds();

    private static async Task<(bool Ok, int Status, JsonNode? Data)> PostFormAsync(string url, Dictionary<string, string> payload)
    {
        using var content = new FormUrlEncodedContent(payload);
        using var res = await Net.Client.PostAsync(url, content);
        var text = await res.Content.ReadAsStringAsync();
        JsonNode? data = null;
        try { data = JsonNode.Parse(text); } catch { }
        return (res.IsSuccessStatusCode, (int)res.StatusCode, data);
    }

    private static async Task<(bool Ok, int Status, JsonNode? Data)> PostJsonAsync(string url, JsonObject payload)
    {
        using var content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        content.Headers.Add("Accept", "application/json");
        using var res = await Net.Client.PostAsync(url, content);
        var text = await res.Content.ReadAsStringAsync();
        JsonNode? data = null;
        try { data = JsonNode.Parse(text); } catch { }
        return (res.IsSuccessStatusCode, (int)res.StatusCode, data);
    }

    public sealed class DeviceCodeInfo
    {
        public string DeviceCode { get; set; } = "";
        public string UserCode { get; set; } = "";
        public string VerificationUri { get; set; } = "";
        public int Interval { get; set; } = 5;
        public int ExpiresIn { get; set; } = 900;
    }

    public static async Task<DeviceCodeInfo> DeviceStartAsync(string clientId)
    {
        if (string.IsNullOrEmpty(clientId))
            throw new Exception("尚未配置微软登录的客户端 ID（在设置中填写 Azure 应用 ID）");
        var (ok, _, data) = await PostFormAsync($"{OAuth}/devicecode", new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["scope"] = Scope,
        });
        if (!ok) throw new Exception(data?["error_description"]?.GetValue<string>() ?? "获取设备代码失败");
        return new DeviceCodeInfo
        {
            DeviceCode = data?["device_code"]?.GetValue<string>() ?? "",
            UserCode = data?["user_code"]?.GetValue<string>() ?? "",
            VerificationUri = data?["verification_uri"]?.GetValue<string>() ?? "",
            Interval = data?["interval"]?.GetValue<int>() ?? 5,
            ExpiresIn = data?["expires_in"]?.GetValue<int>() ?? 900,
        };
    }

    private static async Task<(string Status, string Message, JsonNode? Tokens)> DevicePollAsync(string clientId, string deviceCode)
    {
        var (ok, _, data) = await PostFormAsync($"{OAuth}/token", new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            ["client_id"] = clientId,
            ["device_code"] = deviceCode,
        });
        if (ok) return ("ok", "", data);
        var error = data?["error"]?.GetValue<string>() ?? "";
        return error switch
        {
            "authorization_pending" => ("pending", "", null),
            "slow_down" => ("slow", "", null),
            "expired_token" => ("expired", "", null),
            _ => ("error", data?["error_description"]?.GetValue<string>() ?? "登录失败", null),
        };
    }

    private static string XstsMessage(long code) => code switch
    {
        2148916233L => "该微软账户尚未创建 Xbox 档案，请先在 xbox.com 登录一次",
        2148916235L => "当前国家/地区不支持 Xbox Live",
        2148916236L => "该账户需要进行年龄验证",
        2148916237L => "该账户需要进行年龄验证",
        2148916238L => "未成年账户需要加入 Microsoft 家庭组后才能登录",
        _ => $"Xbox 验证失败（错误码 {code}）",
    };

    private static async Task<Account> MinecraftProfileAsync(string accessToken, string refreshToken, int expiresIn)
    {
        var xbl = await PostJsonAsync("https://user.auth.xboxlive.com/user/authenticate", new JsonObject
        {
            ["Properties"] = new JsonObject
            {
                ["AuthMethod"] = "RPS",
                ["SiteName"] = "user.auth.xboxlive.com",
                ["RpsTicket"] = "d=" + accessToken,
            },
            ["RelyingParty"] = "http://auth.xboxlive.com",
            ["TokenType"] = "JWT",
        });
        if (!xbl.Ok) throw new Exception("Xbox Live 验证失败，请稍后重试");

        var xsts = await PostJsonAsync("https://xsts.auth.xboxlive.com/xsts/authorize", new JsonObject
        {
            ["Properties"] = new JsonObject
            {
                ["SandboxId"] = "RETAIL",
                ["UserTokens"] = new JsonArray(xbl.Data?["Token"]?.GetValue<string>()),
            },
            ["RelyingParty"] = "rp://api.minecraftservices.com/",
            ["TokenType"] = "JWT",
        });
        if (!xsts.Ok)
        {
            var code = xsts.Data?["XErr"]?.GetValue<long>();
            throw new Exception(code.HasValue ? XstsMessage(code.Value) : "XSTS 授权失败");
        }

        var uhs = xsts.Data?["DisplayClaims"]?["xui"]?[0]?["uhs"]?.GetValue<string>() ?? "";
        var xstsToken = xsts.Data?["Token"]?.GetValue<string>() ?? "";
        var mcLogin = await PostJsonAsync("https://api.minecraftservices.com/authentication/login_with_xbox", new JsonObject
        {
            ["identityToken"] = $"XBL3.0 x={uhs};{xstsToken}",
        });
        if (!mcLogin.Ok) throw new Exception("Minecraft 服务登录失败，请确认账户已购买游戏");

        var mcToken = mcLogin.Data?["access_token"]?.GetValue<string>() ?? "";
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile");
        request.Headers.Add("Authorization", "Bearer " + mcToken);
        using var profileRes = await Net.Client.SendAsync(request);
        if ((int)profileRes.StatusCode == 404) throw new Exception("该账户没有 Minecraft: Java 版的所有权");
        if (!profileRes.IsSuccessStatusCode) throw new Exception("获取 Minecraft 档案失败");
        var profile = JsonNode.Parse(await profileRes.Content.ReadAsStringAsync());

        return new Account
        {
            type = "microsoft",
            name = profile?["name"]?.GetValue<string>() ?? "",
            uuid = profile?["id"]?.GetValue<string>() ?? "",
            accessToken = mcToken,
            refreshToken = refreshToken,
            xuid = uhs,
            expiresAt = DateTimeOffset.Now.ToUnixTimeMilliseconds() +
                        (mcLogin.Data?["expires_in"]?.GetValue<int>() ?? 86400) * 1000L,
        };
    }

    public static async Task<(string Status, string Message, Account? Account)> LoginWithDeviceCodeAsync(
        string clientId, string deviceCode)
    {
        var polled = await DevicePollAsync(clientId, deviceCode);
        if (polled.Status != "ok") return (polled.Status, polled.Message, null);
        var account = await MinecraftProfileAsync(
            polled.Tokens?["access_token"]?.GetValue<string>() ?? "",
            polled.Tokens?["refresh_token"]?.GetValue<string>() ?? "",
            polled.Tokens?["expires_in"]?.GetValue<int>() ?? 86400);
        return ("ok", "", account);
    }

    public static async Task<Account> RefreshAccountAsync(string clientId, Account account)
    {
        if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(account.refreshToken))
            throw new Exception("登录状态已过期，请重新登录微软账户");
        var (ok, _, data) = await PostFormAsync($"{OAuth}/token", new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = clientId,
            ["refresh_token"] = account.refreshToken,
            ["scope"] = Scope,
        });
        if (!ok) throw new Exception("微软账户登录已过期，请重新登录");
        return await MinecraftProfileAsync(
            data?["access_token"]?.GetValue<string>() ?? "",
            data?["refresh_token"]?.GetValue<string>() ?? account.refreshToken,
            data?["expires_in"]?.GetValue<int>() ?? 86400);
    }
}
