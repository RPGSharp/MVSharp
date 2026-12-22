using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MVSharp.Core;
using MVSharp.Core.Nwjs;
using SharpCompress.Common;
using SharpCompress.Writers.Tar;
using SharpCompress.Writers.Zip;
using SharpTarArchive = SharpCompress.Archives.Tar.TarArchive;
using SharpZipArchive = SharpCompress.Archives.Zip.ZipArchive;

namespace MVSharp.Test;

/// <summary>
/// MVProjectPacker 单元测试:三种平台布局、复制规则(除 Game.rpgproject/save 全复制)、
/// package.json 改写、离线正文包(T19)、SHA256 校验(T3)、失败清理半成品、解包路径逃逸防御。
/// 全部使用内存构造的假正文包 + 假 HTTP,不依赖外网。
/// </summary>
public sealed class MVProjectPackerTests : IDisposable
{
    private readonly string _tempRoot;

    private const string WinUrl = "https://dl.nwjs.io/v0.123.0/nwjs-v0.123.0-win-x64.zip";
    private const string LinuxUrl = "https://dl.nwjs.io/v0.123.0/nwjs-v0.123.0-linux-x64.tar.gz";
    private const string MacUrl = "https://dl.nwjs.io/v0.123.0/nwjs-v0.123.0-osx-x64.zip";
    private const string ShaUrl = "https://dl.nwjs.io/v0.123.0/SHASUMS256.txt";

    public MVProjectPackerTests()
    {
        _tempRoot = Directory.CreateTempSubdirectory("mvsharp-pack-").FullName;
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch (IOException) { }
    }

    // ─────────────────────────── Windows 布局 ───────────────────────────

