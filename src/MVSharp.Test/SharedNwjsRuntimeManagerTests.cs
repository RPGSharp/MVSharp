using MVSharp.Bases;
using MVSharp.Core.Nwjs;

namespace MVSharp.Test;

/// <summary>
/// SharedNwjsRuntimeManager 单元测试(路径 B):三平台安装布局与可执行推导、同卷原子发布
/// (失败不动正式目录)、幂等跳过/Force 重装、列举排序、启动命令生成。全部假 HTTP + 内存正文包。
/// </summary>
public sealed class SharedNwjsRuntimeManagerTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _sharedRoot;

    private const string LinuxUrl = "https://dl.nwjs.io/v0.96.0/nwjs-v0.96.0-linux-x64.tar.gz";
    private const string WinUrl = "https://dl.nwjs.io/v0.96.0/nwjs-v0.96.0-win-x64.zip";
    private const string MacUrl = "https://dl.nwjs.io/v0.96.0/nwjs-v0.96.0-osx-x64.zip";

    public SharedNwjsRuntimeManagerTests()
    {
        _tempRoot = Directory.CreateTempSubdirectory("mvsharp-shared-").FullName;
        _sharedRoot = Path.Combine(_tempRoot, "shared");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch (IOException) { }
    }

    // ─────────────────────────── 安装与布局 ───────────────────────────

    [Fact]
    public async Task Install_Linux_布局平铺_可执行位_命令生成()
    {
        var tar = TestArchives.TarGz(new()
        {
            ["nwjs-v0.96.0-linux-x64/nw"] = "new-elf",
            ["nwjs-v0.96.0-linux-x64/lib/libnw.so"] = "SO",
        });
        var handler = new FakeHttpHandler().With(LinuxUrl, tar);

        var dir = await InstallAsync(NwjsPlatform.Linux, LinuxUrl, handler);

        Assert.Equal(Path.Combine(_sharedRoot, "linux", "0.96.0"), dir);
        Assert.Equal("new-elf", File.ReadAllText(Path.Combine(dir, "nw")));
        Assert.True(File.Exists(Path.Combine(dir, "lib", "libnw.so")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(Path.Combine(dir, "nw")).HasFlag(UnixFileMode.UserExecute));
        }

        var command = SharedNwjsRuntimeManager.LaunchCommand(dir, NwjsPlatform.Linux, Path.Combine(_tempRoot, "proj"));
        Assert.Equal($"'{Path.Combine(dir, "nw")}' '{Path.Combine(_tempRoot, "proj")}'", command);
    }

    [Fact]
    public async Task Install_Windows_可执行推导为nwexe()
    {
        var zip = TestArchives.Zip(new()
        {
            ["nwjs-v0.96.0-win-x64/nw.exe"] = "EXE",
            ["nwjs-v0.96.0-win-x64/nw.dll"] = "DLL",
        });
        var handler = new FakeHttpHandler().With(WinUrl, zip);

        var dir = await InstallAsync(NwjsPlatform.Windows, WinUrl, handler);

        Assert.Equal(Path.Combine(_sharedRoot, "win", "0.96.0"), dir);
        Assert.Equal("EXE", File.ReadAllText(Path.Combine(dir, "nw.exe")));
        Assert.Equal("nw.exe", SharedNwjsRuntimeManager.ExecutableRelativeTo(NwjsPlatform.Windows));
        Assert.Contains("\"", SharedNwjsRuntimeManager.LaunchCommand(dir, NwjsPlatform.Windows, "C:\\games\\p")); // Windows 双引号形态
    }

    [Fact]
    public async Task Install_MacOS_保留app包结构_启动器路径推导()
    {
        var zip = TestArchives.Zip(new()
        {
            ["nwjs-v0.96.0-osx-x64/nwjs.app/Contents/MacOS/nwjs"] = "launcher",
            ["nwjs-v0.96.0-osx-x64/nwjs.app/Contents/Frameworks/nwjs Framework"] = "fw",
            ["nwjs-v0.96.0-osx-x64/credits.html"] = "credits",
        });
        var handler = new FakeHttpHandler().With(MacUrl, zip);

        var dir = await InstallAsync(NwjsPlatform.MacOS, MacUrl, handler);

        Assert.True(File.Exists(Path.Combine(dir, "nwjs.app", "Contents", "MacOS", "nwjs")));
        Assert.True(File.Exists(Path.Combine(dir, "credits.html"))); // 运行时根内容整体平铺
        var info = Assert.Single(SharedNwjsRuntimeManager.ListInstalled(_sharedRoot), i => i.Platform == NwjsPlatform.MacOS);
        Assert.NotNull(info.ExecutablePath); // 推导命中 nwjs.app/Contents/MacOS/nwjs
    }

    [Fact]
    public async Task Install_离线正文包_不发起任何网络下载()
    {
        var zipPath = Path.Combine(_tempRoot, "manual-delivery.zip");
        File.WriteAllBytes(zipPath, TestArchives.Zip(new()
        {
            ["nwjs-v0.96.0-win-x64/nw.exe"] = "EXE",
            ["nwjs-v0.96.0-win-x64/nw.dll"] = "DLL",
        }));
        // 空路由 handler:任何请求命中即抛"测试未预置的 URL",证明走的是 T19 人工投递渠道
        var handler = new FakeHttpHandler();

        var dir = await InstallAsync(NwjsPlatform.Windows, WinUrl, handler,
            new MVSharedRuntimeOptions { RootOverride = _sharedRoot, PackagePath = zipPath });

        Assert.Equal("EXE", File.ReadAllText(Path.Combine(dir, "nw.exe")));
        Assert.Contains(SharedNwjsRuntimeManager.ListInstalled(_sharedRoot),
            i => i.Platform == NwjsPlatform.Windows && i.Version.ToString() == "0.96.0");
    }

    [Fact]
    public async Task Install_离线包文件不存在_明确报错且不动正式目录()
    {
        // 内核安装失败统一包装为 InvalidOperationException(退出码 7 语义),原始原因保留在消息里
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InstallAsync(NwjsPlatform.Windows, WinUrl, new FakeHttpHandler(),
                new MVSharedRuntimeOptions { RootOverride = _sharedRoot, PackagePath = Path.Combine(_tempRoot, "not-exist.zip") }));

        Assert.Contains("人工投递的正文包不存在", e.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_sharedRoot, "win", "0.96.0")));
        Assert.Empty(Directory.EnumerateDirectories(_sharedRoot, ".staging-*")); // staging 已清理
    }

    // ─────────────────────────── 幂等与失败原子性 ───────────────────────────

    [Fact]
    public async Task Install_重复安装_幂等跳过不重复下载()
    {
        var tar = TestArchives.TarGz(new() { ["nwjs-v0.96.0-linux-x64/nw"] = "new-elf" });
        var handler = new FakeHttpHandler().With(LinuxUrl, tar);

        var first = await InstallAsync(NwjsPlatform.Linux, LinuxUrl, handler);
        var second = await InstallAsync(NwjsPlatform.Linux, LinuxUrl, handler);

        Assert.Equal(first, second);
        Assert.Equal(1, handler.GetCallCount(LinuxUrl)); // 已存在时不再取包
    }

    [Fact]
    public async Task Install_Force_重装覆盖()
    {
        var tar = TestArchives.TarGz(new() { ["nwjs-v0.96.0-linux-x64/nw"] = "new-elf" });
        var handler = new FakeHttpHandler().With(LinuxUrl, tar);
        await InstallAsync(NwjsPlatform.Linux, LinuxUrl, handler);
        File.WriteAllText(Path.Combine(_sharedRoot, "linux", "0.96.0", "stray.txt"), "leftover");

        var dir = await InstallAsync(NwjsPlatform.Linux, LinuxUrl, handler, new MVSharedRuntimeOptions { RootOverride = _sharedRoot, Force = true });

        Assert.False(File.Exists(Path.Combine(dir, "stray.txt"))); // 整目录删除重装
        Assert.Equal(2, handler.GetCallCount(LinuxUrl));
    }

    [Fact]
    public async Task Install_坏包_正式目录零影响无staging残留()
    {
        // 正文包不是合法 zip:解压阶段抛错
        var handler = new FakeHttpHandler().With(WinUrl, "not-a-zip");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InstallAsync(NwjsPlatform.Windows, WinUrl, handler,
                new MVSharedRuntimeOptions { RootOverride = _sharedRoot, PackagePath = null },
                new NwjsRelease
                {
                    Version = new SemanticVersion(0, 96, 0),
                    VersionTag = "v0.96.0",
                    Platform = NwjsPlatform.Windows,
                    Arch = "x64",
                    DownloadUrl = WinUrl,
                    MirrorDownloadUrl = WinUrl,
                }));

        Assert.Contains("共享运行时安装失败(正式目录未受影响)", e.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_sharedRoot, "win", "0.96.0")));
        Assert.Empty(Directory.EnumerateDirectories(_sharedRoot, ".staging-*")); // staging 已清理
        Assert.Contains("安装失败", e.Message, StringComparison.Ordinal);
    }

    // ─────────────────────────── 列举 ───────────────────────────

    [Fact]
    public void ListInstalled_降序_非版本目录忽略_缺可执行仍列出()
    {
        var linux = Path.Combine(_sharedRoot, "linux");
        foreach (var v in new[] { "0.29.0", "0.96.0" })
        {
            Directory.CreateDirectory(Path.Combine(linux, v));
            File.WriteAllText(Path.Combine(linux, v, "nw"), "elf");
        }

        Directory.CreateDirectory(Path.Combine(linux, "0.29.0-missing")); // 非版本目录
        File.WriteAllText(Path.Combine(linux, "junk.txt"), "x");
        var winV = Path.Combine(_sharedRoot, "win", "0.97.0");
        Directory.CreateDirectory(winV); // 无 nw.exe:可执行推导为 null 但仍应列出

        var infos = SharedNwjsRuntimeManager.ListInstalled(_sharedRoot);

        Assert.Equal(["0.97.0", "0.96.0", "0.29.0"], infos.Select(i => i.Version.ToString()).ToArray());
        Assert.Null(infos[0].ExecutablePath);
        Assert.NotNull(infos[1].ExecutablePath);
    }

    [Fact]
    public async Task LaunchCommand_可执行缺失_明确报错指路force()
    {
        var tar = TestArchives.TarGz(new() { ["nwjs-v0.96.0-linux-x64/nw"] = "new-elf" });
        var dir = await InstallAsync(NwjsPlatform.Linux, LinuxUrl, new FakeHttpHandler().With(LinuxUrl, tar));
        Directory.CreateDirectory(Path.Combine(_sharedRoot, "linux", "0.50.0")); // 空壳版本(无 nw 可执行)

        var e = Assert.Throws<InvalidOperationException>(() =>
            SharedNwjsRuntimeManager.LaunchCommand(Path.Combine(_sharedRoot, "linux", "0.50.0"), NwjsPlatform.Linux, _tempRoot));

        Assert.Contains("runtime install --force", e.Message, StringComparison.Ordinal);
        Assert.Equal("new-elf", File.ReadAllText(Path.Combine(dir, "nw"))); // 正常版本不受影响
    }

    // ─────────────────────────── 工具 ───────────────────────────

    private Task<string> InstallAsync(NwjsPlatform platform, string url, FakeHttpHandler handler,
        MVSharedRuntimeOptions? options = null, NwjsRelease? release = null)
    {
        var http = new HttpClient(handler);
        var index = new NwjsIndexReleaseSource(http, cachePath: Path.Combine(_tempRoot, Guid.NewGuid().ToString("N") + ".json"));
        var manager = new SharedNwjsRuntimeManager(index, http);
        var target = release ?? new NwjsRelease
        {
            Version = new SemanticVersion(0, 96, 0),
            VersionTag = "v0.96.0",
            Platform = platform,
            Arch = "x64",
            DownloadUrl = url,
            MirrorDownloadUrl = url,
        };
        return manager.InstallAsync(platform, target,
            options ?? new MVSharedRuntimeOptions { RootOverride = _sharedRoot }, cancellationToken: CancellationToken.None);
    }
}
