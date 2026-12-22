using System.Net;
using System.Net.Http.Json;
using MVSharp.Core.Nwjs;

namespace MVSharp.Test;

/// <summary>
/// NwjsIndexReleaseSource 单元测试:解析、URL 拼接、回退链(官方→镜像→报错)、新鲜缓存、SHA256 拉取。
/// 全部通过注入的假 HttpMessageHandler 完成,不依赖外网。
/// </summary>
public sealed class NwjsIndexReleaseSourceTests : IDisposable
{
    private readonly string _tempRoot;

    /// <summary>官方 versions.json 的裁剪样本(结构为 2026-12-22 实测形态:stable/latest/lts + versions[].files/components)。</summary>
    private const string SampleVersionsJson = """
    {
      "latest": "v0.123.0",
      "stable": "v0.123.0",
      "lts": "v0.14.7",
      "versions": [
        {"version":"v0.123.0","date":"2026-12-20","files":["win-x64","win-ia32","linux-x64","linux-arm64","osx-x64","osx-arm64"],"flavors":["normal","sdk"],"components":{"node":"26.12.1","chromium":"160.0.8195.45"}},
        {"version":"v0.122.0","date":"2026-11-08","files":["win-x64","linux-x64","osx-x64"],"flavors":["normal"],"components":{"node":"24.0.0","chromium":"159.0.0.0"}},
        {"version":"v0.96.0","date":"2022-02-01","files":["win-x64","linux-x64","osx-x64"],"flavors":["normal"],"components":{"node":"17.7.2","chromium":"100.0.4896.60"}},
        {"version":"v0.14.7","date":"2017-01-01","files":["win-x64","linux-x64"],"flavors":["normal"],"components":{"node":"7.4.0","chromium":"56.0.2924.87"}},
        {"version":"v0.10.0-rc1","date":"2014-06-01","files":["win-x64"],"flavors":["normal"]}
      ]
    }
    """;

    /// <summary>npmmirror 目录列表的裁剪样本(实测结构:[{name,url,type}] ,type=dir 的 name 带尾斜杠)。</summary>
    private const string SampleMirrorListingJson = """
    [
      {"name":"v0.96.0/","url":"https://registry.npmmirror.com/-/binary/nwjs/v0.96.0/","type":"dir"},
      {"name":"v0.95.0/","url":"https://registry.npmmirror.com/-/binary/nwjs/v0.95.0/","type":"dir"},
      {"name":"v0.96.0","url":"https://registry.npmmirror.com/-/binary/nwjs/v0.96.0/nwjs-v0.96.0-linux-x64.tar.gz","type":"file"}
    ]
    """;

    public NwjsIndexReleaseSourceTests()
    {
        _tempRoot = Directory.CreateTempSubdirectory("mvsharp-index-").FullName;
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch (IOException) { }
    }

    // ─────────────────────────── 解析与 URL ───────────────────────────

    [Fact]
    public void ParseOfficial_提取指针与条目()
    {
        var index = NwjsIndex.ParseOfficial(SampleVersionsJson);

        Assert.NotNull(index);
        Assert.Equal("v0.123.0", index!.Stable);
        Assert.Equal("v0.14.7", index.Lts);
        Assert.Equal(5, index.Versions.Count);
        Assert.Equal("160.0.8195.45", index.Versions[0].Chromium);
    }

    [Theory]
    [InlineData(NwjsPlatform.Linux, "nwjs-v0.123.0-linux-x64.tar.gz")]
    [InlineData(NwjsPlatform.Windows, "nwjs-v0.123.0-win-x64.zip")]
    [InlineData(NwjsPlatform.MacOS, "nwjs-v0.123.0-osx-x64.zip")]
    public void BuildPackageName_按平台定扩展与标记(NwjsPlatform platform, string expected)
    {
        Assert.Equal(expected, NwjsIndexReleaseSource.BuildPackageName("v0.123.0", platform, "x64"));
    }

    // ─────────────────────────── 列表获取 ───────────────────────────