    [Fact]
    public async Task Pack_Windows_平铺运行时_改名exe_改写根packagejson()
    {
        var source = MakeSourceProject();
        var handler = new FakeHttpHandler().With(WinUrl, TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-win-x64/nw.exe"] = "MZ...",
            ["nwjs-v0.123.0-win-x64/nw.dll"] = "dll",
            ["nwjs-v0.123.0-win-x64/locales/en-US.pak"] = "pak",
            ["nwjs-v0.123.0-win-x64/credits.html"] = "<html>",
        }));
        var outDir = OutDir();

        await PackAsync(source, NwjsPlatform.Windows, outDir, Win("zip"), handler);

        Assert.True(File.Exists(Path.Combine(outDir, "Game.exe")));    // nw.exe → Game.exe(T4)
        Assert.True(File.Exists(Path.Combine(outDir, "nw.dll")));
        Assert.True(File.Exists(Path.Combine(outDir, "credits.html")));
        Assert.True(File.Exists(Path.Combine(outDir, "www", "index.html")));
        Assert.True(File.Exists(Path.Combine(outDir, "www", "data", "System.json")));
        Assert.True(Directory.Exists(Path.Combine(outDir, "www", "movies"))); // 已确认:空目录也复制
        Assert.True(File.Exists(Path.Combine(outDir, "www", "movies", ".gitkeep")));
        Assert.False(File.Exists(Path.Combine(outDir, "www", "Game.rpgproject"))); // 排除项
        Assert.False(Directory.Exists(Path.Combine(outDir, "www", "save")));
        Assert.False(File.Exists(Path.Combine(outDir, "Game.desktop")));           // Linux 专属

        var pkg = JsonNode.Parse(File.ReadAllText(Path.Combine(outDir, "package.json")))!.AsObject();
        Assert.Equal("", (string?)pkg["name"]);
        Assert.Equal("www/index.html", (string?)pkg["main"]);
        Assert.Equal("--expose-gc", (string?)pkg["js-flags"]);   // 其余键保留
        Assert.Equal("www/icon/icon.png", (string?)pkg["window"]!["icon"]);
        Assert.False(pkg.ContainsKey("chromium-args"));

        // www 内保留源版 package.json(实测 §0)
        var wwwPkg = JsonNode.Parse(File.ReadAllText(Path.Combine(outDir, "www", "package.json")))!.AsObject();
        Assert.Equal("index.html", (string?)wwwPkg["main"]);
        Assert.Equal("mmre1", (string?)wwwPkg["name"]);
    }

    // ─────────────────────────── Linux 布局 ───────────────────────────

    [Fact]
    public async Task Pack_Linux_tar解压_可执行位_桌面项_KADOKAWA改写()
    {
        var source = MakeSourceProject();
        var handler = new FakeHttpHandler().With(LinuxUrl, TestArchives.TarGz(new()
        {
            ["nwjs-v0.123.0-linux-x64/nw"] = "elf",
            ["nwjs-v0.123.0-linux-x64/lib/libnw.so"] = "so",
            ["nwjs-v0.123.0-linux-x64/credits.html"] = "<html>",
        }));
        var outDir = OutDir();

        await PackAsync(source, NwjsPlatform.Linux, outDir, Win("tar.gz"), handler);

        var nw = Path.Combine(outDir, "nw");
        Assert.True(File.Exists(nw));
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(nw).HasFlag(UnixFileMode.UserExecute), "nw 应具可执行位");
        }

        Assert.True(File.Exists(Path.Combine(outDir, "lib", "libnw.so")));
        Assert.True(File.Exists(Path.Combine(outDir, "icon", "icon.png"))); // 根 icon 副本(实测夹具)

        var desktop = File.ReadAllText(Path.Combine(outDir, "Game.desktop"));
        Assert.Contains("Name=Game", desktop, StringComparison.Ordinal);
        Assert.Contains("Exec=sh -c \"$(dirname %k)/nw\"", desktop, StringComparison.Ordinal);

        var pkg = JsonNode.Parse(File.ReadAllText(Path.Combine(outDir, "package.json")))!.AsObject();
        Assert.Equal("KADOKAWA/RPGMV", (string?)pkg["name"]);
        Assert.Equal("--disable-setuid-sandbox", (string?)pkg["chromium-args"]);
    }

    // ─────────────────────────── macOS 布局 ───────────────────────────

    [Fact]
    public async Task Pack_MacOS_组装bundle_appnw保留源布局_plist改名()
    {
        var source = MakeSourceProject();
        var plist = """
        <?xml version="1.0" encoding="UTF-8"?>
        <plist version="1.0">
        <dict>
        	<key>CFBundleName</key>
        	<string>nwjs</string>
        	<key>CFBundleDisplayName</key>
        	<string>nwjs</string>
        </dict>
        </plist>
        """;
        var handler = new FakeHttpHandler().With(MacUrl, TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/Info.plist"] = plist,
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/MacOS/nwjs"] = "macho",
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/Resources/app.icns"] = "icns",
            ["nwjs-v0.123.0-osx-x64/credits.html"] = "<html>",
        }));
        var outDir = OutDir();

        await PackAsync(source, NwjsPlatform.MacOS, outDir, Win("zip", "osx"), handler);

        var app = Path.Combine(outDir, "Game.app");
        Assert.True(Directory.Exists(app));
        var nwDir = Path.Combine(app, "Contents", "Resources", "app.nw");
        Assert.True(File.Exists(Path.Combine(nwDir, "data", "System.json"))); // 源布局(非 www/)
        Assert.False(File.Exists(Path.Combine(nwDir, "Game.rpgproject")));

        var pkg = JsonNode.Parse(File.ReadAllText(Path.Combine(nwDir, "package.json")))!.AsObject();
        Assert.Equal("index.html", (string?)pkg["main"]); // app.nw 内为源版原样

        var written = File.ReadAllText(Path.Combine(app, "Contents", "Info.plist"));
        Assert.Matches(@"CFBundleName</key>\s*<string>Game</string>", written);
        Assert.True(File.Exists(Path.Combine(outDir, "credits.html")));
    }

    // ─────────────────────────── T19 离线包 / T3 校验 ───────────────────────────

    [Fact]
    public async Task Pack_离线正文包_不发起任何网络下载()
    {
        var source = MakeSourceProject();
        var zipPath = Path.Combine(_tempRoot, "manual-delivery.zip");
        File.WriteAllBytes(zipPath, TestArchives.Zip(new() { ["nwjs-v0.123.0-win-x64/nw.exe"] = "MZ", ["nwjs-v0.123.0-win-x64/nw.dll"] = "d" }));
        var outDir = OutDir();

        // 无任何下载路由的 handler:命中即测试失败,证明走的是人工投递渠道
        await PackAsync(source, NwjsPlatform.Windows, outDir, Win("zip"), new FakeHttpHandler(), packagePath: zipPath);

        Assert.True(File.Exists(Path.Combine(outDir, "Game.exe")));
    }

    [Fact]
    public async Task Pack_Sha256匹配_校验通过()
    {
        var source = MakeSourceProject();
        var archive = TestArchives.Zip(new() { ["nwjs-v0.123.0-win-x64/nw.exe"] = "MZ", ["nwjs-v0.123.0-win-x64/nw.dll"] = "d" });
        var sha = Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant();
        var handler = new FakeHttpHandler()
            .With(WinUrl, archive)
            .With(ShaUrl, $"{sha}  nwjs-v0.123.0-win-x64.zip\n");

        await PackAsync(source, NwjsPlatform.Windows, OutDir(), Win("zip"), handler, verifySha256: true);
    }

    [Fact]
    public async Task Pack_Sha256不匹配_报错并清理输出()
    {
        var source = MakeSourceProject();
        var archive = TestArchives.Zip(new() { ["nwjs-v0.123.0-win-x64/nw.exe"] = "MZ", ["nwjs-v0.123.0-win-x64/nw.dll"] = "d" });
        var handler = new FakeHttpHandler()
            .With(WinUrl, archive)
            .With(ShaUrl, $"{new string('a', 64)}  nwjs-v0.123.0-win-x64.zip\n");
        var outDir = OutDir();

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PackAsync(source, NwjsPlatform.Windows, outDir, Win("zip"), handler, verifySha256: true));

        Assert.Contains("SHA256 校验不匹配", e.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(outDir)); // 半成品已清理
    }

    // ─────────────────────────── 严格检查与清理 ───────────────────────────

    [Fact]
    public async Task Pack_下载源全部失败_报错并清理输出()
    {
        var source = MakeSourceProject();
        var handler = new FakeHttpHandler()
            .With(WinUrl, HttpStatusCode.ServiceUnavailable)
            .With("https://registry.npmmirror.com/-/binary/nwjs/v0.123.0/nwjs-v0.123.0-win-x64.zip", HttpStatusCode.NotFound);
        var outDir = OutDir();

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PackAsync(source, NwjsPlatform.Windows, outDir, Win("zip"), handler));

        Assert.Contains("正文包下载失败", e.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(outDir));
    }

    [Fact]
    public async Task Pack_输出目录非空_拒绝写入()
    {
        var source = MakeSourceProject();
        var outDir = OutDir();
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "existing.txt"), "x");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PackAsync(source, NwjsPlatform.Windows, outDir, Win("zip"), new FakeHttpHandler()));
        Assert.Contains("非空", e.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(outDir, "existing.txt"))); // 用户文件不受影响
    }

    [Fact]
    public async Task Pack_非源工程_拒绝()
    {
        var packaged = MakeDir("fake-packaged");
        File.WriteAllText(Path.Combine(packaged, "package.json"), "{}");

        var project = new MVProject { RootPath = packaged, Kind = MVProjectKind.Packaged, Platform = NwjsPlatform.Windows };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PackAsync(project, NwjsPlatform.Windows, OutDir(), Win("zip"), new FakeHttpHandler()));
    }

    [Fact]
    public async Task Pack_正文包缺主程序_报错清理()
    {
        var source = MakeSourceProject();
        var handler = new FakeHttpHandler().With(WinUrl, TestArchives.Zip(new() { ["nwjs-v0.123.0-win-x64/nw.dll"] = "d" }));
        var outDir = OutDir();

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PackAsync(source, NwjsPlatform.Windows, outDir, Win("zip"), handler));

        Assert.Contains("nw.exe", e.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(outDir));
    }

    // ─────────────────────────── MVArchive ───────────────────────────

    [Fact]
    public void MVArchive_路径逃逸条目_拒绝()
    {
        // BCL 可构造带 ../ 的恶意条目;解压必须拒绝而不是写到目标目录之外
        var zipPath = Path.Combine(_tempRoot, "evil.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("../evil.txt");
            using var stream = entry.Open();
            stream.Write(Encoding.UTF8.GetBytes("nope"));
        }

        var dest = MakeDir("escape-dest");
        var e = Assert.Throws<InvalidOperationException>(() => MVArchive.Extract(zipPath, dest));
        Assert.Contains("越出解压目录", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MVArchive_FindRuntimeRoot_平铺包退回解压根()
    {
        var flat = MakeDir("flat-runtime");
        File.WriteAllText(Path.Combine(flat, "nw.exe"), "x");

        Assert.Equal(flat, MVProjectPacker.FindRuntimeRoot(flat));

        var nested = MakeDir("nested-runtime");
        var inner = Path.Combine(nested, "nwjs-v0.123.0-win-x64");
        Directory.CreateDirectory(inner);
        Assert.Equal(inner, MVProjectPacker.FindRuntimeRoot(nested));
    }

    // ─────────────────────────── 工具 ───────────────────────────

    /// <summary>构造符合严格检查的源工程并识别为 MVProject:data/System.json、index.html、js/rpg_objects.js、package.json(源版)+ 排除项样本。</summary>
    private MVProject MakeSourceProject()
    {
        var root = MakeDir("src-" + Guid.NewGuid().ToString("N")[..8]);
        File.WriteAllText(Path.Combine(root, "Game.rpgproject"), "RPGMV 1.6.3");
        Directory.CreateDirectory(Path.Combine(root, "data"));
        File.WriteAllText(Path.Combine(root, "data", "System.json"), "{}");
        Directory.CreateDirectory(Path.Combine(root, "js"));
        File.WriteAllText(Path.Combine(root, "js", "rpg_objects.js"), "//");
        Directory.CreateDirectory(Path.Combine(root, "icon"));
        File.WriteAllText(Path.Combine(root, "icon", "icon.png"), "png");
        File.WriteAllText(Path.Combine(root, "index.html"), "<html>");
        File.WriteAllText(Path.Combine(root, "package.json"), """
        {
            "name": "mmre1",
            "main": "index.html",
            "js-flags": "--expose-gc",
            "window": { "title": "", "toolbar": false, "width": 816, "height": 624, "icon": "icon/icon.png" }
        }
        """);
        Directory.CreateDirectory(Path.Combine(root, "movies")); // 空目录(实测夹具仅有 .gitkeep,已确认规则:照常复制)
        File.WriteAllText(Path.Combine(root, "movies", ".gitkeep"), "");
        Directory.CreateDirectory(Path.Combine(root, "save"));
        File.WriteAllText(Path.Combine(root, "save", "config.rpgsave"), "{}");
        return MVProject.Detect(root)!;
    }

    private static NwjsRelease Win(string ext, string platformToken = "win") => new()
    {
        Version = new Bases.SemanticVersion(0, 123, 0),
        VersionTag = "v0.123.0",
        Platform = platformToken == "win" ? NwjsPlatform.Windows : platformToken == "osx" ? NwjsPlatform.MacOS : NwjsPlatform.Linux,
        Arch = "x64",
        DownloadUrl = ext == "tar.gz" ? LinuxUrl : platformToken == "osx" ? MacUrl : WinUrl,
        MirrorDownloadUrl = $"https://registry.npmmirror.com/-/binary/nwjs/v0.123.0/nwjs-v0.123.0-{platformToken}-x64.{ext}",
    };

    private Task<MVPackResult> PackAsync(MVProject project, NwjsPlatform platform, string outDir, NwjsRelease release, FakeHttpHandler handler, bool verifySha256 = false, string? packagePath = null)
    {
        var http = new HttpClient(handler);
        var packer = new MVProjectPacker(new NwjsIndexReleaseSource(http, cachePath: Path.Combine(_tempRoot, Guid.NewGuid().ToString("N") + ".json")), http);
        return packer.PackAsync(project, platform, outDir, release,
            new MVPackOptions { VerifySha256 = verifySha256, PackagePath = packagePath });
    }

    private string OutDir() => Path.Combine(_tempRoot, "out-" + Guid.NewGuid().ToString("N")[..8]);

    private string MakeDir(string name) => Directory.CreateDirectory(Path.Combine(_tempRoot, name)).FullName;

}
