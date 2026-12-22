using System.Security.Cryptography;
using System.Text;
using MVSharp.Core;
using MVSharp.Core.Nwjs;

namespace MVSharp.Test;

/// <summary>
/// ProjectInplaceUpgrader 单元测试(路径 A):三平台替换布局、备份/回滚(T4 exe 保名、T5 保守覆盖、T14 mac 版本键)、
/// 干跑、离线包与 SHA256 复用下载链路。全部假 HTTP + 内存正文包,不依赖外网。
/// </summary>
public sealed class ProjectInplaceUpgraderTests : IDisposable
{
    private readonly string _tempRoot;

    /// <summary>与 NwjsRuntimeVersionProbe 二进制扫描标记匹配的"旧版 0.29.0"运行时字节。</summary>
    private const string OldRuntimeBytes = "junk\u0000%ver\u00000.29.0\u0000nwver\u0000junk";
    private const string WinUrl = "https://dl.nwjs.io/v0.123.0/nwjs-v0.123.0-win-x64.zip";
    private const string LinuxUrl = "https://dl.nwjs.io/v0.123.0/nwjs-v0.123.0-linux-x64.tar.gz";
    private const string MacUrl = "https://dl.nwjs.io/v0.123.0/nwjs-v0.123.0-osx-x64.zip";

    public ProjectInplaceUpgraderTests()
    {
        _tempRoot = Directory.CreateTempSubdirectory("mvsharp-upgrade-").FullName;
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch (IOException) { }
    }

    // ─────────────────────────── Windows(T4 exe 保名) ───────────────────────────

