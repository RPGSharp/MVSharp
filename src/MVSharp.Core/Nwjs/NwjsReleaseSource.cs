using System.Text.Json;

namespace MVSharp.Core.Nwjs;

/// <summary>
/// nw.js 发行版信息来源:负责查询可用版本列表并解析出对应平台的下载地址。
/// 数据源为 nwjs 官方发布(nwjs.io / GitHub nwjs/nw.js releases 与官网 version 索引)。
/// </summary>
public interface INwjsReleaseSource
{
    /// <summary>
    /// 异步获取指定平台可用的发行版列表,按版本从新到旧排序。
    /// </summary>
    /// <param name="platform">目标平台。</param>
    /// <param name="channel">渠道过滤:Stable/Latest 返回对应指针版本;null 返回全量列表(含渠道标记)。</param>
    /// <param name="arch">指令集架构(x64/arm64/ia32);null 时跟随当前运行环境(T1)。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<IReadOnlyList<NwjsRelease>> GetReleasesAsync(
        NwjsPlatform platform,
        NwjsChannel? channel = null,
        string? arch = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 异步获取指定发行版正文包的 SHA256(T3 可选校验的数据来源;取不到返回 null)。
    /// </summary>
    Task<string?> FetchSha256Async(NwjsRelease release, CancellationToken cancellationToken = default);
}

/// <summary>索引获取失败(官方与镜像均不可达)时抛出;按 T2 报错等待人工处理,不静默使用过期缓存。</summary>
public sealed class NwjsIndexUnavailableException : InvalidOperationException
{
    /// <summary>生成中文错误信息。</summary>
    public NwjsIndexUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// 基于 nwjs 官方版本索引(versions.json)的默认实现。
/// 获取顺序(已确认 T2/T16/T19):官方 https://nwjs.io/versions.json → 镜像基址(默认 npmmirror,
/// 实测仅覆盖至 v0.96.0;可由构造参数/CLI --mirror 替换为用户自定义源)→ 报错待人工
/// (人工渠道:自定义镜像 URL、人工投递 .zip 正文包、按 GitHub 源码自行编译兜底);
/// 新鲜缓存(默认 24h 内)可直接使用以避免重复拉取,过期缓存绝不作为兜底数据源。
/// </summary>
public sealed class NwjsIndexReleaseSource : INwjsReleaseSource
{
    /// <summary>官方版本索引地址(实测可用,385 个版本)。</summary>
    public const string OfficialIndexUrl = "https://nwjs.io/versions.json";

    /// <summary>官方正文包/校验文件基址(实测:各版本目录含 SHASUMS256.txt)。</summary>
    public const string OfficialDownloadBase = "https://dl.nwjs.io";

    /// <summary>内置 npmmirror nwjs 二进制镜像基址(实测覆盖至 v0.96.0,T19)。</summary>
    public const string MirrorBase = "https://registry.npmmirror.com/-/binary/nwjs";

    /// <summary>默认缓存时长:24 小时。</summary>
    public static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromHours(24);

    private readonly HttpClient _http;
    private readonly TimeSpan _cacheTtl;
    private readonly string _cachePath;
    private readonly string _mirrorBase;

