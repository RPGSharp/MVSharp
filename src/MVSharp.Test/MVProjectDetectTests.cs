using MVSharp.Core;
using MVSharp.Core.Nwjs;

namespace MVSharp.Test;

/// <summary>
/// MVProject.Detect 的单元测试:
///   - 用临时目录合成五种布局形态,验证识别规则(大小写敏感、严格结构检查);
///   - 另对 ~/owner/developer/demo 真实夹具做端到端校验(不存在时自动跳过,见 FixturePaths)。
/// </summary>
public sealed class MVProjectDetectTests : IDisposable
{
    private readonly string _tempRoot;

    public MVProjectDetectTests()
    {
        _tempRoot = Directory.CreateTempSubdirectory("mvsharp-test-").FullName;
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch (IOException) { /* 临时目录清理失败不影响结论 */ }
    }

    // ─────────────────────────── 合成结构 ───────────────────────────

    [Fact]
    public void Detect_源工程_Rpgproject标志()
    {
        var dir = MakeDir();
        File.WriteAllText(Path.Combine(dir, "Game.rpgproject"), "RPGMV 1.6.3");

        var p = MVProject.Detect(dir);

        Assert.NotNull(p);
        Assert.Equal(MVProjectKind.Source, p!.Kind);
        Assert.Equal("1.6.3", p.EditorVersion);
        Assert.Null(p.Platform);
    }

    [Fact]
    public void Detect_Rpgproject前缀非RPGMV_直接拒绝()
    {
        // MZ 等引擎的工程文件不会以 RPGMV 开头 → 不猜测,返回 null(已确认 T9)
        var dir = MakeDir();
        File.WriteAllText(Path.Combine(dir, "Game.rpgproject"), "RPGMZ 1.0.0");

        Assert.Null(MVProject.Detect(dir));
    }

    [Fact]
    public void Detect_Windows打包_平铺运行时()
    {
        var dir = MakeWindowsPackaged();

        var p = MVProject.Detect(dir);

        Assert.NotNull(p);
        Assert.Equal(MVProjectKind.Packaged, p!.Kind);
        Assert.Equal(NwjsPlatform.Windows, p.Platform);
        Assert.Equal(0, p.CurrentNwjsVersion?.Major);
        Assert.Equal(29, p.CurrentNwjsVersion?.Minor);
        Assert.Equal(0, p.CurrentNwjsVersion?.Patch);
    }

    [Fact]
    public void Detect_Linux打包_lib目录运行时()
    {
        var dir = MakeLinuxPackaged();

        var p = MVProject.Detect(dir);

        Assert.NotNull(p);
        Assert.Equal(NwjsPlatform.Linux, p!.Platform);
        Assert.Equal("0.29.0", p.CurrentNwjsVersion?.ToString());
    }

    [Fact]
    public void Detect_macOS打包_app内app_nw()
    {
        var dir = MakeDir();
        var app = Path.Combine(dir, "Game.app");
        CreateFile(Path.Combine(app, "Contents", "Resources", "app.nw", "data", "System.json"), "{}");
        CreateFile(Path.Combine(app, "Contents", "Resources", "app.nw", "index.html"), "<html></html>");
        Directory.CreateDirectory(Path.Combine(app, "Contents", "Versions", "65.0.3325.146"));

        var p = MVProject.Detect(dir);

        Assert.NotNull(p);
        Assert.Equal(NwjsPlatform.MacOS, p!.Platform);
        Assert.Equal(app, p.MacAppBundlePath);
        // macOS 版本需索引 components.chromium 反查,Detect 阶段留空(T12)
        Assert.Null(p.CurrentNwjsVersion);
    }

    [Fact]
    public void Detect_MobileBrowser纯数据导出()
    {
        var dir = MakeDir();
        CreateFile(Path.Combine(dir, "www", "data", "System.json"), "{}");
        CreateFile(Path.Combine(dir, "www", "package.json"), "{\"main\":\"index.html\"}");

        var p = MVProject.Detect(dir);

        Assert.NotNull(p);
        Assert.Equal(MVProjectKind.DataOnlyExport, p!.Kind);
    }

    [Fact]
    public void Detect_空目录返回null()
    {
        Assert.Null(MVProject.Detect(MakeDir()));
    }

    [Fact]
    public void Detect_大小写敏感_Linux口径统一()
    {
        // System.json 必须首字母大写;data/system.json 不算(实测踩坑记录,§8 大小写敏感)
        var dir = MakeDir();
        CreateFile(Path.Combine(dir, "package.json"), "{\"main\":\"www/index.html\"}");
        CreateFile(Path.Combine(dir, "www", "data", "system.json"), "{}");
        CreateFile(Path.Combine(dir, "nw.dll"), FakeNwDllBytes());

        Assert.Null(MVProject.Detect(dir));
    }