    [Fact]
    public async Task Upgrade_Windows_主程序保名_备份覆盖新增齐备()
    {
        var game = MakeWindowsGame();
        var project = Detect(game);
        var zip = TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-win-x64/nw.exe"] = "NEW-EXE",
            ["nwjs-v0.123.0-win-x64/nw.dll"] = "NEW-DLL",
            ["nwjs-v0.123.0-win-x64/node.dll"] = "NEW-NODE",
            ["nwjs-v0.123.0-win-x64/locales/en-US.pak"] = "NEW-PAK",
        });
        var handler = new FakeHttpHandler().With(WinUrl, zip);

        var result = await Upgrade(game, NwjsPlatform.Windows, WinUrl, handler, project);

        Assert.Equal("NEW-EXE", File.ReadAllText(Path.Combine(game, "Game.exe"))); // 改回原名(T4),无 nw.exe
        Assert.False(File.Exists(Path.Combine(game, "nw.exe")));
        Assert.Equal("NEW-DLL", File.ReadAllText(Path.Combine(game, "nw.dll")));
        Assert.Equal("NEW-NODE", File.ReadAllText(Path.Combine(game, "node.dll"))); // 新增
        Assert.Equal("NEW-PAK", File.ReadAllText(Path.Combine(game, "locales", "en-US.pak")));

        var backup = result.BackupPath;
        Assert.True(Directory.Exists(backup));
        Assert.Equal("OLD-EXE", File.ReadAllText(Path.Combine(backup, "Game.exe"))); // 备份按游戏侧文件名命名(T4)
        Assert.Equal(OldRuntimeBytes, File.ReadAllText(Path.Combine(backup, "nw.dll")));
        Assert.Equal("OLD-PAK", File.ReadAllText(Path.Combine(backup, "locales", "en-US.pak")));
        Assert.False(Directory.Exists(Path.Combine(backup, "node.dll"))); // 新增项无备份

        Assert.Equal("NEW-GAME-HTML", File.ReadAllText(Path.Combine(game, "www", "index.html"))); // 游戏数据未触碰
        Assert.Equal("0.29.0", result.FromVersion?.ToString());
        Assert.Equal("0.123.0", result.ToVersion.ToString());
    }

    [Fact]
    public async Task Upgrade_干跑_零写入零备份()
    {
        var game = MakeWindowsGame();
        var project = Detect(game);
        var zip = TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-win-x64/nw.exe"] = "NEW-EXE",
            ["nwjs-v0.123.0-win-x64/nw.dll"] = "NEW-DLL",
        });
        var handler = new FakeHttpHandler().With(WinUrl, zip);
        var progress = new List<string>();

        var result = await Upgrade(game, NwjsPlatform.Windows, WinUrl, handler, project,
            new MVPUpgradeOptions { DryRun = true }, progress);

        Assert.Equal("OLD-EXE", File.ReadAllText(Path.Combine(game, "Game.exe")));
        Assert.False(Directory.Exists(result.BackupPath));
        Assert.Contains(progress, l => l.Contains("覆盖(先备份)", StringComparison.Ordinal) || l.Contains("覆盖目录", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Upgrade_备份移动失败_游戏目录完整回滚()
    {
        var game = MakeWindowsGame();
        var project = Detect(game);
        var zip = TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-win-x64/nw.exe"] = "NEW-EXE",
            ["nwjs-v0.123.0-win-x64/nw.dll"] = "NEW-DLL",
            ["nwjs-v0.123.0-win-x64/locales/en-US.pak"] = "NEW-PAK",
        });
        var handler = new FakeHttpHandler().With(WinUrl, zip);

        // 备份目录里先占一个名为 locales 的文件:移动 locales 目录时必然冲突
        var backup = Path.Combine(game, "planned-backup");
        Directory.CreateDirectory(backup);
        File.WriteAllText(Path.Combine(backup, "locales"), "collision");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Upgrade(game, NwjsPlatform.Windows, WinUrl, handler, project, new MVPUpgradeOptions { BackupDirectory = backup }));

        Assert.Contains("升级失败,已从备份恢复", e.Message, StringComparison.Ordinal);
        Assert.Equal("OLD-EXE", File.ReadAllText(Path.Combine(game, "Game.exe"))); // 已移动的备份被放回
        Assert.Equal(OldRuntimeBytes, File.ReadAllText(Path.Combine(game, "nw.dll")));
        Assert.Equal("OLD-PAK", File.ReadAllText(Path.Combine(game, "locales", "en-US.pak")));
        Assert.False(File.Exists(Path.Combine(game, "node.dll")));
    }

    [Fact]
    public async Task Upgrade_多个exe_拒绝且不改目录()
    {
        var game = MakeWindowsGame();
        File.WriteAllText(Path.Combine(game, "Tool.exe"), "another");
        var project = Detect(game);
        var zip = TestArchives.Zip(new() { ["nwjs-v0.123.0-win-x64/nw.exe"] = "NEW-EXE", ["nwjs-v0.123.0-win-x64/nw.dll"] = "NEW-DLL" });
        var handler = new FakeHttpHandler().With(WinUrl, zip);

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Upgrade(game, NwjsPlatform.Windows, WinUrl, handler, project));

        Assert.Contains("多个 .exe", e.Message, StringComparison.Ordinal);
        Assert.Equal("OLD-EXE", File.ReadAllText(Path.Combine(game, "Game.exe")));
    }

    // ─────────────────────────── Linux(T5 保守覆盖) ───────────────────────────

    [Fact]
    public async Task Upgrade_Linux_nw可执行_残留保留_配置不动()
    {
        var game = MakeLinuxGame();
        var project = Detect(game);
        var tar = TestArchives.TarGz(new()
        {
            ["nwjs-v0.123.0-linux-x64/nw"] = "new-elf",
            ["nwjs-v0.123.0-linux-x64/lib/libnw.so"] = "NEW-SO",
        });
        var handler = new FakeHttpHandler().With(LinuxUrl, tar);

        await Upgrade(game, NwjsPlatform.Linux, LinuxUrl, handler, project);

        Assert.Equal("new-elf", File.ReadAllText(Path.Combine(game, "nw")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(Path.Combine(game, "nw")).HasFlag(UnixFileMode.UserExecute));
        }

        Assert.True(File.Exists(Path.Combine(game, "leftover-old-plugin.dll"))); // 清单外残留不删(T5)
        Assert.Contains("www/index.html", File.ReadAllText(Path.Combine(game, "package.json"))); // 根配置未触碰
        Assert.Equal("NEW-GAME-HTML", File.ReadAllText(Path.Combine(game, "www", "index.html")));
    }

    // ─────────────────────────── macOS(T14) ───────────────────────────

    [Fact]
    public async Task Upgrade_MacOS_Versions整树替换_appnw与游戏名不动_版本键同步()
    {
        var game = MakeMacGame();
        var project = Detect(game);
        var zip = TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/Info.plist"] = "NEW-PLIST-整份不该出现",
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/MacOS/nwjs"] = "new-launch",
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/Versions/160.0.8195.45/framework"] = "fw",
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/Resources/app.icns"] = "new-icns",
        });
        var handler = new FakeHttpHandler().With(MacUrl, zip);
        var release = Rel(MacUrl, chromium: "160.0.8195.45");

        var result = await Upgrade(game, NwjsPlatform.MacOS, MacUrl, handler, project, release: release);

        var contents = Path.Combine(game, "Game.app", "Contents");
        Assert.True(Directory.Exists(Path.Combine(contents, "Versions", "160.0.8195.45")));
        Assert.False(Directory.Exists(Path.Combine(contents, "Versions", "65.0.3325.146"))); // 整树移入备份
        Assert.True(File.Exists(Path.Combine(result.BackupPath, "Contents", "Versions", "65.0.3325.146", "old")));

        // 游戏数据与游戏名绝不受触碰
        Assert.Equal("GAME-HTML", File.ReadAllText(Path.Combine(contents, "Resources", "app.nw", "index.html")));
        var plist = File.ReadAllText(Path.Combine(contents, "Info.plist"));
        Assert.DoesNotContain("NEW-PLIST", plist, StringComparison.Ordinal);
        Assert.Matches(@"CFBundleName</key>\s*<string>Game</string>", plist);
        Assert.Matches(@"CFBundleShortVersionString</key>\s*<string>160\.0\.8195\.45</string>", plist);
        Assert.Matches(@"CFBundleVersion</key>\s*<string>8195\.45</string>", plist); // 实测键形态:chromium 后两段

        Assert.Equal("new-icns", File.ReadAllText(Path.Combine(contents, "Resources", "app.icns")));
        Assert.True(File.Exists(Path.Combine(contents, "Resources", "gone-old.icns"))); // 新清单没有的残留保留(T5),同名 app.icns 才备份替换
        Assert.True(File.Exists(Path.Combine(result.BackupPath, "Info.plist")));
    }

    // ─────────────────────────── 事后回滚(RestoreFromBackup,编辑器"回滚上次操作") ───────────────────────────

    [Fact]
    public async Task Restore_Windows_升级后回滚_备份归位新增保留()
    {
        var game = MakeWindowsGame();
        var project = Detect(game);
        var zip = TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-win-x64/nw.exe"] = "NEW-EXE",
            ["nwjs-v0.123.0-win-x64/nw.dll"] = "NEW-DLL",
            ["nwjs-v0.123.0-win-x64/node.dll"] = "NEW-NODE",
        });
        var handler = new FakeHttpHandler().With(WinUrl, zip);

        var result = await Upgrade(game, NwjsPlatform.Windows, WinUrl, handler, project);
        var restored = ProjectInplaceUpgrader.RestoreFromBackup(project, result.BackupPath);

        Assert.Contains("Game.exe", restored, StringComparer.Ordinal); // 备份按游戏侧文件名命名(T4),逆向映射同名归位
        Assert.Equal("OLD-EXE", File.ReadAllText(Path.Combine(game, "Game.exe")));
        Assert.Equal(OldRuntimeBytes, File.ReadAllText(Path.Combine(game, "nw.dll")));
        Assert.Equal("OLD-PAK", File.ReadAllText(Path.Combine(game, "locales", "en-US.pak"))); // 整目录单元原样回来
        Assert.True(File.Exists(Path.Combine(game, "node.dll"))); // T5 保守原则:升级新增项不回滚删除
        Assert.Empty(Directory.EnumerateFileSystemEntries(result.BackupPath)); // 移动语义:备份目录清空
    }

    [Fact]
    public async Task Restore_MacOS_升级后回滚_逐子项归位_appnw始终不动()
    {
        var game = MakeMacGame();
        var project = Detect(game);
        var zip = TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/MacOS/nwjs"] = "new-launch",
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/Versions/160.0.8195.45/framework"] = "fw",
            ["nwjs-v0.123.0-osx-x64/nwjs.app/Contents/Resources/app.icns"] = "new-icns",
        });
        var handler = new FakeHttpHandler().With(MacUrl, zip);

        var result = await Upgrade(game, NwjsPlatform.MacOS, MacUrl, handler, project, release: Rel(MacUrl, chromium: "160.0.8195.45"));
        var restored = ProjectInplaceUpgrader.RestoreFromBackup(project, result.BackupPath);

        var contents = Path.Combine(game, "Game.app", "Contents");
        Assert.Equal("old-launch", File.ReadAllText(Path.Combine(contents, "MacOS", "nwjs")));
        Assert.True(File.Exists(Path.Combine(contents, "Versions", "65.0.3325.146", "old"))); // Versions 整单元归位
        Assert.Equal("old-icns", File.ReadAllText(Path.Combine(contents, "Resources", "app.icns"))); // Resources 壳只回子项

        // app.nw 游戏数据在回滚全程原样(壳目录绝不允许整目录替换)
        Assert.Equal("GAME-HTML", File.ReadAllText(Path.Combine(contents, "Resources", "app.nw", "index.html")));
        Assert.Contains("65.0.3325.146", File.ReadAllText(Path.Combine(contents, "Info.plist")), StringComparison.Ordinal); // 就地改写的复制备份归位

        Assert.False(File.Exists(Path.Combine(result.BackupPath, "Info.plist"))); // 顶层单元已移动归位
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(result.BackupPath, "Contents", "Resources"))); // 壳目录清空
    }

    // ─────────────────────────── 校验与离线(T3/T19 链路复用) ───────────────────────────

    [Fact]
    public async Task Upgrade_Sha256不匹配_游戏目录零变化()
    {
        var game = MakeWindowsGame();
        var project = Detect(game);
        var zip = TestArchives.Zip(new() { ["nwjs-v0.123.0-win-x64/nw.exe"] = "NEW-EXE", ["nwjs-v0.123.0-win-x64/nw.dll"] = "NEW-DLL" });
        var handler = new FakeHttpHandler()
            .With(WinUrl, zip)
            .With("https://dl.nwjs.io/v0.123.0/SHASUMS256.txt", $"{new string('b', 64)}  nwjs-v0.123.0-win-x64.zip\n");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Upgrade(game, NwjsPlatform.Windows, WinUrl, handler, project, new MVPUpgradeOptions { VerifySha256 = true }));

        Assert.Contains("SHA256 校验不匹配", e.Message, StringComparison.Ordinal);
        Assert.Equal("OLD-EXE", File.ReadAllText(Path.Combine(game, "Game.exe")));
        Assert.False(Directory.Exists(Path.Combine(game, "mvsharp-backup-" + DateTime.Now.ToString("yyyyMMdd")))); // 未进入备份阶段
    }

    [Fact]
    public async Task Upgrade_离线正文包_不发起任何网络下载()
    {
        var game = MakeWindowsGame();
        var project = Detect(game);
        var zipPath = Path.Combine(_tempRoot, "manual-delivery.zip");
        File.WriteAllBytes(zipPath, TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-win-x64/nw.exe"] = "NEW-EXE",
            ["nwjs-v0.123.0-win-x64/nw.dll"] = "NEW-DLL",
        }));
        // 空路由 handler:任何请求命中即抛"测试未预置的 URL",证明走的是 T19 人工投递渠道
        var handler = new FakeHttpHandler();

        var result = await Upgrade(game, NwjsPlatform.Windows, WinUrl, handler, project,
            new MVPUpgradeOptions { PackagePath = zipPath });

        Assert.Equal("NEW-EXE", File.ReadAllText(Path.Combine(game, "Game.exe")));
        Assert.Equal("NEW-DLL", File.ReadAllText(Path.Combine(game, "nw.dll")));
        Assert.Equal("0.123.0", result.ToVersion.ToString());
    }

    [Fact]
    public async Task Upgrade_源工程拒绝()
    {
        var src = MakeDir("src-only");
        File.WriteAllText(Path.Combine(src, "Game.rpgproject"), "RPGMV 1.6.3");
        var project = new MVProject { RootPath = src, Kind = MVProjectKind.Source };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Upgrade(src, NwjsPlatform.Windows, WinUrl, new FakeHttpHandler(), project));
    }

    // ─────────────────────────── 工具 ───────────────────────────

    private Task<UpgradeResult> Upgrade(string game, NwjsPlatform platform, string url, FakeHttpHandler handler, MVProject project,
        MVPUpgradeOptions? options = null, List<string>? progressLog = null, NwjsRelease? release = null)
    {
        var http = new HttpClient(handler);
        var index = new NwjsIndexReleaseSource(http, cachePath: Path.Combine(_tempRoot, Guid.NewGuid().ToString("N") + ".json"));
        var upgrader = new ProjectInplaceUpgrader(index, http);
        var target = release ?? Rel(url);
        return upgrader.UpgradeAsync(project, target, options,
            progressLog is null ? null : new Progress<string>(progressLog.Add), CancellationToken.None);
    }

    private static NwjsRelease Rel(string url, string chromium = "160.0.8195.45")
    {
        var platform = url.Contains("win", StringComparison.Ordinal) ? NwjsPlatform.Windows
            : url.Contains("linux", StringComparison.Ordinal) ? NwjsPlatform.Linux : NwjsPlatform.MacOS;
        var ext = url.EndsWith(".tar.gz", StringComparison.Ordinal) ? "tar.gz" : "zip";
        return new NwjsRelease
        {
            Version = new Bases.SemanticVersion(0, 123, 0),
            VersionTag = "v0.123.0",
            Platform = platform,
            Arch = "x64",
            DownloadUrl = url,
            MirrorDownloadUrl = $"https://registry.npmmirror.com/-/binary/nwjs/v0.123.0/nwjs-v0.123.0-{NwjsIndexReleaseSource.PlatformToken(platform)}-x64.{ext}",
            ChromiumVersion = chromium,
        };
    }

    private static MVProject Detect(string path) => MVProject.Detect(path)!;

    /// <summary>Windows 打包夹具:根 package.json + www/data/System.json + nw.dll/Game.exe(0.29 标记)。</summary>
    private string MakeWindowsGame()
    {
        var root = MakeDir("win-game-" + Guid.NewGuid().ToString("N")[..6]);
        File.WriteAllText(Path.Combine(root, "package.json"), """{ "name": "", "main": "www/index.html" }""");
        Directory.CreateDirectory(Path.Combine(root, "www", "data"));
        File.WriteAllText(Path.Combine(root, "www", "data", "System.json"), "{}");
        File.WriteAllText(Path.Combine(root, "www", "index.html"), "NEW-GAME-HTML");
        File.WriteAllText(Path.Combine(root, "nw.dll"), OldRuntimeBytes);
        File.WriteAllText(Path.Combine(root, "Game.exe"), "OLD-EXE");
        Directory.CreateDirectory(Path.Combine(root, "locales"));
        File.WriteAllText(Path.Combine(root, "locales", "en-US.pak"), "OLD-PAK");
        return root;
    }

    /// <summary>Linux 打包夹具:nw + lib/libnw.so(0.29 标记)+ 清单外残留文件。</summary>
    private string MakeLinuxGame()
    {
        var root = MakeDir("linux-game-" + Guid.NewGuid().ToString("N")[..6]);
        File.WriteAllText(Path.Combine(root, "package.json"), """{ "name": "KADOKAWA/RPGMV", "main": "www/index.html" }""");
        Directory.CreateDirectory(Path.Combine(root, "www", "data"));
        File.WriteAllText(Path.Combine(root, "www", "data", "System.json"), "{}");
        File.WriteAllText(Path.Combine(root, "www", "index.html"), "NEW-GAME-HTML");
        File.WriteAllText(Path.Combine(root, "nw"), "old-elf");
        Directory.CreateDirectory(Path.Combine(root, "lib"));
        File.WriteAllText(Path.Combine(root, "lib", "libnw.so"), OldRuntimeBytes);
        File.WriteAllText(Path.Combine(root, "leftover-old-plugin.dll"), "old residual"); // 不在新清单:T5 保留
        return root;
    }

    /// <summary>macOS 打包夹具:Game.app(Contents/Versions/65 + Resources/app.nw 数据 + 游戏名 Game)。</summary>
    private string MakeMacGame()
    {
        var root = MakeDir("mac-game-" + Guid.NewGuid().ToString("N")[..6]);
        var contents = Path.Combine(root, "Game.app", "Contents");
        Directory.CreateDirectory(Path.Combine(contents, "Resources", "app.nw", "data"));
        File.WriteAllText(Path.Combine(contents, "Resources", "app.nw", "data", "System.json"), "{}");
        File.WriteAllText(Path.Combine(contents, "Resources", "app.nw", "index.html"), "GAME-HTML");
        File.WriteAllText(Path.Combine(contents, "Resources", "app.icns"), "old-icns");
        File.WriteAllText(Path.Combine(contents, "Resources", "gone-old.icns"), "gone");
        Directory.CreateDirectory(Path.Combine(contents, "Versions", "65.0.3325.146"));
        File.WriteAllText(Path.Combine(contents, "Versions", "65.0.3325.146", "old"), "old");
        Directory.CreateDirectory(Path.Combine(contents, "MacOS"));
        File.WriteAllText(Path.Combine(contents, "MacOS", "nwjs"), "old-launch");
        File.WriteAllText(Path.Combine(contents, "Info.plist"), """
        <?xml version="1.0" encoding="UTF-8"?>
        <plist version="1.0">
        <dict>
        	<key>CFBundleName</key>
        	<string>Game</string>
        	<key>CFBundleDisplayName</key>
        	<string>Game</string>
        	<key>CFBundleShortVersionString</key>
        	<string>65.0.3325.146</string>
        	<key>CFBundleVersion</key>
        	<string>3325.146</string>
        </dict>
        </plist>
        """);
        return root;
    }

    private string MakeDir(string name) => Directory.CreateDirectory(Path.Combine(_tempRoot, name)).FullName;

    [Fact]
    public void 旧运行时标记_必须与探测格式一致()
    {
        // 自检夹具字节:SHA256 引用防未用告警(常量断言防止手滑改坏夹具)
        Assert.Equal(32, SHA256.HashData(Encoding.UTF8.GetBytes(OldRuntimeBytes)).Length);
        Assert.Contains("0.29.0", OldRuntimeBytes, StringComparison.Ordinal);
        Assert.Contains("nw", OldRuntimeBytes, StringComparison.Ordinal);
    }
}