    /// <summary>
    /// 构造索引源。
    /// </summary>
    /// <param name="http">可注入的 HttpClient(便于测试与代理配置);null 时使用默认实例。</param>
    /// <param name="cacheTtl">缓存新鲜期;null 使用 <see cref="DefaultCacheTtl"/>。</param>
    /// <param name="cachePath">缓存文件路径;null 使用 用户目录/MVSharp/nwjs-versions.json。</param>
    /// <param name="mirrorBase">自定义镜像基址(T19;目录结构需与 nwjs 官方一致:&lt;base&gt;/v&lt;ver&gt;/&lt;file&gt;);null 使用 npmmirror。</param>
    public NwjsIndexReleaseSource(HttpClient? http = null, TimeSpan? cacheTtl = null, string? cachePath = null, string? mirrorBase = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _cacheTtl = cacheTtl ?? DefaultCacheTtl;
        _cachePath = cachePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MVSharp", "nwjs-versions.json");
        _mirrorBase = (mirrorBase ?? MirrorBase).TrimEnd('/');
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<NwjsRelease>> GetReleasesAsync(
        NwjsPlatform platform,
        NwjsChannel? channel = null,
        string? arch = null,
        CancellationToken cancellationToken = default)
    {
        arch ??= GetCurrentArch();

        var index = await LoadIndexAsync(cancellationToken).ConfigureAwait(false);

        var releases = new List<NwjsRelease>();
        foreach (var entry in index.Versions)
        {
            // 镜像降级索引不含 files 清单:按"支持当前请求组合"处理,下载失败时由回退链报错
            var fileToken = $"{PlatformToken(platform)}-{arch}";
            if (entry.Files is not null && !entry.Files.Any(f => f.Equals(fileToken, StringComparison.Ordinal)))
            {
                continue;
            }

            if (entry.Version.Contains('-', StringComparison.Ordinal)
                || !Bases.SemanticVersion.TryParse(entry.Version, out var parsed) || parsed is null)
            {
                continue; // 形如 v0.10.0-rc1 的预发布版本不入列表(T6:目标始终为正式版)
            }

            var version = parsed.Value;

            var file = BuildPackageName(entry.Version, platform, arch);
            releases.Add(new NwjsRelease
            {
                Version = version,
                VersionTag = entry.Version,
                Platform = platform,
                Arch = arch,
                DownloadUrl = $"{OfficialDownloadBase}/{entry.Version}/{file}",
                MirrorDownloadUrl = $"{_mirrorBase}/{entry.Version}/{file}",
                Date = entry.Date,
                ChromiumVersion = entry.Chromium,
                NodeVersion = entry.Node,
                IsStable = string.Equals(entry.Version, index.Stable, StringComparison.Ordinal),
                IsLatest = string.Equals(entry.Version, index.Latest, StringComparison.Ordinal),
                IsLts = string.Equals(entry.Version, index.Lts, StringComparison.Ordinal),
            });
        }

        releases.Sort((a, b) => b.Version.CompareTo(a.Version));

        return channel switch
        {
            NwjsChannel.Stable => releases.Where(r => r.IsStable).ToList(),
            NwjsChannel.Latest => releases.Where(r => r.IsLatest).ToList(),
            null => releases,
            _ => throw new ArgumentOutOfRangeException(nameof(channel)),
        };
    }

    /// <summary>
    /// 拉取指定发行版正文包的 SHA256(SHASUMS256.txt,T3 可选校验的数据来源)。
    /// 官方→镜像依次尝试,均失败返回 null,由调用方依据用户开关决定是否继续。
    /// </summary>
    public async Task<string?> FetchSha256Async(NwjsRelease release, CancellationToken cancellationToken = default)
    {
        var fileName = Path.GetFileName(new Uri(release.DownloadUrl).AbsolutePath);
        foreach (var url in new[]
        {
            $"{OfficialDownloadBase}/{release.VersionTag}/SHASUMS256.txt",
            $"{_mirrorBase}/{release.VersionTag}/SHASUMS256.txt",
        })
        {
            try
            {
                var text = await _http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
                foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    // 行形态:"&lt;sha256&gt;  &lt;文件名&gt;"
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (parts.Length >= 2 && parts[1] == fileName && parts[0].Length == 64)
                    {
                        return parts[0];
                    }
                }
            }
            catch (HttpRequestException) { /* 尝试下一个源 */ }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { /* 超时,尝试下一个源 */ }
        }

        return null;
    }

    /// <summary>平台在索引 files/包名中的标记(win|osx|linux)。</summary>
    internal static string PlatformToken(NwjsPlatform platform) => platform switch
    {
        NwjsPlatform.Windows => "win",
        NwjsPlatform.MacOS => "osx",
        NwjsPlatform.Linux => "linux",
        _ => throw new ArgumentOutOfRangeException(nameof(platform)),
    };


    /// <summary>
    /// 正文包文件名(实测规则,设计稿 §2):nwjs-&lt;ver&gt;-&lt;pf&gt;-&lt;arch&gt;.&lt;ext&gt;,
    /// Linux 为 tar.gz,Windows/macOS 为 zip;flavor 固定 normal(MV 运行时不含 sdk)。
    /// </summary>
    internal static string BuildPackageName(string versionTag, NwjsPlatform platform, string arch)
    {
        var ext = platform == NwjsPlatform.Linux ? "tar.gz" : "zip";
        return $"nwjs-{versionTag}-{PlatformToken(platform)}-{arch}.{ext}";
    }

