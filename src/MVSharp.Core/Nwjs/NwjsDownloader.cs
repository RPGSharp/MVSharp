using System.Security.Cryptography;

namespace MVSharp.Core.Nwjs;

/// <summary>
/// nw.js 正文包下载器:人工投递包(T19 离线渠道)→ 官方 dl.nwjs.io → 镜像源 依次取包,
/// 按用户开关执行 SHA256 校验(T3,数据来自 <see cref="INwjsReleaseSource.FetchSha256Async"/>)。
/// </summary>
public sealed class NwjsDownloader
{
    private readonly HttpClient _http;

    /// <summary>构造下载器。</summary>
    /// <param name="http">可注入的 HttpClient(便于测试与代理配置);null 时使用默认实例。</param>
    public NwjsDownloader(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; // 大文件下载不设全局超时,依赖令牌与逐次读超时
    }

    /// <summary>
    /// 取得指定发行版的正文包文件(下载到 <paramref name="destFilePath"/>),返回该路径。
    /// </summary>
    /// <param name="release">目标发行版(含官方与镜像下载地址)。</param>
    /// <param name="releaseSource">版本索引源(提供 SHASUMS256 数据)。</param>
    /// <param name="destFilePath">正文包落盘路径(含目标文件名,目录需已存在)。</param>
    /// <param name="verifySha256">是否强制 SHA256 校验(T3 用户开关;开启而索引无校验值时报错)。</param>
    /// <param name="localPackagePath">人工投递的本地正文包路径(T19 离线渠道);非空时跳过网络下载。</param>
    /// <param name="progress">人类可读进度报告(可为 null)。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<string> DownloadRuntimeAsync(
        NwjsRelease release,
        INwjsReleaseSource releaseSource,
        string destFilePath,
        bool verifySha256 = false,
        string? localPackagePath = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrEmpty(localPackagePath))
        {
            if (!File.Exists(localPackagePath))
            {
                throw new FileNotFoundException($"人工投递的正文包不存在:{localPackagePath}", localPackagePath);
            }

            progress?.Report($"使用本地正文包:{localPackagePath}");
            File.Copy(localPackagePath, destFilePath, overwrite: true);
        }
        else
        {
            await DownloadFromUrlsAsync(release, destFilePath, progress, cancellationToken).ConfigureAwait(false);
        }

        if (verifySha256)
        {
            var expected = await releaseSource.FetchSha256Async(release, cancellationToken).ConfigureAwait(false);
            if (expected is null)
            {
                throw new InvalidOperationException(
                    $"已开启 SHA256 校验,但官方与镜像均未提供 {release.VersionTag} 的 SHASUMS256 数据;" +
                    "请关闭校验开关重试,或人工核对包体后使用 --package 离线投递。");
            }

            await VerifySha256Async(destFilePath, expected, release, cancellationToken).ConfigureAwait(false);
            progress?.Report($"SHA256 校验通过:{expected[..12]}…");
        }

        return destFilePath;
    }

    /// <summary>官方 → 镜像依次下载;全部失败时抛带两个来源的中文错误。</summary>
    private async Task DownloadFromUrlsAsync(NwjsRelease release, string destFilePath, IProgress<string>? progress, CancellationToken ct)
    {
        var urls = new[] { release.DownloadUrl, release.MirrorDownloadUrl };
        Exception? last = null;
        foreach (var url in urls)
        {
            try
            {
                progress?.Report($"正在下载 {url}");
                using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength;
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var target = File.Create(destFilePath);

                var buffer = new byte[81920];
                long done = 0;
                int read;
                var lastReport = -1;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;

                    var percent = total is > 0 ? (int)(done * 100 / total.Value) : -1;
                    if (percent != lastReport && (percent >= 0 || done % (5 << 20) < buffer.Length))
                    {
                        lastReport = percent;
                        progress?.Report(percent >= 0
                            ? $"  {FormatMb(done)} / {FormatMb(total!.Value)}({percent}%)"
                            : $"  已下载 {FormatMb(done)}");
                    }
                }

                return;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                last = e;
                progress?.Report($"  下载失败,尝试下一来源:{e.Message}");
                TryDeleteQuiet(destFilePath);
            }
        }

        throw new InvalidOperationException(
            $"nw.js 正文包下载失败(官方与镜像源均不可达):{release.DownloadUrl} / {release.MirrorDownloadUrl}", last);
    }

    /// <summary>计算文件 SHA256 并与期望值(十六进制,大小写不敏感)比对;不符则删除坏包并报错。</summary>
    private static async Task VerifySha256Async(string filePath, string expected, NwjsRelease release, CancellationToken ct)
    {
        await using var stream = File.OpenRead(filePath);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();

        if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(actual), Convert.FromHexString(expected.ToLowerInvariant())))
        {
            TryDeleteQuiet(filePath);
            throw new InvalidOperationException(
                $"SHA256 校验不匹配({release.VersionTag}):期望 {expected},实际 {actual};坏包已删除。");
        }
    }

    private static string FormatMb(long bytes) => $"{bytes / 1024.0 / 1024.0:0.#} MB";

    private static void TryDeleteQuiet(string path)
    {
        try { File.Delete(path); } catch (IOException) { }
    }
}
