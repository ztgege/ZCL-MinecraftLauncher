using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace ZCL.Services;

/// <summary>HTTP 与断点续传下载</summary>
public static class Net
{
    public static readonly HttpClient Client;

    static Net()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            MaxConnectionsPerServer = 64,
        };
        Client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("ZCL/2.0.0 (WPF Minecraft launcher)");
    }

    public static async Task<JsonNode> GetJsonAsync(string url, int timeoutMs = 20000, CancellationToken token = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(timeoutMs);
        using var res = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (!res.IsSuccessStatusCode) throw new Exception($"HTTP {(int)res.StatusCode}");
        var text = await res.Content.ReadAsStringAsync(cts.Token);
        return JsonNode.Parse(text) ?? throw new Exception("返回内容无法解析");
    }

    public static async Task<string> GetTextAsync(string url, int timeoutMs = 20000, CancellationToken token = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(timeoutMs);
        using var res = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (!res.IsSuccessStatusCode) throw new Exception($"HTTP {(int)res.StatusCode}");
        return await res.Content.ReadAsStringAsync(cts.Token);
    }

    public static async Task<byte[]> GetBytesAsync(string url, int timeoutMs = 20000, CancellationToken token = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(timeoutMs);
        using var res = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (!res.IsSuccessStatusCode) throw new Exception($"HTTP {(int)res.StatusCode}");
        return await res.Content.ReadAsByteArrayAsync(cts.Token);
    }

    /// <summary>大文件多连接分段下载（4~6 段并发），服务器不支持 Range 时回退单连接</summary>
    private static async Task<bool> TrySegmentedAsync(string url, string dest, CancellationToken token,
        Action<long, long>? progress)
    {
        var probe = new HttpRequestMessage(HttpMethod.Get, url);
        probe.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
        long total;
        try
        {
            using var probeRes = await Client.SendAsync(probe, HttpCompletionOption.ResponseHeadersRead, token);
            if (probeRes.StatusCode != HttpStatusCode.PartialContent) return false;
            total = probeRes.Content.Headers.ContentRange?.Length ?? 0;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
        // 小于 12MB 的文件分段收益不明显，直接走单连接
        if (total < 12L * 1024 * 1024) return false;

        var count = total >= 60L * 1024 * 1024 ? 6 : 4;
        var partSize = total / count + 1;
        var parts = new string[count];
        long done = 0;
        var gate = new object();
        var tasks = new List<Task>(count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var from = i * partSize;
                var to = Math.Min(total - 1, from + partSize - 1);
                if (from > to) continue;
                var index = i;
                var path = $"{dest}.seg{index}";
                parts[index] = path;
                tasks.Add(Task.Run(async () =>
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    cts.CancelAfter(TimeSpan.FromSeconds(30));
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, to);
                    using var res = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                    if (!res.IsSuccessStatusCode) throw new Exception($"HTTP {(int)res.StatusCode}");
                    await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true);
                    await using var input = await res.Content.ReadAsStreamAsync(cts.Token);
                    var buffer = new byte[131072];
                    long got = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, cts.Token)) > 0)
                    {
                        cts.CancelAfter(TimeSpan.FromSeconds(30));
                        await output.WriteAsync(buffer.AsMemory(0, read), cts.Token);
                        got += read;
                        long snapshot;
                        lock (gate)
                        {
                            done += read;
                            snapshot = done;
                        }
                        progress?.Invoke(snapshot, total);
                    }
                    if (got != to - from + 1) throw new Exception("分段数据不完整");
                }, token));
            }
            await Task.WhenAll(tasks);

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            await using (var merged = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true))
            {
                foreach (var part in parts)
                {
                    if (string.IsNullOrEmpty(part)) continue;
                    await using var src = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.None, 131072, true);
                    await src.CopyToAsync(merged, 131072, token);
                }
            }
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part)) continue;
                try { File.Delete(part); } catch { }
            }
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part)) continue;
                try { File.Delete(part); } catch { }
            }
            try { if (File.Exists(dest)) File.Delete(dest); } catch { }
            return false;
        }
    }

    /// <summary>按顺序尝试多个地址下载，支持 .part 断点续传</summary>
    public static async Task DownloadFileAsync(IReadOnlyList<string?> urls, string dest, CancellationToken token,
        Action<long, long>? progress = null)
    {
        var tmp = dest + ".part";
        // 新下载的大文件优先走多连接分段，明显提速
        if (!File.Exists(dest) && !File.Exists(tmp))
        {
            var primary = urls.FirstOrDefault(u => !string.IsNullOrEmpty(u));
            if (!string.IsNullOrEmpty(primary) && await TrySegmentedAsync(primary!, dest, token, progress)) return;
        }

        var lastError = "";
        foreach (var url in urls)
        {
            if (string.IsNullOrEmpty(url)) continue;
            token.ThrowIfCancellationRequested();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                long start = 0;
                try
                {
                    if (File.Exists(tmp)) start = new FileInfo(tmp).Length;
                }
                catch
                {
                    start = 0;
                }

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                // 连续 30 秒收不到数据就判定连接卡住，换下一个下载源
                cts.CancelAfter(TimeSpan.FromSeconds(30));
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (start > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, null);

                using var res = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                if (res.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && start > 0)
                {
                    File.Move(tmp, dest, true);
                    return;
                }
                if (!res.IsSuccessStatusCode) throw new Exception($"HTTP {(int)res.StatusCode}");

                var append = start > 0 && res.StatusCode == HttpStatusCode.PartialContent;
                if (!append) start = 0;
                var total = (res.Content.Headers.ContentLength ?? 0) + start;

                await using (var output = new FileStream(tmp, append ? FileMode.Append : FileMode.Create,
                                 FileAccess.Write, FileShare.None, 131072, true))
                {
                    await using var input = await res.Content.ReadAsStreamAsync(cts.Token);
                    var buffer = new byte[131072];
                    long got = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, cts.Token)) > 0)
                    {
                        cts.CancelAfter(TimeSpan.FromSeconds(30));
                        token.ThrowIfCancellationRequested();
                        await output.WriteAsync(buffer.AsMemory(0, read), cts.Token);
                        got += read;
                        progress?.Invoke(start + got, total);
                    }
                    if (got == 0 && start == 0) throw new Exception("文件内容为空");
                }
                File.Move(tmp, dest, true);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception err)
            {
                lastError = err.Message;
            }
        }
        throw new Exception($"下载失败：{Path.GetFileName(dest)}（{(lastError == "" ? "未知错误" : lastError)}）");
    }
}