    /// <summary>当前运行环境架构(T1:默认跟随当前操作环境)。</summary>
    internal static string GetCurrentArch()
    {
        var osArch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.X64 => "x64",
            System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
            System.Runtime.InteropServices.Architecture.X86 => "ia32",
            _ => "x64", // 未知架构按 x64 候选(T1:候选 x64 优先)
        };
        return osArch;
    }

    /// <summary>按 缓存(新鲜)→官方→镜像→异常 的顺序取得版本索引。</summary>
    private async Task<NwjsIndex> LoadIndexAsync(CancellationToken ct)
    {
        if (TryLoadCache(out var cached))
        {
            return cached!;
        }

        // 1. 官方索引
        NwjsIndex? index = null;
        Exception? officialError = null;
        try
        {
            var json = await _http.GetStringAsync(OfficialIndexUrl, ct).ConfigureAwait(false);
            index = NwjsIndex.ParseOfficial(json);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            officialError = e;
        }

        // 2. 镜像源(T19):自定义基址优先尝试其 versions.json,再退目录列表;内置 npmmirror 目录列表(≤v0.96.0,降级无 files/components)
        if (index is null)
        {
            var mirrorCandidates = new List<(string Url, Func<string, NwjsIndex?> Parse)>();
            if (!string.Equals(_mirrorBase, MirrorBase, StringComparison.Ordinal))
            {
                mirrorCandidates.Add(($"{_mirrorBase}/versions.json", NwjsIndex.ParseOfficial));
                mirrorCandidates.Add(($"{_mirrorBase}/", NwjsIndex.ParseMirrorListing));
            }
            mirrorCandidates.Add(($"{MirrorBase}/", NwjsIndex.ParseMirrorListing));

            Exception? mirrorError = null;
            foreach (var (url, parse) in mirrorCandidates)
            {
                try
                {
                    var json = await _http.GetStringAsync(url, ct).ConfigureAwait(false);
                    index = parse(json);
                    if (index is not null)
                    {
                        break;
                    }
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
                {
                    mirrorError = e;
                }
            }

            if (index is null)
            {
                // 3. 均失败:报错等待人工(T2/T19),不静默使用过期缓存;人工渠道见提示
                throw new NwjsIndexUnavailableException(
                    $"nw.js 版本索引获取失败(官方 {OfficialIndexUrl} 与镜像源均不可达)。人工处理渠道:" +
                    $"1) 下载 versions.json 放入缓存文件 {_cachePath};" +
                    "2) 通过 --mirror 指定可用的自定义镜像基址;" +
                    "3) 人工投递正文包(.zip/.tar.gz)后离线安装;4) 依 GitHub 源码自行编译(最后兜底,工具不代做)。",
                    mirrorError ?? officialError);
            }
        }

        SaveCache(index);
        return index;
    }

    /// <summary>读取新鲜缓存(含时效判定);过期或损坏返回 false。</summary>
    private bool TryLoadCache(out NwjsIndex? index)
    {
        index = null;
        try
        {
            if (!File.Exists(_cachePath))
            {
                return false;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(_cachePath));
            var root = doc.RootElement;
            if (!root.TryGetProperty("cachedAtUtc", out var at) ||
                !DateTime.TryParse(at.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var utc))
            {
                return false;
            }

            if (DateTime.UtcNow - utc > _cacheTtl)
            {
                return false; // 过期缓存不参与兜底(T2)
            }

            if (!root.TryGetProperty("payload", out var payload))
            {
                return false;
            }

            index = JsonSerializer.Deserialize<NwjsIndex>(payload.GetRawText(), NwjsIndex.JsonOptions);
            return index is not null;
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>写入缓存(尽力而为,失败不影响主流程)。</summary>
    private void SaveCache(NwjsIndex index)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            var envelope = new
            {
                cachedAtUtc = DateTime.UtcNow.ToString("O"),
                payload = index,
            };
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(envelope, NwjsIndex.JsonOptions));
        }
        catch (IOException) { /* 只读目录等情况忽略 */ }
    }
}