    [Fact]
    public void Detect_packageJson主入口不符_不判为打包目录()
    {
        var dir = MakeDir();
        CreateFile(Path.Combine(dir, "package.json"), "{\"main\":\"index.html\"}");
        CreateFile(Path.Combine(dir, "www", "data", "System.json"), "{}");
        CreateFile(Path.Combine(dir, "nw.dll"), FakeNwDllBytes());

        // 既非打包(主入口不对),也无 www/package.json 源版副本 → 不属于任何形态
        Assert.Null(MVProject.Detect(dir));
    }

    [Fact]
    public void ValidateSourceProject_合格源工程_无问题清单()
    {
        var dir = MakeDir();
        File.WriteAllText(Path.Combine(dir, "Game.rpgproject"), "RPGMV 1.6.3");
        CreateFile(Path.Combine(dir, "data", "System.json"), "{}");
        CreateFile(Path.Combine(dir, "index.html"), "<html></html>");
        CreateFile(Path.Combine(dir, "js", "rpg_objects.js"), "//");

        var problems = new List<string>();
        Assert.True(MVProject.ValidateSourceProject(dir, problems));
        Assert.Empty(problems);
    }

    [Fact]
    public void ValidateSourceProject_缺标配文件_列出缺失路径()
    {
        var dir = MakeDir();
        File.WriteAllText(Path.Combine(dir, "Game.rpgproject"), "RPGMV 1.6.3");
        // 缺 data/System.json、index.html、js/rpg_objects.js

        var problems = new List<string>();
        Assert.False(MVProject.ValidateSourceProject(dir, problems));
        Assert.Equal(3, problems.Count);
        Assert.All(problems, msg => Assert.Contains(dir, msg));
    }

    [Fact]
    public void ResolveMacOSVersion_Chromium目录名经索引反查()
    {
        var dir = MakeDir();
        var app = Path.Combine(dir, "Game.app");
        CreateFile(Path.Combine(app, "Contents", "Resources", "app.nw", "data", "System.json"), "{}");
        Directory.CreateDirectory(Path.Combine(app, "Contents", "Versions", "65.0.3325.146"));

        var releases = new[]
        {
            NewRelease("0.29.0", chromium: "65.0.3325.146"),
            NewRelease("0.32.0", chromium: "65.0.3325.146"), // 同 Chromium 时需完整串仍唯一;此处演示取最新命中
        };

        var v = NwjsRuntimeVersionProbe.ResolveMacOSVersion(app, releases);

        // 实测基线:65.0.3325.146 → nw.js 0.29 代;First 命中即返回,不猜测(T12)
        Assert.Equal("0.29.0", v?.ToString());
    }

    [Fact]
    public void ProbeLinux_0_96_webkit_ver紧邻形态_命中()
    {
        var dir = MakeDir();
        CreateFile(Path.Combine(dir, "package.json"), "{\"main\":\"www/index.html\",\"name\":\"KADOKAWA/RPGMV\"}");
        CreateFile(Path.Combine(dir, "www", "data", "System.json"), "{}");
        // 实测 0.96 形态:"0.96.0\x00%webkit_ver"(版本串后无 "nw",T12 人工确认接受该标记)
        CreateFile(Path.Combine(dir, "lib", "libnw.so"), "junk\u00000.96.0\u0000%webkit_ver\u0000tracking\u0000junk");

        var project = MVProject.Detect(dir);

        Assert.Equal("0.96.0", project?.CurrentNwjsVersion?.ToString());
    }

    [Fact]
    public void ProbeLinux_版本串后无nw标记_仍不猜返回null()
    {
        var dir = MakeDir();
        CreateFile(Path.Combine(dir, "package.json"), "{\"main\":\"www/index.html\",\"name\":\"KADOKAWA/RPGMV\"}");
        CreateFile(Path.Combine(dir, "www", "data", "System.json"), "{}");
        CreateFile(Path.Combine(dir, "lib", "libnw.so"), "junk\u00000.99.9\u0000some-other-component\u0000junk");

        Assert.Null(NwjsRuntimeVersionProbe.ProbeLinux(dir));
    }

    [Fact]
    public void ProbeLinux_0_122_内嵌JS片段形态_命中()
    {
        var dir = MakeDir();
        CreateFile(Path.Combine(dir, "package.json"), "{\"main\":\"www/index.html\",\"name\":\"KADOKAWA/RPGMV\"}");
        CreateFile(Path.Combine(dir, "www", "data", "System.json"), "{}");
        // 实测 0.122 形态:独立串 "0.122.0\0" 后 12 字节为 appLaunch…(无标记),
        // 但编译进 process.versions['nw'] = '0.122.0'; 片段(T12 人工确认 2026-12-22)
        CreateFile(Path.Combine(dir, "lib", "libnw.so"),
            "junk\u00000.122.0\u0000appLaunchAtStartupLabel\u0000junk process.versions['nw'] = '0.122.0';\u0000RuntimeEnabled");

        var project = MVProject.Detect(dir);

        Assert.Equal("0.122.0", project?.CurrentNwjsVersion?.ToString());
    }