    [Fact]
    public async Task GetReleases_官方索引_排序与渠道标记()
    {
        var source = MakeSource(new FakeHandler().With(NwjsIndexReleaseSource.OfficialIndexUrl, SampleVersionsJson));

        var releases = await source.GetReleasesAsync(NwjsPlatform.Windows, arch: "x64");

        Assert.Equal("0.123.0", releases[0].Version.ToString());      // 从新到旧
        Assert.Equal("0.14.7", releases[^1].Version.ToString());
        Assert.True(releases[0].IsStable);
        Assert.True(releases[0].IsLatest);
        Assert.True(releases.Single(r => r.VersionTag == "v0.14.7").IsLts); // 历史线仅展示(T10)
        Assert.Equal("https://dl.nwjs.io/v0.123.0/nwjs-v0.123.0-win-x64.zip", releases[0].DownloadUrl);
        Assert.DoesNotContain(releases, r => r.VersionTag == "v0.10.0-rc1"); // 预发布跳过
    }

    [Fact]
    public async Task GetReleases_按files过滤不支持的架构()
    {
        var source = MakeSource(new FakeHandler().With(NwjsIndexReleaseSource.OfficialIndexUrl, SampleVersionsJson));

        // v0.122.0 样本不含 linux-arm64 → 应被过滤
        var releases = await source.GetReleasesAsync(NwjsPlatform.Linux, arch: "arm64");

        Assert.Contains(releases, r => r.VersionTag == "v0.123.0");
        Assert.DoesNotContain(releases, r => r.VersionTag == "v0.122.0");
    }

    [Fact]
    public async Task GetReleases_渠道过滤返回单条()
    {
        var source = MakeSource(new FakeHandler().With(NwjsIndexReleaseSource.OfficialIndexUrl, SampleVersionsJson));

        var stable = await source.GetReleasesAsync(NwjsPlatform.Linux, NwjsChannel.Stable, arch: "x64");

        Assert.Single(stable);
        Assert.Equal("v0.123.0", stable[0].VersionTag);
    }

    // ─────────────────────────── 回退链与缓存(T2/T16) ───────────────────────────

    [Fact]
    public async Task 官方失败_回退npmmirror目录列表_标记降级()
    {
        var handler = new FakeHandler()
            .With(NwjsIndexReleaseSource.OfficialIndexUrl, HttpStatusCode.ServiceUnavailable)
            .With(NwjsIndexReleaseSource.MirrorBase + "/", SampleMirrorListingJson);
        var source = MakeSource(handler);

        var releases = await source.GetReleasesAsync(NwjsPlatform.Linux, arch: "x64");

        Assert.Contains(releases, r => r.VersionTag == "v0.96.0");
        // 镜像 URL 形态:registry.npmmirror.com/-/binary/nwjs/v<ver>/<file>
        Assert.Equal("https://registry.npmmirror.com/-/binary/nwjs/v0.96.0/nwjs-v0.96.0-linux-x64.tar.gz",
            releases[0].MirrorDownloadUrl);
        // 降级索引 stable 以最新可解析版本近似
        Assert.True(releases[0].IsStable);
    }

    [Fact]
    public async Task T19_自定义镜像优先于npmmirror()
    {
        // 官方失败 + 自定义镜像(目录结构与官方一致)提供 versions.json → 走自定义源,URL 用自定义基址
        var handler = new FakeHandler()
            .With(NwjsIndexReleaseSource.OfficialIndexUrl, HttpStatusCode.ServiceUnavailable)
            .With("https://mirror.example.com/nwjs/versions.json", SampleVersionsJson);
        var source = MakeSource(handler, mirrorBase: "https://mirror.example.com/nwjs");

        var releases = await source.GetReleasesAsync(NwjsPlatform.Windows, arch: "x64");

        Assert.Equal("https://mirror.example.com/nwjs/v0.123.0/nwjs-v0.123.0-win-x64.zip", releases[0].MirrorDownloadUrl);
        Assert.Equal(0, handler.GetCallCount(NwjsIndexReleaseSource.MirrorBase + "/")); // 自定义源成功即不再打内置镜像
    }

    [Fact]
    public async Task 官方与镜像均失败_抛待人工异常_不用过期缓存()
    {
        var handler = new FakeHandler()
            .With(NwjsIndexReleaseSource.OfficialIndexUrl, HttpStatusCode.ServiceUnavailable)
            .With(NwjsIndexReleaseSource.MirrorBase + "/", HttpStatusCode.NotFound);
        var source = MakeSource(handler, cachePath: Path.Combine(_tempRoot, "never.json"));

        await Assert.ThrowsAsync<NwjsIndexUnavailableException>(() => source.GetReleasesAsync(NwjsPlatform.Windows, arch: "x64"));
    }