    [Fact]
    public void ProbeLinux_片段不存在_不误报()
    {
        var dir = MakeDir();
        CreateFile(Path.Combine(dir, "package.json"), "{\"main\":\"www/index.html\",\"name\":\"KADOKAWA/RPGMV\"}");
        CreateFile(Path.Combine(dir, "www", "data", "System.json"), "{}");
        // 仅相似串(键名不同/无分号)不得命中
        CreateFile(Path.Combine(dir, "lib", "libnw.so"),
            "process.versions['node'] = '0.122.0';process.versions[\"nw\"] = \"0.122.0\";junk\u00000.122.0\u0000app");

        Assert.Null(NwjsRuntimeVersionProbe.ProbeLinux(dir));
    }

    // ─────────────────────────── 真实夹具(存在才跑) ───────────────────────────

    /// <summary>人工提供的五平台打包夹具根目录(demo/)。</summary>
    private static readonly string? DemoRoot =
        File.Exists(Path.Combine(FindDemoRoot(), "mmre1", "Game.rpgproject")) ? FindDemoRoot() : null;

    private static string FindDemoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "demo"));

    [Fact]
    public void Detect_真实夹具_六目录形态全对()
    {
        if (DemoRoot is null)
        {
            return; // 本机外环境无夹具,跳过(本地必须跑通)
        }

        Assert.Equal(MVProjectKind.Source, MVProject.Detect(Path.Combine(DemoRoot, "mmre1"))!.Kind);
        Assert.Equal(NwjsPlatform.Windows, MVProject.Detect(Path.Combine(DemoRoot, "Windows", "mmre1"))!.Platform);
        Assert.Equal(NwjsPlatform.Linux, MVProject.Detect(Path.Combine(DemoRoot, "Linux", "mmre1"))!.Platform);
        Assert.Equal(NwjsPlatform.MacOS, MVProject.Detect(Path.Combine(DemoRoot, "Macos", "mmre1"))!.Platform);
        Assert.Equal(MVProjectKind.DataOnlyExport, MVProject.Detect(Path.Combine(DemoRoot, "Mobile", "mmre1"))!.Kind);
        Assert.Equal(MVProjectKind.DataOnlyExport, MVProject.Detect(Path.Combine(DemoRoot, "Browser", "mmre1"))!.Kind);
    }

    [Fact]
    public void Detect_真实夹具_Windows与Linux版本均为0_29_0()
    {
        if (DemoRoot is null)
        {
            return;
        }

        var win = MVProject.Detect(Path.Combine(DemoRoot, "Windows", "mmre1"));
        var linux = MVProject.Detect(Path.Combine(DemoRoot, "Linux", "mmre1"));

        Assert.Equal("0.29.0", win!.CurrentNwjsVersion!.ToString());
        Assert.Equal("0.29.0", linux!.CurrentNwjsVersion!.ToString());
    }

    // ─────────────────────────── 工具方法 ───────────────────────────

    private string MakeDir() => Directory.CreateDirectory(Path.Combine(_tempRoot, Guid.NewGuid().ToString("N"))).FullName;

    private static void CreateFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private string MakeWindowsPackaged()
    {
        var dir = MakeDir();
        CreateFile(Path.Combine(dir, "package.json"), "{\"main\":\"www/index.html\",\"name\":\"\"}");
        CreateFile(Path.Combine(dir, "www", "data", "System.json"), "{}");
        CreateFile(Path.Combine(dir, "nw.dll"), FakeNwDllBytes());
        return dir;
    }

    private string MakeLinuxPackaged()
    {
        var dir = MakeDir();
        CreateFile(Path.Combine(dir, "package.json"), "{\"main\":\"www/index.html\",\"name\":\"KADOKAWA/RPGMV\"}");
        CreateFile(Path.Combine(dir, "www", "data", "System.json"), "{}");
        CreateFile(Path.Combine(dir, "lib", "libnw.so"), FakeNwSoBytes());
        return dir;
    }

    /// <summary>模拟 nw.dll 关键上下文:"%ver" 前缀 + NUL 分隔版本串 + "nwver" 后继(实测 0.29 包形态)。
    /// 注:必须用 \u0000 而非 \x00,C# 的 \x 十六进制转义会贪婪吞掉版本串开头的 0。</summary>
    private static string FakeNwDllBytes() => "junk\u0000%ver\u0000" + "0.29.0" + "\u0000nwver\u0000junk";

    /// <summary>模拟 libnw.so 关键上下文:版本串后紧跟 "nw."(实测形态)。</summary>
    private static string FakeNwSoBytes() => "junk\u0000" + "0.29.0" + "\u0000nw.Screen\u0000junk";

    private static NwjsRelease NewRelease(string version, string chromium) => new()
    {
        Version = Bases.SemanticVersion.TryParse(version, out var v) ? v!.Value : throw new ArgumentException(version),
        VersionTag = "v" + version,
        Platform = NwjsPlatform.MacOS,
        Arch = "x64",
        DownloadUrl = $"https://dl.nwjs.io/v{version}/nwjs-v{version}-osx-x64.zip",
        MirrorDownloadUrl = $"https://registry.npmmirror.com/-/binary/nwjs/v{version}/nwjs-v{version}-osx-x64.zip",
        ChromiumVersion = chromium,
    };
}