    [Fact]
    public async Task 新鲜缓存命中_不重复请求网络()
    {
        var handler = new FakeHandler().With(NwjsIndexReleaseSource.OfficialIndexUrl, SampleVersionsJson);
        var source = MakeSource(handler, cachePath: Path.Combine(_tempRoot, "versions-cache.json"));

        await source.GetReleasesAsync(NwjsPlatform.Linux, arch: "x64");
        await source.GetReleasesAsync(NwjsPlatform.Linux, arch: "x64");

        Assert.Equal(1, handler.GetCallCount(NwjsIndexReleaseSource.OfficialIndexUrl));
    }

    [Fact]
    public async Task 过期缓存不参与兜底()
    {
        // TTL 置 0:第一次请求后缓存立即过期,网络仍失败时不得回读缓存,必须报错(T2)
        var handler = new FakeHandler()
            .With(NwjsIndexReleaseSource.OfficialIndexUrl, SampleVersionsJson);
        var cachePath = Path.Combine(_tempRoot, "stale-cache.json");
        var source = MakeSource(handler, cachePath: cachePath, cacheTtl: TimeSpan.Zero);
        await source.GetReleasesAsync(NwjsPlatform.Linux, arch: "x64");

        handler.Set(NwjsIndexReleaseSource.OfficialIndexUrl, HttpStatusCode.ServiceUnavailable);
        handler.Set(NwjsIndexReleaseSource.MirrorBase + "/", HttpStatusCode.NotFound);
        await Assert.ThrowsAsync<NwjsIndexUnavailableException>(() => source.GetReleasesAsync(NwjsPlatform.Linux, arch: "x64"));
    }

    // ─────────────────────────── SHA256(T3 可选校验) ───────────────────────────

    [Fact]
    public async Task FetchSha256_解析官方SHASUMS文件行()
    {
        const string shasums = """
        02ea76893eb81766cf3b9c144228215ab3673548aadd001fe69d03b342ebad1e  nwjs-sdk-v0.123.0-linux-x64.tar.gz
        aaaa71515f43a967d0790acabca8461eed2330eaae9deb6c7e71a28704d23e20  nwjs-v0.123.0-linux-x64.tar.gz
        """;
        var handler = new FakeHandler()
            .With(NwjsIndexReleaseSource.OfficialIndexUrl, SampleVersionsJson)
            .With("https://dl.nwjs.io/v0.123.0/SHASUMS256.txt", shasums);
        var source = MakeSource(handler);
        var releases = await source.GetReleasesAsync(NwjsPlatform.Linux, arch: "x64");

        var sha = await source.FetchSha256Async(releases[0]);

        Assert.StartsWith("aaaa", sha);
    }

    // ─────────────────────────── 工具 ───────────────────────────

    private NwjsIndexReleaseSource MakeSource(FakeHandler handler, string? cachePath = null, TimeSpan? cacheTtl = null, string? mirrorBase = null)
    {
        cachePath ??= Path.Combine(_tempRoot, Guid.NewGuid().ToString("N") + ".json");
        return new NwjsIndexReleaseSource(new HttpClient(handler), cacheTtl, cachePath, mirrorBase);
    }

    /// <summary>URL→响应 的假 Handler,并记录每个 URL 的请求次数。</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, (HttpStatusCode Code, string? Body)> _routes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _calls = new(StringComparer.Ordinal);

        public FakeHandler With(string url, string body) { _routes[url] = (HttpStatusCode.OK, body); return this; }

        public FakeHandler With(string url, HttpStatusCode code) { _routes[url] = (code, null); return this; }

        public void Set(string url, HttpStatusCode code) => _routes[url] = (code, null);

        public int GetCallCount(string url) => _calls.GetValueOrDefault(url);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            _calls[url] = _calls.GetValueOrDefault(url) + 1;

            if (!_routes.TryGetValue(url.TrimEnd('/'), out var route) && !_routes.TryGetValue(url, out route))
            {
                throw new InvalidOperationException($"测试未预置的 URL:{url}");
            }

            if (route.Code != HttpStatusCode.OK)
            {
                return Task.FromResult(new HttpResponseMessage(route.Code));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(route.Body!, System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }
}
